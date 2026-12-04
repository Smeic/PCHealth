using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.Updates;
using PCHealth.Infrastructure.Remote.Transport;

namespace PCHealth.Infrastructure.Remote.Services;

public sealed class RemoteWindowsUpdateService : IWindowsUpdateService
{
    private readonly IAgentHttpClient _httpClient;

    public RemoteWindowsUpdateService(IAgentHttpClient httpClient)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    }

    public async Task<UpdateStatusSummary> CheckForUpdatesAsync(
        MachineTarget target,
        IProgress<UpdateOperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        progress?.Report(new UpdateOperationProgress(
            UpdateOperationPhase.Initializing,
            0,
            0,
            $"Conectando con {target.DisplayName} para comprobar Windows Update..."));

        UpdateStatusSummary? summary = null;

        await foreach (var evt in _httpClient.PostStreamNdjsonAsync<UpdateCheckRequest, UpdateStreamEvent>(
                           target,
                           "api/v1/updates/check",
                           new UpdateCheckRequest(OnlineSearch: true),
                           cancellationToken).ConfigureAwait(false))
        {
            if (string.Equals(evt.EventType, "progress", StringComparison.OrdinalIgnoreCase) && evt.Progress is not null)
            {
                progress?.Report(evt.Progress);
            }
            else if (string.Equals(evt.EventType, "summary", StringComparison.OrdinalIgnoreCase) && evt.Summary is not null)
            {
                summary = evt.Summary;
            }
            else if (string.Equals(evt.EventType, "error", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    evt.ErrorMessage ?? $"Error remoto al comprobar actualizaciones en {target.Hostname}.");
            }
        }

        return summary ?? throw new InvalidOperationException(
            $"El agente en {target.Hostname} cerró la conexión antes de devolver el resumen de Windows Update.");
    }

    public async Task<UpdateExecutionResult> DownloadAndInstallAsync(
        MachineTarget target,
        IReadOnlyCollection<string> updateIds,
        IProgress<UpdateOperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(updateIds);

        if (updateIds.Count == 0)
        {
            throw new ArgumentException("Selecciona al menos una actualización para descargar e instalar.", nameof(updateIds));
        }

        progress?.Report(new UpdateOperationProgress(
            UpdateOperationPhase.Initializing,
            0,
            0,
            $"Enviando solicitud de instalación ({updateIds.Count}) a {target.DisplayName}..."));

        UpdateExecutionResult? executionResult = null;

        await foreach (var evt in _httpClient.PostStreamNdjsonAsync<UpdateInstallRequest, UpdateStreamEvent>(
                           target,
                           "api/v1/updates/install",
                           new UpdateInstallRequest(updateIds),
                           cancellationToken).ConfigureAwait(false))
        {
            if (string.Equals(evt.EventType, "progress", StringComparison.OrdinalIgnoreCase) && evt.Progress is not null)
            {
                progress?.Report(evt.Progress);
            }
            else if (string.Equals(evt.EventType, "result", StringComparison.OrdinalIgnoreCase) && evt.Result is not null)
            {
                executionResult = evt.Result;
            }
            else if (string.Equals(evt.EventType, "error", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    evt.ErrorMessage ?? $"Error remoto al instalar actualizaciones en {target.Hostname}.");
            }
        }

        return executionResult ?? throw new InvalidOperationException(
            $"El agente en {target.Hostname} cerró la conexión antes de devolver el resultado de instalación.");
    }
}
