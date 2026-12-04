using System.Globalization;
using System.Runtime.InteropServices;
using PCHealth.Core.Models.Updates;

namespace PCHealth.Infrastructure.Local.Adapters;

public interface IWindowsUpdateClient
{
    Task<UpdateStatusSummary> SearchPendingUpdatesAsync(
        IProgress<UpdateOperationProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<UpdateExecutionResult> DownloadAndInstallUpdatesAsync(
        IReadOnlyCollection<string> updateIds,
        IProgress<UpdateOperationProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Adaptador sobre la API COM nativa de Windows Update Agent (Microsoft.Update.Session).
/// Pensado para ejecutarse localmente dentro del servicio PCHealth.Agent (LocalSystem),
/// evitando el bloqueo remoto de WUA sobre DCOM/WinRM.
/// </summary>
public sealed class ComWindowsUpdateClient : IWindowsUpdateClient
{
    private const string SearchCriteria = "IsInstalled=0 and Type='Software' and IsHidden=0";

    public Task<UpdateStatusSummary> SearchPendingUpdatesAsync(
        IProgress<UpdateOperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            progress?.Report(new UpdateOperationProgress(
                UpdateOperationPhase.Searching, 10, 0, "Inicializando sesión de Windows Update Agent..."));

            var rebootPending = QueryRebootPending();
            var session = CreateComObject("Microsoft.Update.Session");

            try
            {
                dynamic dynSession = session;
                dynamic searcher = dynSession.CreateUpdateSearcher();

                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new UpdateOperationProgress(
                    UpdateOperationPhase.Searching, 35, 0, "Buscando actualizaciones disponibles en Windows Update..."));

                dynamic searchResult = searcher.Search(SearchCriteria);
                cancellationToken.ThrowIfCancellationRequested();

                dynamic updates = searchResult.Updates;
                int count = (int)updates.Count;
                var items = new List<WindowsUpdateItem>(count);

                for (var i = 0; i < count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    dynamic update = updates.Item(i);
                    items.Add(MapUpdateItem(update));
                }

                progress?.Report(new UpdateOperationProgress(
                    UpdateOperationPhase.Completed,
                    100,
                    100,
                    count == 0
                        ? "El equipo está actualizado."
                        : $"Se encontraron {count} actualizaciones pendientes."));

                return new UpdateStatusSummary(
                    MachineName: Environment.MachineName,
                    CheckedAtUtc: DateTimeOffset.UtcNow,
                    RebootPending: rebootPending,
                    ServiceStatus: "Disponible (WUA)",
                    PendingUpdates: items);
            }
            finally
            {
                ReleaseComObjectSafely(session);
            }
        }, cancellationToken);
    }

    public Task<UpdateExecutionResult> DownloadAndInstallUpdatesAsync(
        IReadOnlyCollection<string> updateIds,
        IProgress<UpdateOperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(updateIds);

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            var requestedSet = new HashSet<string>(updateIds, StringComparer.OrdinalIgnoreCase);
            progress?.Report(new UpdateOperationProgress(
                UpdateOperationPhase.Searching, 5, 0, "Resolviendo actualizaciones seleccionadas en Windows Update..."));

            var session = CreateComObject("Microsoft.Update.Session");
            var updatesToDownload = CreateComObject("Microsoft.Update.UpdateColl");
            var updatesToInstall = CreateComObject("Microsoft.Update.UpdateColl");

            try
            {
                dynamic dynSession = session;
                dynamic searcher = dynSession.CreateUpdateSearcher();
                dynamic searchResult = searcher.Search(SearchCriteria);
                dynamic available = searchResult.Updates;

                int availableCount = (int)available.Count;
                var matchedList = new List<(string Id, string Title, dynamic ComUpdate)>();

                for (var i = 0; i < availableCount; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    dynamic update = available.Item(i);
                    string id = Convert.ToString(update.Identity.UpdateID, CultureInfo.InvariantCulture) ?? string.Empty;
                    if (!requestedSet.Contains(id))
                    {
                        continue;
                    }

                    string title = Convert.ToString(update.Title, CultureInfo.InvariantCulture) ?? id;
                    if (!(bool)update.EulaAccepted)
                    {
                        update.AcceptEula();
                    }

                    matchedList.Add((id, title, update));
                    if (!(bool)update.IsDownloaded)
                    {
                        ((dynamic)updatesToDownload).Add(update);
                    }

                    ((dynamic)updatesToInstall).Add(update);
                }

                if (matchedList.Count == 0)
                {
                    return new UpdateExecutionResult(
                        MachineName: Environment.MachineName,
                        Succeeded: false,
                        RebootRequired: QueryRebootPending(),
                        CompletedAtUtc: DateTimeOffset.UtcNow,
                        ItemResults: Array.Empty<UpdateItemResult>(),
                        ErrorMessage: "Ninguna de las actualizaciones solicitadas está disponible actualmente.");
                }

                // Fase 1: Descarga
                int downloadCount = (int)((dynamic)updatesToDownload).Count;
                if (downloadCount > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    progress?.Report(new UpdateOperationProgress(
                        UpdateOperationPhase.Downloading,
                        25,
                        0,
                        $"Descargando {downloadCount} actualización(es)..."));

                    dynamic downloader = dynSession.CreateUpdateDownloader();
                    downloader.Updates = updatesToDownload;
                    dynamic downloadResult = downloader.Download();
                    int downloadResultCode = (int)downloadResult.ResultCode;

                    if (downloadResultCode is not (2 or 3))
                    {
                        return new UpdateExecutionResult(
                            MachineName: Environment.MachineName,
                            Succeeded: false,
                            RebootRequired: QueryRebootPending(),
                            CompletedAtUtc: DateTimeOffset.UtcNow,
                            ItemResults: Array.Empty<UpdateItemResult>(),
                            ErrorMessage: $"Error al descargar actualizaciones (ResultCode={downloadResultCode}, HResult=0x{(int)downloadResult.HResult:X8}).");
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();

                // Fase 2: Instalación
                progress?.Report(new UpdateOperationProgress(
                    UpdateOperationPhase.Installing,
                    65,
                    0,
                    $"Instalando {matchedList.Count} actualización(es)..."));

                dynamic installer = dynSession.CreateUpdateInstaller();
                installer.Updates = updatesToInstall;
                dynamic installResult = installer.Install();

                bool rebootRequired = (bool)installResult.RebootRequired || QueryRebootPending();
                int overallResultCode = (int)installResult.ResultCode;
                var itemResults = new List<UpdateItemResult>(matchedList.Count);

                for (var i = 0; i < matchedList.Count; i++)
                {
                    dynamic perItem = installResult.GetUpdateResult(i);
                    int code = (int)perItem.ResultCode;
                    int hresult = (int)perItem.HResult;
                    bool itemReboot = (bool)perItem.RebootRequired;
                    bool itemSuccess = code is 2 or 3;

                    itemResults.Add(new UpdateItemResult(
                        UpdateId: matchedList[i].Id,
                        Title: matchedList[i].Title,
                        Succeeded: itemSuccess,
                        HResult: hresult,
                        RebootRequired: itemReboot,
                        ErrorMessage: itemSuccess ? null : $"Fallo de instalación (ResultCode={code}, HResult=0x{hresult:X8})"));
                }

                bool overallSucceeded = overallResultCode is 2 or 3 && itemResults.All(r => r.Succeeded);

                progress?.Report(new UpdateOperationProgress(
                    overallSucceeded ? UpdateOperationPhase.Completed : UpdateOperationPhase.Failed,
                    100,
                    100,
                    overallSucceeded
                        ? (rebootRequired
                            ? "Instalación completada. Se requiere reiniciar el equipo."
                            : "Instalación completada correctamente.")
                        : "Instalación finalizada con errores en una o más actualizaciones."));

                return new UpdateExecutionResult(
                    MachineName: Environment.MachineName,
                    Succeeded: overallSucceeded,
                    RebootRequired: rebootRequired,
                    CompletedAtUtc: DateTimeOffset.UtcNow,
                    ItemResults: itemResults,
                    ErrorMessage: overallSucceeded ? null : "Algunas actualizaciones no se pudieron instalar.");
            }
            finally
            {
                ReleaseComObjectSafely(updatesToInstall);
                ReleaseComObjectSafely(updatesToDownload);
                ReleaseComObjectSafely(session);
            }
        }, cancellationToken);
    }

