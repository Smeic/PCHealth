using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Audit;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.Updates;
using PCHealth.Infrastructure.Local.Adapters;

namespace PCHealth.Infrastructure.Local.Services;

public sealed class LocalWindowsUpdateService : IWindowsUpdateService
{
    private readonly IWindowsUpdateClient _client;
    private readonly IMaintenanceAuditLogger _auditLogger;

    public LocalWindowsUpdateService(
        IWindowsUpdateClient client,
        IMaintenanceAuditLogger auditLogger)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _auditLogger = auditLogger ?? throw new ArgumentNullException(nameof(auditLogger));
    }

    public async Task<UpdateStatusSummary> CheckForUpdatesAsync(
        MachineTarget target,
        IProgress<UpdateOperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        try
        {
            var summary = await _client.SearchPendingUpdatesAsync(progress, cancellationToken).ConfigureAwait(false);

            await _auditLogger.LogAsync(new MaintenanceAuditEntry(
                Id: Guid.NewGuid(),
                TimestampUtc: DateTimeOffset.UtcNow,
                OperatorIdentity: Environment.UserName,
                TargetHostname: summary.MachineName,
                ActionType: MaintenanceActionType.WindowsUpdateCheck,
                DryRun: false,
                Succeeded: true,
                Severity: summary.RebootPending ? AuditSeverity.Warning : AuditSeverity.Information,
                Summary: $"Búsqueda de Windows Update completada: {summary.PendingUpdates.Count} pendientes (Reinicio pendiente: {(summary.RebootPending ? "Sí" : "No")})."),
                cancellationToken).ConfigureAwait(false);

            return summary;
        }
        catch (OperationCanceledException)
        {
            progress?.Report(new UpdateOperationProgress(UpdateOperationPhase.Cancelled, 0, 0, "Búsqueda cancelada."));
            throw;
        }
        catch (Exception ex)
        {
            await _auditLogger.LogAsync(new MaintenanceAuditEntry(
                Id: Guid.NewGuid(),
                TimestampUtc: DateTimeOffset.UtcNow,
                OperatorIdentity: Environment.UserName,
                TargetHostname: target.Hostname,
                ActionType: MaintenanceActionType.WindowsUpdateCheck,
                DryRun: false,
                Succeeded: false,
                Severity: AuditSeverity.Error,
                Summary: "Error al buscar actualizaciones de Windows.",
                Details: ex.Message), CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<UpdateExecutionResult> DownloadAndInstallAsync(
        MachineTarget target,
        IReadOnlyCollection<string> updateIds,
        IProgress<UpdateOperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(updateIds);

        var cleanedIds = updateIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (cleanedIds.Length == 0)
        {
            throw new ArgumentException("Debe especificarse al menos una actualización para instalar.", nameof(updateIds));
        }

        try
        {
            var result = await _client.DownloadAndInstallUpdatesAsync(cleanedIds, progress, cancellationToken)
                .ConfigureAwait(false);

            var succeededCount = result.ItemResults.Count(r => r.Succeeded);
            var failedCount = result.ItemResults.Count - succeededCount;
            var severity = !result.Succeeded
                ? AuditSeverity.Error
                : result.RebootRequired
                    ? AuditSeverity.Warning
                    : AuditSeverity.Information;

            await _auditLogger.LogAsync(new MaintenanceAuditEntry(
                Id: Guid.NewGuid(),
                TimestampUtc: DateTimeOffset.UtcNow,
                OperatorIdentity: Environment.UserName,
                TargetHostname: result.MachineName,
                ActionType: MaintenanceActionType.WindowsUpdateInstall,
                DryRun: false,
                Succeeded: result.Succeeded,
                Severity: severity,
                Summary: $"Windows Update: {succeededCount} instaladas, {failedCount} fallidas. Reinicio requerido: {(result.RebootRequired ? "Sí" : "No")}.",
                Details: string.Join(Environment.NewLine, result.ItemResults.Select(r =>
                    $"{(r.Succeeded ? "[OK]" : "[ERROR]")} {r.Title} (HR=0x{r.HResult:X8})"))),
                CancellationToken.None).ConfigureAwait(false);

            return result;
        }
        catch (OperationCanceledException)
        {
            progress?.Report(new UpdateOperationProgress(UpdateOperationPhase.Cancelled, 0, 0, "Instalación cancelada."));
            await _auditLogger.LogAsync(new MaintenanceAuditEntry(
                Id: Guid.NewGuid(),
                TimestampUtc: DateTimeOffset.UtcNow,
                OperatorIdentity: Environment.UserName,
                TargetHostname: target.Hostname,
                ActionType: MaintenanceActionType.WindowsUpdateInstall,
                DryRun: false,
                Succeeded: false,
                Severity: AuditSeverity.Warning,
                Summary: "Instalación de Windows Update cancelada por el operador."),
                CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        catch (Exception ex)
        {
            await _auditLogger.LogAsync(new MaintenanceAuditEntry(
                Id: Guid.NewGuid(),
                TimestampUtc: DateTimeOffset.UtcNow,
                OperatorIdentity: Environment.UserName,
                TargetHostname: target.Hostname,
                ActionType: MaintenanceActionType.WindowsUpdateInstall,
                DryRun: false,
                Succeeded: false,
                Severity: AuditSeverity.Error,
                Summary: "Error crítico durante la instalación de Windows Update.",
                Details: ex.Message), CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }
}
