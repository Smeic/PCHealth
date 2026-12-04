using System.Globalization;
using System.Security.Principal;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Audit;
using PCHealth.Core.Models.Cleanup;
using PCHealth.Core.Models.Fleet;
using PCHealth.Infrastructure.Local.Adapters;

namespace PCHealth.Infrastructure.Local.Services;

public sealed class LocalCleanupService : ICleanupService
{
    private const int MaxSkippedSamples = 25;

    private static readonly HashSet<string> ProtectedSystemSids = new(StringComparer.OrdinalIgnoreCase)
    {
        "S-1-5-18", // LocalSystem
        "S-1-5-19", // LocalService
        "S-1-5-20"  // NetworkService
    };

    private readonly IFileSystemAdapter _fileSystem;
    private readonly IWmiQueryExecutor _wmi;
    private readonly IUserProfileDeleter _profileDeleter;
    private readonly IMaintenanceAuditLogger _auditLogger;
    private readonly Func<DateTimeOffset> _utcNowProvider;
    private readonly Func<TempCleanupScope, IReadOnlyList<string>>? _tempRootsOverride;

    public LocalCleanupService(
        IFileSystemAdapter fileSystem,
        IWmiQueryExecutor wmi,
        IUserProfileDeleter profileDeleter,
        IMaintenanceAuditLogger auditLogger,
        Func<DateTimeOffset>? utcNowProvider = null,
        Func<TempCleanupScope, IReadOnlyList<string>>? tempRootsOverride = null)
    {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _wmi = wmi ?? throw new ArgumentNullException(nameof(wmi));
        _profileDeleter = profileDeleter ?? throw new ArgumentNullException(nameof(profileDeleter));
        _auditLogger = auditLogger ?? throw new ArgumentNullException(nameof(auditLogger));
        _utcNowProvider = utcNowProvider ?? (() => DateTimeOffset.UtcNow);
        _tempRootsOverride = tempRootsOverride;
    }

    public async Task<TempCleanupReport> CleanTemporaryFilesAsync(
        MachineTarget target,
        TempCleanupScope scope,
        bool dryRun = true,
        IProgress<CleanupProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (scope == TempCleanupScope.None)
        {
            throw new ArgumentException("Selecciona al menos una ubicación temporal (usuario o sistema).", nameof(scope));
        }

        progress?.Report(new CleanupProgress(
            dryRun ? "Simulación de temporales" : "Limpieza de temporales",
            5,
            0,
            0,
            "Resolviendo directorios temporales autorizados..."));

        var roots = await ResolveTempRootsAsync(scope, cancellationToken).ConfigureAwait(false);
        var evaluated = 0;
        var deleted = 0;
        var skipped = 0;
        long reclaimedBytes = 0;
        var skippedSamples = new List<TempCleanupSkippedItem>();

        var allFilesByRoot = new List<(string Root, IReadOnlyList<FileEntryInfo> Files)>();
        foreach (var root in roots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_fileSystem.DirectoryExists(root) || _fileSystem.IsReparsePoint(root))
            {
                continue;
            }

            var files = _fileSystem.EnumerateFilesSafely(root, cancellationToken);
            allFilesByRoot.Add((root, files));
        }

        var totalFiles = allFilesByRoot.Sum(x => x.Files.Count);

        foreach (var (root, files) in allFilesByRoot)
        {
            var normalizedRoot = EnsureTrailingSeparator(Path.GetFullPath(root));

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                evaluated++;

                var fullPath = Path.GetFullPath(file.FullPath);
                if (!fullPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
                {
                    skipped++;
                    AddSkippedSample(skippedSamples, fullPath, "Ruta fuera del directorio temporal autorizado.");
                    continue;
                }

                if (file.IsReparsePoint)
                {
                    skipped++;
                    AddSkippedSample(skippedSamples, fullPath, "Enlace simbólico / reparse point omitido por seguridad.");
                    continue;
                }

                if (dryRun)
                {
                    deleted++;
                    reclaimedBytes += file.SizeBytes;
                }
                else
                {
                    try
                    {
                        _fileSystem.DeleteFile(fullPath);
                        deleted++;
                        reclaimedBytes += file.SizeBytes;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                    {
                        skipped++;
                        AddSkippedSample(skippedSamples, fullPath, ex.Message);
                    }
                }

                if (evaluated % 50 == 0 || evaluated == totalFiles)
                {
                    var pct = totalFiles == 0 ? 90 : Math.Clamp((int)(10 + (evaluated * 85.0 / totalFiles)), 10, 95);
                    progress?.Report(new CleanupProgress(
                        dryRun ? "Simulación de temporales" : "Limpieza de temporales",
                        pct,
                        evaluated,
                        reclaimedBytes,
                        dryRun
                            ? $"Simulando: {evaluated}/{totalFiles} archivos evaluados..."
                            : $"Limpiando: {deleted} eliminados, {skipped} omitidos..."));
                }
            }

            if (!dryRun)
            {
                foreach (var subDir in _fileSystem.EnumerateSubdirectoriesBottomUp(root, cancellationToken))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    _fileSystem.TryDeleteEmptyDirectory(subDir);
                }
            }
        }