    private static WindowsUpdateItem MapUpdateItem(dynamic update)
    {
        string id = Convert.ToString(update.Identity.UpdateID, CultureInfo.InvariantCulture) ?? Guid.NewGuid().ToString();
        string title = Convert.ToString(update.Title, CultureInfo.InvariantCulture) ?? "Actualización de Windows";
        string? description = Convert.ToString(update.Description, CultureInfo.InvariantCulture);
        long maxSize = Convert.ToInt64(update.MaxDownloadSize, CultureInfo.InvariantCulture);
        bool isDownloaded = (bool)update.IsDownloaded;

        bool rebootMayBeRequired = false;
        try
        {
            int rebootBehavior = (int)update.InstallationBehavior.RebootBehavior;
            rebootMayBeRequired = rebootBehavior != 0;
        }
        catch
        {
            // Ignorar si la actualización no expone InstallationBehavior.
        }

        var kbList = new List<string>();
        try
        {
            dynamic kbs = update.KBArticleIDs;
            int kbCount = (int)kbs.Count;
            for (var i = 0; i < kbCount; i++)
            {
                string kb = Convert.ToString(kbs.Item(i), CultureInfo.InvariantCulture) ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(kb))
                {
                    kbList.Add(kb.StartsWith("KB", StringComparison.OrdinalIgnoreCase) ? kb : $"KB{kb}");
                }
            }
        }
        catch
        {
            // Sin KBs asociados.
        }

        string? msrcSeverity = Convert.ToString(update.MsrcSeverity, CultureInfo.InvariantCulture);
        var severity = msrcSeverity?.ToUpperInvariant() switch
        {
            "CRITICAL" => UpdateSeverity.Critical,
            "IMPORTANT" => UpdateSeverity.Important,
            "MODERATE" => UpdateSeverity.Moderate,
            "LOW" => UpdateSeverity.Low,
            _ => UpdateSeverity.Unspecified
        };

        return new WindowsUpdateItem(
            UpdateId: id,
            Title: title,
            KbArticleIds: kbList,
            MaxDownloadSizeBytes: maxSize,
            Severity: severity,
            IsDownloaded: isDownloaded,
            RebootMayBeRequired: rebootMayBeRequired,
            Description: description);
    }

    private static bool QueryRebootPending()
    {
        object? sysInfo = null;
        try
        {
            sysInfo = CreateComObject("Microsoft.Update.SystemInfo");
            return (bool)((dynamic)sysInfo).RebootRequired;
        }
        catch
        {
            return false;
        }
        finally
        {
            ReleaseComObjectSafely(sysInfo);
        }
    }

    private static object CreateComObject(string progId)
    {
        var comType = Type.GetTypeFromProgID(progId)
            ?? throw new InvalidOperationException($"No se encontró el componente COM '{progId}' en este equipo Windows.");

        return Activator.CreateInstance(comType)
            ?? throw new InvalidOperationException($"No se pudo instanciar el componente COM '{progId}'.");
    }

    private static void ReleaseComObjectSafely(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            Marshal.FinalReleaseComObject(comObject);
        }
    }
}
