namespace PCHealth.Infrastructure.Local.Adapters;

public sealed record FileEntryInfo(
    string FullPath,
    long SizeBytes,
    bool IsReparsePoint);

public interface IFileSystemAdapter
{
    bool DirectoryExists(string path);
    bool IsReparsePoint(string path);
    IReadOnlyList<FileEntryInfo> EnumerateFilesSafely(string rootDirectory, CancellationToken cancellationToken = default);
    IReadOnlyList<string> EnumerateSubdirectoriesBottomUp(string rootDirectory, CancellationToken cancellationToken = default);
    long CalculateDirectorySizeSafely(string directoryPath, CancellationToken cancellationToken = default);
    void DeleteFile(string filePath);
    void TryDeleteEmptyDirectory(string directoryPath);
}

public sealed class SafeFileSystemAdapter : IFileSystemAdapter
{
    public bool DirectoryExists(string path) => !string.IsNullOrWhiteSpace(path) && Directory.Exists(path);

    public bool IsReparsePoint(string path)
    {
        try
        {
            var attrs = File.GetAttributes(path);
            return (attrs & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    public IReadOnlyList<FileEntryInfo> EnumerateFilesSafely(string rootDirectory, CancellationToken cancellationToken = default)
    {
        var files = new List<FileEntryInfo>();
        if (!DirectoryExists(rootDirectory) || IsReparsePoint(rootDirectory))
        {
            return files;
        }

        var normalizedRoot = EnsureTrailingSeparator(Path.GetFullPath(rootDirectory));
        var pendingDirs = new Stack<string>();
        pendingDirs.Push(Path.GetFullPath(rootDirectory));

        while (pendingDirs.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var currentDir = pendingDirs.Pop();

            if (IsReparsePoint(currentDir))
            {
                continue;
            }

            try
            {
                foreach (var filePath in Directory.EnumerateFiles(currentDir))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        var full = Path.GetFullPath(filePath);
                        if (!full.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var info = new FileInfo(full);
                        var isReparse = (info.Attributes & FileAttributes.ReparsePoint) != 0;
                        files.Add(new FileEntryInfo(full, isReparse ? 0 : info.Length, isReparse));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Omitir archivos inaccesibles.
                    }
                }

                foreach (var subDir in Directory.EnumerateDirectories(currentDir))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var fullSub = Path.GetFullPath(subDir);
                    if (fullSub.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase) && !IsReparsePoint(fullSub))
                    {
                        pendingDirs.Push(fullSub);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Omitir subdirectorios inaccesibles.
            }
        }

        return files;
    }

    public IReadOnlyList<string> EnumerateSubdirectoriesBottomUp(string rootDirectory, CancellationToken cancellationToken = default)
    {
        var all = new List<string>();
        if (!DirectoryExists(rootDirectory) || IsReparsePoint(rootDirectory))
        {
            return all;
        }

        var normalizedRoot = EnsureTrailingSeparator(Path.GetFullPath(rootDirectory));
        var pending = new Stack<string>();
        pending.Push(Path.GetFullPath(rootDirectory));

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = pending.Pop();

            try
            {
                foreach (var subDir in Directory.EnumerateDirectories(current))
                {
                    var fullSub = Path.GetFullPath(subDir);
                    if (fullSub.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase) && !IsReparsePoint(fullSub))
                    {
                        all.Add(fullSub);
                        pending.Push(fullSub);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Ignorar directorios bloqueados.
            }
        }

        all.Sort((a, b) => b.Length.CompareTo(a.Length));
        return all;
    }

    public long CalculateDirectorySizeSafely(string directoryPath, CancellationToken cancellationToken = default)
    {
        if (!DirectoryExists(directoryPath) || IsReparsePoint(directoryPath))
        {
            return 0;
        }

        long total = 0;
        foreach (var file in EnumerateFilesSafely(directoryPath, cancellationToken))
        {
            if (!file.IsReparsePoint)
            {
                total += file.SizeBytes;
            }
        }

        return total;
    }

    public void DeleteFile(string filePath)
    {
        if (IsReparsePoint(filePath))
        {
            throw new InvalidOperationException("No se permite eliminar enlaces simbólicos o reparse points.");
        }

        var attrs = File.GetAttributes(filePath);
        if ((attrs & FileAttributes.ReadOnly) != 0)
        {
            File.SetAttributes(filePath, attrs & ~FileAttributes.ReadOnly);
        }

        File.Delete(filePath);
    }

    public void TryDeleteEmptyDirectory(string directoryPath)
    {
        if (!DirectoryExists(directoryPath) || IsReparsePoint(directoryPath))
        {
            return;
        }

        try
        {
            if (!Directory.EnumerateFileSystemEntries(directoryPath).Any())
            {
                // Solo elimina subcarpetas temporales completamente vacías (nunca recursivo ni perfiles).
                Directory.Delete(directoryPath, recursive: false);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Ignorar directorios temporales en uso.
        }
    }

    private static string EnsureTrailingSeparator(string path) =>
        path.EndsWith(Path.DirectorySeparatorChar) ? path : path + Path.DirectorySeparatorChar;
}
