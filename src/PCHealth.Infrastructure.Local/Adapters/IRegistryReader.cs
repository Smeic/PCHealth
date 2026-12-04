using Microsoft.Win32;
using PCHealth.Core.Models.Software;

namespace PCHealth.Infrastructure.Local.Adapters;

public sealed record RawUninstallEntry(
    string SubKeyName,
    SoftwareRegistrySource Source,
    string? UserSid,
    string? DisplayName,
    string? DisplayVersion,
    string? Publisher,
    string? InstallDate,
    object? EstimatedSize,
    string? InstallLocation,
    object? SystemComponent);

public interface IRegistryReader
{
    IReadOnlyList<RawUninstallEntry> ReadUninstallEntries(CancellationToken cancellationToken = default);
}

public sealed class WindowsRegistryReader : IRegistryReader
{
    private const string UninstallSubKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    private static readonly HashSet<string> ExcludedUserHiveSids = new(StringComparer.OrdinalIgnoreCase)
    {
        ".DEFAULT",
        "S-1-5-18",
        "S-1-5-19",
        "S-1-5-20"
    };

    public IReadOnlyList<RawUninstallEntry> ReadUninstallEntries(CancellationToken cancellationToken = default)
    {
        var results = new List<RawUninstallEntry>();

        ReadFromBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64, UninstallSubKeyPath,
            SoftwareRegistrySource.LocalMachine64, null, results, cancellationToken);

        ReadFromBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32, UninstallSubKeyPath,
            SoftwareRegistrySource.LocalMachine32, null, results, cancellationToken);

        ReadFromBaseKey(RegistryHive.CurrentUser, RegistryView.Default, UninstallSubKeyPath,
            SoftwareRegistrySource.CurrentUser, null, results, cancellationToken);

        ReadFromLoadedUserHives(results, cancellationToken);

        return results;
    }

    private static void ReadFromLoadedUserHives(List<RawUninstallEntry> results, CancellationToken cancellationToken)
    {
        try
        {
            using var usersRoot = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Default);
            foreach (var sid in usersRoot.GetSubKeyNames())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(sid)
                    || ExcludedUserHiveSids.Contains(sid)
                    || sid.EndsWith("_Classes", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                ReadFromKey(usersRoot, $@"{sid}\{UninstallSubKeyPath}",
                    SoftwareRegistrySource.LoadedUserHive, sid, results, cancellationToken);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // Sin permisos para enumerar HKU; las demás ramas siguen disponibles.
        }
    }

    private static void ReadFromBaseKey(
        RegistryHive hive,
        RegistryView view,
        string subKeyPath,
        SoftwareRegistrySource source,
        string? userSid,
        List<RawUninstallEntry> results,
        CancellationToken cancellationToken)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            ReadFromKey(baseKey, subKeyPath, source, userSid, results, cancellationToken);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // Omitir rama inaccesible sin abortar la lectura global.
        }
    }

    private static void ReadFromKey(
        RegistryKey parentKey,
        string subKeyPath,
        SoftwareRegistrySource source,
        string? userSid,
        List<RawUninstallEntry> results,
        CancellationToken cancellationToken)
    {
        try
        {
            using var uninstallKey = parentKey.OpenSubKey(subKeyPath, writable: false);
            if (uninstallKey is null)
            {
                return;
            }

            foreach (var subKeyName in uninstallKey.GetSubKeyNames())
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    using var appKey = uninstallKey.OpenSubKey(subKeyName, writable: false);
                    if (appKey is null)
                    {
                        continue;
                    }

                    results.Add(new RawUninstallEntry(
                        SubKeyName: subKeyName,
                        Source: source,
                        UserSid: userSid,
                        DisplayName: appKey.GetValue("DisplayName")?.ToString(),
                        DisplayVersion: appKey.GetValue("DisplayVersion")?.ToString(),
                        Publisher: appKey.GetValue("Publisher")?.ToString(),
                        InstallDate: appKey.GetValue("InstallDate")?.ToString(),
                        EstimatedSize: appKey.GetValue("EstimatedSize"),
                        InstallLocation: appKey.GetValue("InstallLocation")?.ToString(),
                        SystemComponent: appKey.GetValue("SystemComponent")));
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
                {
                    // Omitir subclave sin permisos de lectura.
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // Omitir clave padre sin permisos.
        }
    }
}
