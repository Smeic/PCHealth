using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Fleet;

namespace PCHealth.Infrastructure.Remote.Services;

public sealed partial class JsonMachineInventoryStore : IMachineInventoryStore, IDisposable
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private readonly string _storageFilePath;
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    public JsonMachineInventoryStore(string? storageFilePath = null)
    {
        _storageFilePath = string.IsNullOrWhiteSpace(storageFilePath)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PCHealth",
                "machines.json")
            : storageFilePath;
    }

    public async Task<IReadOnlyList<MachineTarget>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await _syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var items = await LoadUnsafeAsync(cancellationToken).ConfigureAwait(false);
            return items.OrderBy(m => m.DisplayName, StringComparer.OrdinalIgnoreCase).ToArray();
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task UpsertAsync(MachineTarget target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ValidateTarget(target);

        var normalized = Normalize(target);

        await _syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var items = await LoadUnsafeAsync(cancellationToken).ConfigureAwait(false);
            var existingIndex = items.FindIndex(m =>
                m.Id == normalized.Id ||
                string.Equals(m.Hostname, normalized.Hostname, StringComparison.OrdinalIgnoreCase));

            if (existingIndex >= 0)
            {
                var existingId = items[existingIndex].Id;
                items[existingIndex] = normalized with { Id = existingId };
            }
            else
            {
                items.Add(normalized);
            }

            await SaveUnsafeAsync(items, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task RemoveAsync(Guid targetId, CancellationToken cancellationToken = default)
    {
        await _syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var items = await LoadUnsafeAsync(cancellationToken).ConfigureAwait(false);
            var removed = items.RemoveAll(m => m.Id == targetId);
            if (removed > 0)
            {
                await SaveUnsafeAsync(items, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<CsvImportResult> ImportFromCsvAsync(Stream csvStream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(csvStream);

        using var reader = new StreamReader(csvStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);

        var rawLines = new List<(int LineNumber, string Text)>();
        var lineNumber = 0;
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lineNumber++;
            if (!string.IsNullOrWhiteSpace(line))
            {
                rawLines.Add((lineNumber, line));
            }
        }

        if (rawLines.Count == 0)
        {
            return new CsvImportResult(0, 0, 0, Array.Empty<CsvImportError>());
        }

        var delimiter = DetectDelimiter(rawLines[0].Text);
        var startIndex = 0;

        var firstColumns = ParseCsvLine(rawLines[0].Text, delimiter);
        if (firstColumns.Count > 0 && string.Equals(firstColumns[0].Trim(), "Hostname", StringComparison.OrdinalIgnoreCase))
        {
            startIndex = 1;
        }

        var errors = new List<CsvImportError>();
        var seenInBatch = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var skippedDuplicates = 0;
        var parsedTargets = new List<MachineTarget>();

        for (var i = startIndex; i < rawLines.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (currentLineNo, rawText) = rawLines[i];
            var columns = ParseCsvLine(rawText, delimiter);

            var hostname = columns.Count > 0 ? columns[0].Trim() : string.Empty;
            if (!IsValidHostname(hostname))
            {
                errors.Add(new CsvImportError(currentLineNo, rawText, "Hostname vacío o con formato inválido."));
                continue;
            }

            if (!seenInBatch.Add(hostname))
            {
                skippedDuplicates++;
                continue;
            }

            var displayName = columns.Count > 1 && !string.IsNullOrWhiteSpace(columns[1])
                ? columns[1].Trim()
                : hostname;
            var group = columns.Count > 2 && !string.IsNullOrWhiteSpace(columns[2])
                ? columns[2].Trim()
                : null;

            var port = 5443;
            if (columns.Count > 3 && !string.IsNullOrWhiteSpace(columns[3]))
            {
                if (!int.TryParse(columns[3].Trim(), out port) || port is < 1 or > 65535)
                {
                    errors.Add(new CsvImportError(currentLineNo, rawText, $"Puerto inválido: '{columns[3].Trim()}'. Debe estar entre 1 y 65535."));
                    continue;
                }
            }

            var notes = columns.Count > 4 && !string.IsNullOrWhiteSpace(columns[4])
                ? columns[4].Trim()
                : null;

            parsedTargets.Add(new MachineTarget(
                Id: Guid.NewGuid(),
                Hostname: hostname,
                DisplayName: displayName,
                AgentPort: port,
                Group: group,
                Notes: notes));
        }

        var addedCount = 0;
        var updatedCount = 0;

        await _syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var existing = await LoadUnsafeAsync(cancellationToken).ConfigureAwait(false);

            foreach (var candidate in parsedTargets)
            {
                var idx = existing.FindIndex(m => string.Equals(m.Hostname, candidate.Hostname, StringComparison.OrdinalIgnoreCase));
                if (idx >= 0)
                {
                    existing[idx] = candidate with { Id = existing[idx].Id };
                    updatedCount++;
                }
                else
                {
                    existing.Add(candidate);
                    addedCount++;
                }
            }

            if (addedCount > 0 || updatedCount > 0)
            {
                await SaveUnsafeAsync(existing, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _syncLock.Release();
        }

        return new CsvImportResult(addedCount, updatedCount, skippedDuplicates, errors);
    }

    private async Task<List<MachineTarget>> LoadUnsafeAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_storageFilePath))
        {
            return new List<MachineTarget>();
        }

        await using var stream = File.OpenRead(_storageFilePath);
        var loaded = await JsonSerializer.DeserializeAsync<List<MachineTarget>>(stream, SerializerOptions, cancellationToken)
            .ConfigureAwait(false);
        return loaded ?? new List<MachineTarget>();
    }

    private async Task SaveUnsafeAsync(List<MachineTarget> items, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_storageFilePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = _storageFilePath + ".tmp";
        await using (var stream = File.Create(tempPath))
        {
            await JsonSerializer.SerializeAsync(stream, items, SerializerOptions, cancellationToken)
                .ConfigureAwait(false);
        }

        File.Move(tempPath, _storageFilePath, overwrite: true);
    }

    private static MachineTarget Normalize(MachineTarget target)
    {
        var hostname = target.Hostname.Trim();
        var displayName = string.IsNullOrWhiteSpace(target.DisplayName) ? hostname : target.DisplayName.Trim();
        var id = target.Id == Guid.Empty ? Guid.NewGuid() : target.Id;

        return target with
        {
            Id = id,
            Hostname = hostname,
            DisplayName = displayName,
            Group = string.IsNullOrWhiteSpace(target.Group) ? null : target.Group.Trim(),
            Notes = string.IsNullOrWhiteSpace(target.Notes) ? null : target.Notes.Trim()
        };
    }

    private static void ValidateTarget(MachineTarget target)
    {
        if (!IsValidHostname(target.Hostname))
        {
            throw new ArgumentException("El hostname del equipo es obligatorio y debe tener un formato válido.", nameof(target));
        }

        if (target.AgentPort is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(target), "El puerto del agente debe estar entre 1 y 65535.");
        }
    }

    public static bool IsValidHostname(string? hostname)
    {
        if (string.IsNullOrWhiteSpace(hostname))
        {
            return false;
        }

        var trimmed = hostname.Trim();
        if (trimmed.Length > 253)
        {
            return false;
        }

        return HostnameRegex().IsMatch(trimmed);
    }

    private static char DetectDelimiter(string headerOrFirstLine)
    {
        var semicolonCount = headerOrFirstLine.Count(c => c == ';');
        var commaCount = headerOrFirstLine.Count(c => c == ',');
        return semicolonCount > commaCount ? ';' : ',';
    }

    private static List<string> ParseCsvLine(string line, char delimiter)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (ch == delimiter && !inQuotes)
            {
                fields.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }

        fields.Add(current.ToString());
        return fields;
    }

    [GeneratedRegex(@"^[a-zA-Z0-9]([a-zA-Z0-9\-\.]*[a-zA-Z0-9])?$", RegexOptions.CultureInvariant)]
    private static partial Regex HostnameRegex();

    public void Dispose()
    {
        _syncLock.Dispose();
    }
}
