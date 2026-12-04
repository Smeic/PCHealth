using PCHealth.Core.Models.Audit;
using PCHealth.Core.Models.Cleanup;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.Software;
using PCHealth.Core.Models.SystemInfo;
using PCHealth.Core.Models.Updates;

namespace PCHealth.Core.Interfaces;

public interface ISystemInfoService
{
    Task<SystemSnapshot> GetSystemSnapshotAsync(
        MachineTarget target,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DiskDriveInfo>> GetDiskDrivesAsync(
        MachineTarget target,
        CancellationToken cancellationToken = default);

    Task<HardwareSummary> GetHardwareSummaryAsync(
        MachineTarget target,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default);
}

public interface ISoftwareInventoryService
{
    Task<IReadOnlyList<InstalledSoftwareItem>> GetInstalledSoftwareAsync(
        MachineTarget target,
        SoftwareQueryOptions? options = null,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default);
}

public interface IWindowsUpdateService
{
    Task<UpdateStatusSummary> CheckForUpdatesAsync(
        MachineTarget target,
        IProgress<UpdateOperationProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<UpdateExecutionResult> DownloadAndInstallAsync(
        MachineTarget target,
        IReadOnlyCollection<string> updateIds,
        IProgress<UpdateOperationProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

public interface ICleanupService
{
    Task<TempCleanupReport> CleanTemporaryFilesAsync(
        MachineTarget target,
        TempCleanupScope scope,
        bool dryRun = true,
        IProgress<CleanupProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<InactiveProfileInfo>> GetInactiveUserProfilesAsync(
        MachineTarget target,
        int minInactiveDays,
        CancellationToken cancellationToken = default);

    Task<ProfileCleanupReport> DeleteInactiveProfilesAsync(
        MachineTarget target,
        IReadOnlyCollection<string> profileSids,
        int minInactiveDays,
        bool dryRun = true,
        IProgress<CleanupProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

public interface IMachineInventoryStore
{
    Task<IReadOnlyList<MachineTarget>> GetAllAsync(CancellationToken cancellationToken = default);
    Task UpsertAsync(MachineTarget target, CancellationToken cancellationToken = default);
    Task RemoveAsync(Guid targetId, CancellationToken cancellationToken = default);
    Task<CsvImportResult> ImportFromCsvAsync(Stream csvStream, CancellationToken cancellationToken = default);
}

public interface IAgentConnectionService
{
    Task<MachineHealthStatus> CheckHealthAsync(
        MachineTarget target,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<MachineHealthStatus>> CheckFleetHealthAsync(
        IReadOnlyCollection<MachineTarget> targets,
        int maxConcurrency = 8,
        IProgress<MachineHealthStatus>? progress = null,
        CancellationToken cancellationToken = default);
}

public interface IBatchMaintenanceCoordinator
{
    Task<BatchExecutionReport> ExecuteBatchAsync(
        IReadOnlyCollection<MachineTarget> targets,
        BatchActionRequest request,
        int maxConcurrency = 4,
        IProgress<BatchTargetProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

public interface IMaintenanceAuditLogger
{
    string LogDirectoryPath { get; }

    Task LogAsync(MaintenanceAuditEntry entry, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<MaintenanceAuditEntry>> GetRecentEntriesAsync(
        int maxEntries = 200,
        CancellationToken cancellationToken = default);
}

public interface IDialogService
{
    Task<bool> ShowConfirmationAsync(
        string title,
        string message,
        string primaryButtonText,
        string closeButtonText = "Cancelar");

    Task ShowMessageAsync(
        string title,
        string message,
        string closeButtonText = "Aceptar");

    Task<MachineTarget?> ShowMachineEditorAsync(MachineTarget? existing = null);

    Task<string?> PickCsvFilePathAsync();
}

public interface IDispatcherService
{
    Task RunOnUiThreadAsync(Action action);
}
