namespace PCHealth.Core.Models.Updates;

public enum UpdateSeverity
{
    Unspecified = 0,
    Low = 1,
    Moderate = 2,
    Important = 3,
    Critical = 4
}

public sealed record WindowsUpdateItem(
    string UpdateId,
    string Title,
    IReadOnlyList<string> KbArticleIds,
    long MaxDownloadSizeBytes,
    UpdateSeverity Severity,
    bool IsDownloaded,
    bool RebootMayBeRequired,
    string? Description);

public sealed record UpdateStatusSummary(
    string MachineName,
    DateTimeOffset CheckedAtUtc,
    bool RebootPending,
    string ServiceStatus,
    IReadOnlyList<WindowsUpdateItem> PendingUpdates);

public enum UpdateOperationPhase
{
    Initializing = 0,
    Searching = 1,
    Downloading = 2,
    Installing = 3,
    Completed = 4,
    Cancelled = 5,
    Failed = 6
}

public sealed record UpdateOperationProgress(
    UpdateOperationPhase Phase,
    int OverallPercent,
    int CurrentItemPercent,
    string Message,
    string? CurrentUpdateTitle = null);

public sealed record UpdateItemResult(
    string UpdateId,
    string Title,
    bool Succeeded,
    int HResult,
    bool RebootRequired,
    string? ErrorMessage = null);

public sealed record UpdateExecutionResult(
    string MachineName,
    bool Succeeded,
    bool RebootRequired,
    DateTimeOffset CompletedAtUtc,
    IReadOnlyList<UpdateItemResult> ItemResults,
    string? ErrorMessage = null);

public sealed record UpdateCheckRequest(bool OnlineSearch = true);

public sealed record UpdateInstallRequest(IReadOnlyCollection<string> UpdateIds);

public sealed record UpdateStreamEvent(
    string EventType,
    UpdateOperationProgress? Progress = null,
    UpdateStatusSummary? Summary = null,
    UpdateExecutionResult? Result = null,
    string? ErrorMessage = null);
