namespace PCHealth.Core.Models.Cleanup;

[Flags]
public enum TempCleanupScope
{
    None = 0,
    UserTemp = 1,
    SystemTemp = 2,
    All = UserTemp | SystemTemp
}

public sealed record CleanupProgress(
    string Stage,
    int PercentComplete,
    int ProcessedItems,
    long ReclaimedBytes,
    string Message);

public sealed record TempCleanupSkippedItem(
    string Path,
    string Reason);

public sealed record TempCleanupReport(
    string MachineName,
    TempCleanupScope Scope,
    bool DryRun,
    int FilesEvaluated,
    int FilesDeleted,
    int FilesSkipped,
    long ReclaimedBytes,
    IReadOnlyList<string> ScannedRoots,
    IReadOnlyList<TempCleanupSkippedItem> SkippedSamples,
    DateTimeOffset CompletedAtUtc);

public sealed record InactiveProfileInfo(
    string Sid,
    string AccountName,
    string LocalPath,
    DateTimeOffset? LastUseTimeUtc,
    int InactiveDays,
    long EstimatedSizeBytes,
    bool Special,
    bool Loaded);

public sealed record ProfileDeletionItemResult(
    string Sid,
    string LocalPath,
    bool Deleted,
    bool DryRun,
    string? ErrorMessage = null);

public sealed record ProfileCleanupReport(
    string MachineName,
    bool DryRun,
    int MinInactiveDays,
    int ProfilesEvaluated,
    int ProfilesDeleted,
    IReadOnlyList<ProfileDeletionItemResult> Results,
    DateTimeOffset CompletedAtUtc);

public sealed record TempCleanupRequest(
    TempCleanupScope Scope,
    bool DryRun = true);

public sealed record ProfileDeletionRequest(
    IReadOnlyCollection<string> ProfileSids,
    int MinInactiveDays = 90,
    bool DryRun = true);

public sealed record CleanupStreamEvent(
    string EventType,
    CleanupProgress? Progress = null,
    TempCleanupReport? TempReport = null,
    ProfileCleanupReport? ProfileReport = null,
    string? ErrorMessage = null);
