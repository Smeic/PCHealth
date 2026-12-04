namespace PCHealth.Core.Models.Audit;

public enum AuditSeverity
{
    Information = 0,
    Warning = 1,
    Error = 2
}

public enum MaintenanceActionType
{
    HealthCheck = 0,
    CsvImport = 1,
    WindowsUpdateCheck = 2,
    WindowsUpdateInstall = 3,
    TempCleanup = 4,
    ProfileDeletion = 5,
    BatchOperation = 6
}

public sealed record MaintenanceAuditEntry(
    Guid Id,
    DateTimeOffset TimestampUtc,
    string OperatorIdentity,
    string TargetHostname,
    MaintenanceActionType ActionType,
    bool DryRun,
    bool Succeeded,
    AuditSeverity Severity,
    string Summary,
    string? Details = null);
