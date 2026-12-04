using System.Collections.Concurrent;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Audit;
using PCHealth.Core.Models.Cleanup;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.Updates;

namespace PCHealth.Infrastructure.Remote.Services;

public sealed class BatchMaintenanceCoordinator : IBatchMaintenanceCoordinator
{
    private readonly IWindowsUpdateService _updateService;
    private readonly ICleanupService _cleanupService;
    private readonly IMaintenanceAuditLogger _auditLogger;

    public BatchMaintenanceCoordinator(
        IWindowsUpdateService updateService,
        ICleanupService cleanupService,
        IMaintenanceAuditLogger auditLogger)
    {
        _updateService = updateService ?? throw new ArgumentNullException(nameof(updateService));
        _cleanupService = cleanupService ?? throw new ArgumentNullException(nameof(cleanupService));
        _auditLogger = auditLogger ?? throw new ArgumentNullException(nameof(auditLogger));
    }

    public async Task<BatchExecutionReport> ExecuteBatchAsync(
        IReadOnlyCollection<MachineTarget> targets,
        BatchActionRequest request,
        int maxConcurrency = 4,
        IProgress<BatchTargetProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(request);

        var startedAt = DateTimeOffset.UtcNow;
        if (targets.Count == 0)
        {
            return new BatchExecutionReport(
                request.ActionType,
                request.DryRun,
                startedAt,
                DateTimeOffset.UtcNow,
                Array.Empty<BatchTargetProgress>());
        }

        var effectiveConcurrency = Math.Clamp(maxConcurrency, 1, 16);
        using var semaphore = new SemaphoreSlim(effectiveConcurrency, effectiveConcurrency);
        var finalResults = new ConcurrentDictionary<Guid, BatchTargetProgress>();

        foreach (var target in targets)
        {
            var queued = new BatchTargetProgress(target.Id, target.Hostname, BatchTargetState.Queued, 0, "En cola");
            finalResults[target.Id] = queued;
            progress?.Report(queued);
        }

        var tasks = targets.Select(async target =>
        {
            var acquired = false;
            try
            {
                await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
                acquired = true;

                var running = new BatchTargetProgress(target.Id, target.Hostname, BatchTargetState.Running, 5, "Iniciando operación...");
                finalResults[target.Id] = running;
                progress?.Report(running);

                var outcome = await ExecuteSingleTargetAsync(target, request, progress, cancellationToken).ConfigureAwait(false);
                finalResults[target.Id] = outcome;
                progress?.Report(outcome);
            }
            catch (OperationCanceledException)
            {
                var cancelled = new BatchTargetProgress(
                    target.Id, target.Hostname, BatchTargetState.Cancelled, 0, "Operación cancelada.");
                finalResults[target.Id] = cancelled;
                progress?.Report(cancelled);
            }
            catch (Exception ex)
            {
                var failed = new BatchTargetProgress(
                    target.Id,
                    target.Hostname,
                    BatchTargetState.Failed,
                    100,
                    "Error al ejecutar acción",
                    ex.Message);
                finalResults[target.Id] = failed;
                progress?.Report(failed);
            }
            finally
            {
                if (acquired)
                {
                    semaphore.Release();
                }
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);

        var ordered = targets
            .Select(t => finalResults[t.Id])
            .ToArray();

        var completedAt = DateTimeOffset.UtcNow;
        var succeededCount = ordered.Count(r => r.State == BatchTargetState.Succeeded);
        var failedCount = ordered.Count(r => r.State == BatchTargetState.Failed);
        var cancelledCount = ordered.Count(r => r.State == BatchTargetState.Cancelled);

        var severity = failedCount > 0
            ? AuditSeverity.Error
            : cancelledCount > 0
                ? AuditSeverity.Warning
                : AuditSeverity.Information;

        await _auditLogger.LogAsync(new MaintenanceAuditEntry(
            Id: Guid.NewGuid(),
            TimestampUtc: completedAt,
            OperatorIdentity: Environment.UserName,
            TargetHostname: $"LOTE ({targets.Count} equipos)",
            ActionType: MaintenanceActionType.BatchOperation,
            DryRun: request.DryRun,
            Succeeded: failedCount == 0 && cancelledCount == 0,
            Severity: severity,
            Summary: $"Lote {request.ActionType} (DryRun={request.DryRun}): {succeededCount} ok, {failedCount} fallos, {cancelledCount} cancelados.",
            Details: string.Join(Environment.NewLine, ordered.Select(r =>
                $"{r.Hostname}: [{r.State}] {r.StatusMessage} {r.ErrorMessage}".Trim()))),
            CancellationToken.None).ConfigureAwait(false);

        return new BatchExecutionReport(
            request.ActionType,
            request.DryRun,
            startedAt,
            completedAt,
            ordered);
    }

    private async Task<BatchTargetProgress> ExecuteSingleTargetAsync(
        MachineTarget target,
        BatchActionRequest request,
        IProgress<BatchTargetProgress>? batchProgress,
        CancellationToken cancellationToken)
    {
        switch (request.ActionType)
        {
            case BatchActionType.CheckWindowsUpdates:
            {
                var subProgress = new Progress<UpdateOperationProgress>(p =>
                    batchProgress?.Report(new BatchTargetProgress(
                        target.Id, target.Hostname, BatchTargetState.Running, p.OverallPercent, p.Message)));

                var summary = await _updateService.CheckForUpdatesAsync(target, subProgress, cancellationToken)
                    .ConfigureAwait(false);

                var rebootLabel = summary.RebootPending ? " · Reinicio pendiente" : string.Empty;
                return new BatchTargetProgress(
                    target.Id,
                    target.Hostname,
                    BatchTargetState.Succeeded,
                    100,
                    $"{summary.PendingUpdates.Count} actualización(es) pendiente(s){rebootLabel}");
            }

            case BatchActionType.InstallWindowsUpdates:
            {
                var subProgress = new Progress<UpdateOperationProgress>(p =>
                    batchProgress?.Report(new BatchTargetProgress(
                        target.Id, target.Hostname, BatchTargetState.Running, p.OverallPercent, p.Message)));

                var summary = await _updateService.CheckForUpdatesAsync(target, subProgress, cancellationToken)
                    .ConfigureAwait(false);

                if (summary.PendingUpdates.Count == 0)
                {
                    return new BatchTargetProgress(
                        target.Id, target.Hostname, BatchTargetState.Succeeded, 100, "Equipo ya actualizado.");
                }

                if (request.DryRun)
                {
                    return new BatchTargetProgress(
                        target.Id,
                        target.Hostname,
                        BatchTargetState.Succeeded,
                        100,
                        $"[Simulación] Se instalarían {summary.PendingUpdates.Count} actualización(es).");
                }

                var ids = summary.PendingUpdates.Select(u => u.UpdateId).ToArray();
                var result = await _updateService.DownloadAndInstallAsync(target, ids, subProgress, cancellationToken)
                    .ConfigureAwait(false);

                var okCount = result.ItemResults.Count(r => r.Succeeded);
                var statusMsg = result.RebootRequired
                    ? $"{okCount}/{ids.Length} instaladas (Reinicio requerido)"
                    : $"{okCount}/{ids.Length} instaladas";

                return new BatchTargetProgress(
                    target.Id,
                    target.Hostname,
                    result.Succeeded ? BatchTargetState.Succeeded : BatchTargetState.Failed,
                    100,
                    statusMsg,
                    result.ErrorMessage);
            }

            case BatchActionType.CleanTemporaryFiles:
            {
                var scope = TempCleanupScope.None;
                if (request.IncludeUserTemp) scope |= TempCleanupScope.UserTemp;
                if (request.IncludeSystemTemp) scope |= TempCleanupScope.SystemTemp;
                if (scope == TempCleanupScope.None) scope = TempCleanupScope.All;

                var subProgress = new Progress<CleanupProgress>(p =>
                    batchProgress?.Report(new BatchTargetProgress(
                        target.Id, target.Hostname, BatchTargetState.Running, p.PercentComplete, p.Message)));

                var report = await _cleanupService.CleanTemporaryFilesAsync(
                    target, scope, request.DryRun, subProgress, cancellationToken).ConfigureAwait(false);

                var mb = report.ReclaimedBytes / (1024.0 * 1024.0);
                var msg = request.DryRun
                    ? $"[Simulación] {report.FilesDeleted} archivo(s) elegibles ({mb:N1} MB)"
                    : $"{report.FilesDeleted} eliminados, {report.FilesSkipped} omitidos ({mb:N1} MB liberados)";

                return new BatchTargetProgress(target.Id, target.Hostname, BatchTargetState.Succeeded, 100, msg);
            }

            case BatchActionType.DeleteInactiveProfiles:
            {
                var profiles = await _cleanupService.GetInactiveUserProfilesAsync(
                    target, request.MinInactiveProfileDays, cancellationToken).ConfigureAwait(false);

                if (profiles.Count == 0)
                {
                    return new BatchTargetProgress(
                        target.Id,
                        target.Hostname,
                        BatchTargetState.Succeeded,
                        100,
                        $"Sin perfiles inactivos (>={request.MinInactiveProfileDays} días).");
                }

                var subProgress = new Progress<CleanupProgress>(p =>
                    batchProgress?.Report(new BatchTargetProgress(
                        target.Id, target.Hostname, BatchTargetState.Running, p.PercentComplete, p.Message)));

                var sids = profiles.Select(p => p.Sid).ToArray();
                var report = await _cleanupService.DeleteInactiveProfilesAsync(
                    target, sids, request.MinInactiveProfileDays, request.DryRun, subProgress, cancellationToken)
                    .ConfigureAwait(false);

                var errors = report.Results.Where(r => !string.IsNullOrWhiteSpace(r.ErrorMessage)).ToArray();
                var msg = request.DryRun
                    ? $"[Simulación] {report.ProfilesDeleted} perfil(es) inactivos elegibles"
                    : $"{report.ProfilesDeleted}/{report.ProfilesEvaluated} perfil(es) eliminados";

                return new BatchTargetProgress(
                    target.Id,
                    target.Hostname,
                    errors.Length == 0 ? BatchTargetState.Succeeded : BatchTargetState.Failed,
                    100,
                    msg,
                    errors.Length == 0 ? null : string.Join("; ", errors.Select(e => e.ErrorMessage)));
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(request), "Acción por lotes no soportada.");
        }
    }
}
