using System.Globalization;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.Software;
using PCHealth.Infrastructure.Local.Adapters;

namespace PCHealth.Infrastructure.Local.Services;

public sealed class LocalSoftwareInventoryService : ISoftwareInventoryService
{
    private readonly IRegistryReader _registryReader;

    public LocalSoftwareInventoryService(IRegistryReader registryReader)
    {
        _registryReader = registryReader ?? throw new ArgumentNullException(nameof(registryReader));
    }

    public Task<IReadOnlyList<InstalledSoftwareItem>> GetInstalledSoftwareAsync(
        MachineTarget target,
        SoftwareQueryOptions? options = null,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        var effectiveOptions = options ?? new SoftwareQueryOptions();

        return Task.Run<IReadOnlyList<InstalledSoftwareItem>>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            var rawEntries = _registryReader.ReadUninstallEntries(cancellationToken);
            var deduplicated = new Dictionary<string, InstalledSoftwareItem>(StringComparer.OrdinalIgnoreCase);
            var processed = 0;

            foreach (var raw in rawEntries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                processed++;

                if (processed % 25 == 0)
                {
                    progress?.Report(processed);
                }

                var displayName = raw.DisplayName?.Trim();
                if (string.IsNullOrWhiteSpace(displayName))
                {
                    continue;
                }

                if (!effectiveOptions.IncludeSystemComponents && IsSystemComponent(raw.SystemComponent))
                {
                    continue;
                }

                if (effectiveOptions.SourceFilter.HasValue && raw.Source != effectiveOptions.SourceFilter.Value)
                {
                    continue;
                }

                var version = NormalizeOptional(raw.DisplayVersion);
                var publisher = NormalizeOptional(raw.Publisher);

                if (!string.IsNullOrWhiteSpace(effectiveOptions.SearchTerm))
                {
                    var term = effectiveOptions.SearchTerm.Trim();
                    var matches = displayName.Contains(term, StringComparison.OrdinalIgnoreCase)
                                  || (publisher?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
                                  || (version?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false);
                    if (!matches)
                    {
                        continue;
                    }
                }

                var item = new InstalledSoftwareItem(
                    DisplayName: displayName,
                    DisplayVersion: version,
                    Publisher: publisher,
                    InstallDate: NormalizeInstallDate(raw.InstallDate),
                    EstimatedSizeKb: ParseSizeKb(raw.EstimatedSize),
                    InstallLocation: NormalizeOptional(raw.InstallLocation),
                    Source: raw.Source,
                    UserSid: raw.UserSid);

                var key = $"{displayName}|{version ?? string.Empty}|{publisher ?? string.Empty}";
                if (!deduplicated.TryGetValue(key, out var existing) || item.Source < existing.Source)
                {
                    deduplicated[key] = item;
                }
            }

            progress?.Report(processed);

            return deduplicated.Values
                .OrderBy(i => i.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(i => i.DisplayVersion, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }, cancellationToken);
    }

    private static bool IsSystemComponent(object? rawValue)
    {
        if (rawValue is null)
        {
            return false;
        }

        try
        {
            return Convert.ToInt32(rawValue, CultureInfo.InvariantCulture) == 1;
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or InvalidCastException)
        {
            return false;
        }
    }

    private static long? ParseSizeKb(object? rawValue)
    {
        if (rawValue is null)
        {
            return null;
        }

        try
        {
            var value = Convert.ToInt64(rawValue, CultureInfo.InvariantCulture);
            return value > 0 ? value : null;
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or InvalidCastException)
        {
            return null;
        }
    }

    private static string? NormalizeInstallDate(string? rawDate)
    {
        var trimmed = rawDate?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return null;
        }

        if (trimmed.Length == 8 &&
            DateOnly.TryParseExact(trimmed, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        return trimmed;
    }

    private static string? NormalizeOptional(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
    }
}
