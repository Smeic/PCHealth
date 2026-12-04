using System.Text;
using System.Text.Json;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Audit;

namespace PCHealth.Infrastructure.Local.Services;

public sealed class JsonMaintenanceAuditLogger : IMaintenanceAuditLogger, IDisposable
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public JsonMaintenanceAuditLogger(string? logDirectoryPath = null)
    {
        LogDirectoryPath = string.IsNullOrWhiteSpace(logDirectoryPath)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PCHealth",
                "logs")
            : logDirectoryPath;
    }

    public string LogDirectoryPath { get; }

    public async Task LogAsync(MaintenanceAuditEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(LogDirectoryPath);
            var fileName = $"audit-{entry.TimestampUtc:yyyyMMdd}.jsonl";
            var filePath = Path.Combine(LogDirectoryPath, fileName);
            var jsonLine = JsonSerializer.Serialize(entry, SerializerOptions);

            await File.AppendAllTextAsync(
                filePath,
                jsonLine + Environment.NewLine,
                Encoding.UTF8,
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<IReadOnlyList<MaintenanceAuditEntry>> GetRecentEntriesAsync(
        int maxEntries = 200,
        CancellationToken cancellationToken = default)
    {
        if (maxEntries <= 0 || !Directory.Exists(LogDirectoryPath))
        {
            return Array.Empty<MaintenanceAuditEntry>();
        }

        var entries = new List<MaintenanceAuditEntry>();
        var files = Directory
            .EnumerateFiles(LogDirectoryPath, "audit-*.jsonl", SearchOption.TopDirectoryOnly)
            .OrderByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string[] lines;
            try
            {
                lines = await File.ReadAllLinesAsync(file, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            }
            catch (IOException)
            {
                continue;
            }

            for (var i = lines.Length - 1; i >= 0 && entries.Count < maxEntries; i--)
            {
                var line = lines[i];
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                try
                {
                    var parsed = JsonSerializer.Deserialize<MaintenanceAuditEntry>(line, SerializerOptions);
                    if (parsed is not null)
                    {
                        entries.Add(parsed);
                    }
                }
                catch (JsonException)
                {
                    // Omitir líneas corruptas sin bloquear el visor de auditoría.
                }
            }

            if (entries.Count >= maxEntries)
            {
                break;
            }
        }

        return entries
            .OrderByDescending(e => e.TimestampUtc)
            .Take(maxEntries)
            .ToArray();
    }

    public void Dispose()
    {
        _writeLock.Dispose();
    }
}
