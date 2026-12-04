namespace PCHealth.Core.Models.Software;

public enum SoftwareRegistrySource
{
    LocalMachine64 = 0,
    LocalMachine32 = 1,
    CurrentUser = 2,
    LoadedUserHive = 3
}

public sealed record InstalledSoftwareItem(
    string DisplayName,
    string? DisplayVersion,
    string? Publisher,
    string? InstallDate,
    long? EstimatedSizeKb,
    string? InstallLocation,
    SoftwareRegistrySource Source,
    string? UserSid = null);

public sealed record SoftwareQueryOptions(
    bool IncludeSystemComponents = false,
    string? SearchTerm = null,
    SoftwareRegistrySource? SourceFilter = null);