        var report = new TempCleanupReport(
            MachineName: Environment.MachineName,
            Scope: scope,
            DryRun: dryRun,
            FilesEvaluated: evaluated,
            FilesDeleted: deleted,
            FilesSkipped: skipped,
            ReclaimedBytes: reclaimedBytes,
            ScannedRoots: allFilesByRoot.Select(x => x.Root).ToArray(),
            SkippedSamples: skippedSamples,
            CompletedAtUtc: _utcNowProvider());

        progress?.Report(new CleanupProgress(
            dryRun ? "Simulación completada" : "Limpieza completada",
            100,
            evaluated,
            reclaimedBytes,
            dryRun
                ? $"Simulación finalizada: {deleted} archivo(s) elegibles ({reclaimedBytes} bytes)."
                : $"Limpieza finalizada: {deleted} eliminados, {skipped} omitidos ({reclaimedBytes} bytes liberados)."));

        await _auditLogger.LogAsync(new MaintenanceAuditEntry(
            Id: Guid.NewGuid(),
            TimestampUtc: _utcNowProvider(),
            OperatorIdentity: Environment.UserName,
            TargetHostname: report.MachineName,
            ActionType: MaintenanceActionType.TempCleanup,
            DryRun: dryRun,
            Succeeded: true,
            Severity: skipped > 0 ? AuditSeverity.Warning : AuditSeverity.Information,
            Summary: dryRun
                ? $"[SIMULACIÓN] Temporales ({scope}): {deleted} archivos elegibles, {reclaimedBytes} bytes estimados."
                : $"Temporales ({scope}): {deleted} archivos eliminados, {skipped} omitidos, {reclaimedBytes} bytes liberados.",
            Details: string.Join(Environment.NewLine, report.ScannedRoots)),
            CancellationToken.None).ConfigureAwait(false);

