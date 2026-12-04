namespace PCHealth.Core.Models.Fleet;

public sealed record MachineTarget(
    Guid Id,
    string Hostname,
    string DisplayName,
    int AgentPort = 5443,
    string? Group = null,
    string? Notes = null)
{
    public Uri GetAgentBaseUri() => new($"https://{Hostname.Trim()}:{AgentPort}/");
}

public enum AgentReachability
{
    Unknown = 0,
    Online = 1,
    Offline = 2,
    Unauthorized = 3,
    Error = 4
}

public sealed record AgentHealthResponse(
    string MachineName,
    string AgentVersion,
    string OsVersion,
    DateTimeOffset ServerTimeUtc,
    string? AuthenticatedUser);

public sealed record MachineHealthStatus(
    Guid MachineId,
    string Hostname,
    AgentReachability Reachability,
    string? AgentVersion,
    string? OsVersion,
    DateTimeOffset CheckedAtUtc,
    long? LatencyMs = null,
    string? ErrorMessage = null);

public sealed record CsvImportError(
    int LineNumber,
    string RawLine,
    string Reason);

public sealed record CsvImportResult(
    int AddedCount,
    int UpdatedCount,
    int SkippedDuplicateCount,
    IReadOnlyList<CsvImportError> Errors);

public enum BatchActionType
{
    CheckWindowsUpdates = 0,
    InstallWindowsUpdates = 1,
    CleanTemporaryFiles = 2,
    DeleteInactiveProfiles = 3
}

public sealed record BatchActionRequest(
    BatchActionType ActionType,
    bool DryRun = true,
    int MinInactiveProfileDays = 90,
    bool IncludeUserTemp = true,
    bool IncludeSystemTemp = true);

public enum BatchTargetState
{
    Queued = 0,
    Running = 1,
    Succeeded = 2,
    Failed = 3,
    Cancelled = 4
}

public sealed record BatchTargetProgress(
    Guid MachineId,
    string Hostname,
    BatchTargetState State,
    int PercentComplete,
    string StatusMessage,
    string? ErrorMessage = null);

public sealed record BatchExecutionReport(
    BatchActionType ActionType,
    bool DryRun,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc,
    IReadOnlyList<BatchTargetProgress> Results);