        return report;
    }

    public async Task<IReadOnlyList<InactiveProfileInfo>> GetInactiveUserProfilesAsync(
        MachineTarget target,
        int minInactiveDays,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (minInactiveDays < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(minInactiveDays), "Los días de inactividad no pueden ser negativos.");
        }

        var now = _utcNowProvider();
        var currentSid = GetCurrentUserSidSafe();

        var rows = await _wmi.QueryAsync(
            "SELECT SID, LocalPath, LastUseTime, Special, Loaded FROM Win32_UserProfile WHERE Special = False AND Loaded = False",
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var eligible = new List<InactiveProfileInfo>();

        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var sid = GetString(row, "SID");
            var localPath = GetString(row, "LocalPath");
            var special = GetBool(row, "Special", defaultValue: true);
            var loaded = GetBool(row, "Loaded", defaultValue: true);

            // Barrera estricta en código (no confiar únicamente en la cláusula WHERE de WMI)
            if (!IsSafeCandidateProfile(sid, localPath, special, loaded, currentSid))
            {
                continue;
            }

            var lastUseUtc = LocalSystemInfoService.ParseDmtfDateTime(GetString(row, "LastUseTime"));
            if (!lastUseUtc.HasValue)
            {
                continue;
            }

            var inactiveDays = (int)Math.Floor((now - lastUseUtc.Value).TotalDays);
            if (inactiveDays < minInactiveDays)
            {
                continue;
            }

            var estimatedBytes = _fileSystem.CalculateDirectorySizeSafely(localPath!, cancellationToken);
            var accountName = ResolveAccountNameFromSidOrPath(sid!, localPath!);

            eligible.Add(new InactiveProfileInfo(
                Sid: sid!,
                AccountName: accountName,
                LocalPath: localPath!,
                LastUseTimeUtc: lastUseUtc,
                InactiveDays: inactiveDays,
                EstimatedSizeBytes: estimatedBytes,
                Special: false,
                Loaded: false));
        }

        return eligible
            .OrderByDescending(p => p.InactiveDays)
            .ThenBy(p => p.AccountName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<ProfileCleanupReport> DeleteInactiveProfilesAsync(
        MachineTarget target,
        IReadOnlyCollection<string> profileSids,
        int minInactiveDays,
        bool dryRun = true,
        IProgress<CleanupProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(profileSids);

        var requestedSids = profileSids
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (requestedSids.Length == 0)
        {
            throw new ArgumentException("Selecciona al menos un perfil inactivo para procesar.", nameof(profileSids));
        }

        progress?.Report(new CleanupProgress(
            dryRun ? "Simulación de perfiles" : "Eliminación de perfiles",
            10,
            0,
            0,
            "Revalidando reglas de seguridad (Special=False, Loaded=False) vía Win32_UserProfile..."));

        // Revalidar siempre desde Win32_UserProfile antes de borrar nada
        var eligibleProfiles = await GetInactiveUserProfilesAsync(target, minInactiveDays, cancellationToken)
            .ConfigureAwait(false);
        var eligibleBySid = eligibleProfiles.ToDictionary(p => p.Sid, StringComparer.OrdinalIgnoreCase);

        var results = new List<ProfileDeletionItemResult>(requestedSids.Length);
        var deletedCount = 0;
        long reclaimedBytes = 0;

        for (var i = 0; i < requestedSids.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sid = requestedSids[i];

            if (!eligibleBySid.TryGetValue(sid, out var profile))
            {
                results.Add(new ProfileDeletionItemResult(
                    Sid: sid,
                    LocalPath: string.Empty,
                    Deleted: false,
                    DryRun: dryRun,
                    ErrorMessage: "Rechazado por seguridad: el perfil no cumple Special=False, Loaded=False o el umbral de inactividad."));
                continue;
            }

            if (dryRun)
            {
                deletedCount++;
                reclaimedBytes += profile.EstimatedSizeBytes;
                results.Add(new ProfileDeletionItemResult(
                    Sid: profile.Sid,
                    LocalPath: profile.LocalPath,
                    Deleted: false,
                    DryRun: true));
            }
            else
            {
                try
                {
                    await _profileDeleter.DeleteProfileBySidAsync(profile.Sid, profile.LocalPath, cancellationToken)
                        .ConfigureAwait(false);
                    deletedCount++;
                    reclaimedBytes += profile.EstimatedSizeBytes;
                    results.Add(new ProfileDeletionItemResult(
                        Sid: profile.Sid,
                        LocalPath: profile.LocalPath,
                        Deleted: true,
                        DryRun: false));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    results.Add(new ProfileDeletionItemResult(
                        Sid: profile.Sid,
                        LocalPath: profile.LocalPath,
                        Deleted: false,
                        DryRun: false,
                        ErrorMessage: ex.Message));
                }
            }

            var pct = Math.Clamp((int)(15 + ((i + 1) * 80.0 / requestedSids.Length)), 15, 95);
            progress?.Report(new CleanupProgress(
                dryRun ? "Simulación de perfiles" : "Eliminación de perfiles",
                pct,
                i + 1,
                reclaimedBytes,
                $"Procesado perfil {profile.AccountName} ({i + 1}/{requestedSids.Length})..."));
        }

        var report = new ProfileCleanupReport(
            MachineName: Environment.MachineName,
            DryRun: dryRun,
            MinInactiveDays: minInactiveDays,
            ProfilesEvaluated: requestedSids.Length,
            ProfilesDeleted: deletedCount,
            Results: results,
            CompletedAtUtc: _utcNowProvider());

        var hasErrors = results.Any(r => !string.IsNullOrWhiteSpace(r.ErrorMessage));
        var severity = hasErrors ? AuditSeverity.Warning : AuditSeverity.Information;

        progress?.Report(new CleanupProgress(
            dryRun ? "Simulación completada" : "Eliminación completada",
            100,
            requestedSids.Length,
            reclaimedBytes,
            dryRun
                ? $"Simulación completada: {deletedCount} perfil(es) elegible(s) para borrado seguro."
                : $"Eliminación completada: {deletedCount} de {requestedSids.Length} perfil(es) eliminados vía Win32_UserProfile."));

        await _auditLogger.LogAsync(new MaintenanceAuditEntry(
            Id: Guid.NewGuid(),
            TimestampUtc: _utcNowProvider(),
            OperatorIdentity: Environment.UserName,
            TargetHostname: report.MachineName,
            ActionType: MaintenanceActionType.ProfileDeletion,
            DryRun: dryRun,
            Succeeded: !hasErrors,
            Severity: severity,
            Summary: dryRun
                ? $"[SIMULACIÓN] Perfiles inactivos (>={minInactiveDays} d): {deletedCount}/{requestedSids.Length} elegibles."
                : $"Perfiles inactivos (>={minInactiveDays} d): {deletedCount}/{requestedSids.Length} eliminados mediante Win32_UserProfile.",
            Details: string.Join(Environment.NewLine, results.Select(r =>
                $"{r.Sid} ({r.LocalPath}) -> {(r.DryRun ? "DRY-RUN" : r.Deleted ? "DELETED" : "REJECTED/ERROR")} {r.ErrorMessage}".Trim()))),
            CancellationToken.None).ConfigureAwait(false);

        return report;
    }

    private async Task<IReadOnlyList<string>> ResolveTempRootsAsync(TempCleanupScope scope, CancellationToken cancellationToken)
    {
        if (_tempRootsOverride is not null)
        {
            return _tempRootsOverride(scope);
        }

        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (scope.HasFlag(TempCleanupScope.SystemTemp))
        {
            var windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (!string.IsNullOrWhiteSpace(windir))
            {
                roots.Add(Path.Combine(windir, "Temp"));
            }
        }

        if (scope.HasFlag(TempCleanupScope.UserTemp))
        {
            var currentTemp = Path.GetTempPath();
            if (!string.IsNullOrWhiteSpace(currentTemp))
            {
                roots.Add(Path.GetFullPath(currentTemp));
            }

            // Cuando el agente corre como servicio LocalSystem, incluir también AppData\Local\Temp de perfiles no especiales
            try
            {
                var profiles = await _wmi.QueryAsync(
                    "SELECT SID, LocalPath, Special FROM Win32_UserProfile WHERE Special = False",
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                foreach (var row in profiles)
                {
                    var isSpecial = GetBool(row, "Special", defaultValue: true);
                    var localPath = GetString(row, "LocalPath");
                    if (!isSpecial && !string.IsNullOrWhiteSpace(localPath))
                    {
                        var userTemp = Path.Combine(localPath, "AppData", "Local", "Temp");
                        if (_fileSystem.DirectoryExists(userTemp))
                        {
                            roots.Add(Path.GetFullPath(userTemp));
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Si WMI falla al enumerar perfiles, mantener al menos Path.GetTempPath().
            }
        }

        return roots.ToArray();
    }

    private static bool IsSafeCandidateProfile(
        string? sid,
        string? localPath,
        bool special,
        bool loaded,
        string? currentUserSid)
    {
        if (special || loaded)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(sid) || string.IsNullOrWhiteSpace(localPath))
        {
            return false;
        }

        if (ProtectedSystemSids.Contains(sid) || !sid.StartsWith("S-1-5-21-", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(currentUserSid) &&
            string.Equals(sid, currentUserSid, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Excluir cuentas integradas (RID -500 Administrador, -501 Invitado)
        if (sid.EndsWith("-500", StringComparison.Ordinal) || sid.EndsWith("-501", StringComparison.Ordinal))
        {
            return false;
        }

        return true;
    }

    private static string? GetCurrentUserSidSafe()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return identity.User?.Value;
        }
        catch
        {
            return null;
        }
    }

    private static string ResolveAccountNameFromSidOrPath(string sid, string localPath)
    {
        try
        {
            var securityIdentifier = new SecurityIdentifier(sid);
            var account = securityIdentifier.Translate(typeof(NTAccount));
            if (!string.IsNullOrWhiteSpace(account.Value))
            {
                return account.Value;
            }
        }
        catch
        {
            // SID huérfano o dominio temporalmente inaccesible; usar nombre de carpeta del perfil.
        }

        return Path.GetFileName(localPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
    }

    private static void AddSkippedSample(List<TempCleanupSkippedItem> samples, string path, string reason)
    {
        if (samples.Count < MaxSkippedSamples)
        {
            samples.Add(new TempCleanupSkippedItem(path, reason));
        }
    }

    private static string? GetString(IReadOnlyDictionary<string, object?> row, string key) =>
        row.TryGetValue(key, out var val) && val is not null
            ? Convert.ToString(val, CultureInfo.InvariantCulture)?.Trim()
            : null;

    private static bool GetBool(IReadOnlyDictionary<string, object?> row, string key, bool defaultValue)
    {
        if (row.TryGetValue(key, out var val) && val is not null)
        {
            try
            {
                return Convert.ToBoolean(val, CultureInfo.InvariantCulture);
            }
            catch
            {
                return defaultValue;
            }
        }

        return defaultValue;
    }

    private static string EnsureTrailingSeparator(string path) =>
        path.EndsWith(Path.DirectorySeparatorChar) ? path : path + Path.DirectorySeparatorChar;
}
