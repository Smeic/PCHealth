using System.Globalization;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.SystemInfo;
using PCHealth.Infrastructure.Local.Adapters;

namespace PCHealth.Infrastructure.Local.Services;

public sealed class LocalSystemInfoService : ISystemInfoService
{
    private const double WarningThresholdPercent = 85.0;
    private const double CriticalThresholdPercent = 95.0;

    private readonly IWmiQueryExecutor _wmi;
    private readonly IDriveInfoProvider _driveProvider;

    public LocalSystemInfoService(IWmiQueryExecutor wmi, IDriveInfoProvider driveProvider)
    {
        _wmi = wmi ?? throw new ArgumentNullException(nameof(wmi));
        _driveProvider = driveProvider ?? throw new ArgumentNullException(nameof(driveProvider));
    }

    public async Task<SystemSnapshot> GetSystemSnapshotAsync(
        MachineTarget target,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        progress?.Report("Recopilando unidades de disco...");
        var disks = await GetDiskDrivesAsync(target, cancellationToken).ConfigureAwait(false);

        var hardware = await GetHardwareSummaryAsync(target, progress, cancellationToken).ConfigureAwait(false);

        progress?.Report("Instantánea del equipo completada.");
        return new SystemSnapshot(
            MachineName: hardware.MachineName,
            CollectedAtUtc: DateTimeOffset.UtcNow,
            Hardware: hardware,
            Disks: disks);
    }

    public Task<IReadOnlyList<DiskDriveInfo>> GetDiskDrivesAsync(
        MachineTarget target,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        return Task.Run<IReadOnlyList<DiskDriveInfo>>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            var result = new List<DiskDriveInfo>();
            foreach (var raw in _driveProvider.GetDrives())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!raw.IsReady || raw.TotalSizeBytes <= 0)
                {
                    continue;
                }

                var freeBytes = Math.Clamp(raw.AvailableFreeSpaceBytes, 0, raw.TotalSizeBytes);
                var usedBytes = raw.TotalSizeBytes - freeBytes;
                var usedPercent = Math.Round((double)usedBytes / raw.TotalSizeBytes * 100.0, 1);

                var alert = usedPercent >= CriticalThresholdPercent
                    ? DiskAlertLevel.Critical
                    : usedPercent >= WarningThresholdPercent
                        ? DiskAlertLevel.Warning
                        : DiskAlertLevel.Normal;

                result.Add(new DiskDriveInfo(
                    Name: raw.Name,
                    VolumeLabel: string.IsNullOrWhiteSpace(raw.VolumeLabel) ? "Sin etiqueta" : raw.VolumeLabel.Trim(),
                    DriveFormat: string.IsNullOrWhiteSpace(raw.DriveFormat) ? "Desconocido" : raw.DriveFormat,
                    DriveType: raw.DriveType,
                    TotalBytes: raw.TotalSizeBytes,
                    FreeBytes: freeBytes,
                    UsedBytes: usedBytes,
                    UsedPercentage: usedPercent,
                    AlertLevel: alert));
            }

            return result
                .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }, cancellationToken);
    }

    public async Task<HardwareSummary> GetHardwareSummaryAsync(
        MachineTarget target,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        progress?.Report("Consultando sistema operativo y memoria...");
        var osRows = await _wmi.QueryAsync(
            "SELECT CSName, Caption, Version, LastBootUpTime, TotalVisibleMemorySize, FreePhysicalMemory FROM Win32_OperatingSystem",
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var osRow = osRows.Count > 0 ? osRows[0] : null;

        progress?.Report("Consultando procesador (CPU)...");
        var cpuRows = await _wmi.QueryAsync(
            "SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, Architecture FROM Win32_Processor",
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var cpuRow = cpuRows.Count > 0 ? cpuRows[0] : null;

        progress?.Report("Consultando módulos de memoria RAM...");
        var memRows = await _wmi.QueryAsync(
            "SELECT BankLabel, Manufacturer, Capacity, Speed, SMBIOSMemoryType, MemoryType FROM Win32_PhysicalMemory",
            cancellationToken: cancellationToken).ConfigureAwait(false);

        progress?.Report("Consultando adaptadores gráficos (GPU)...");
        var gpuRows = await _wmi.QueryAsync(
            "SELECT Name, DriverVersion, AdapterRAM, VideoProcessor FROM Win32_VideoController",
            cancellationToken: cancellationToken).ConfigureAwait(false);

        progress?.Report("Consultando placa base y BIOS...");
        var boardRows = await _wmi.QueryAsync(
            "SELECT Manufacturer, Product, SerialNumber FROM Win32_BaseBoard",
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var biosRows = await _wmi.QueryAsync(
            "SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS",
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var machineName = GetString(osRow, "CSName", Environment.MachineName);
        var osCaption = GetString(osRow, "Caption", Environment.OSVersion.VersionString);
        var osVersion = GetString(osRow, "Version", Environment.OSVersion.Version.ToString());
        var bootTime = ParseDmtfDateTime(GetString(osRow, "LastBootUpTime", string.Empty));
        var uptime = bootTime.HasValue && bootTime.Value <= DateTimeOffset.UtcNow
            ? DateTimeOffset.UtcNow - bootTime.Value
            : TimeSpan.FromMilliseconds(Environment.TickCount64);

        var cpu = new CpuInfo(
            Name: GetString(cpuRow, "Name", "Procesador desconocido"),
            Manufacturer: GetString(cpuRow, "Manufacturer", "Desconocido"),
            PhysicalCores: GetInt(cpuRow, "NumberOfCores"),
            LogicalProcessors: GetInt(cpuRow, "NumberOfLogicalProcessors", Environment.ProcessorCount),
            MaxClockSpeedMhz: GetInt(cpuRow, "MaxClockSpeed"),
            Architecture: MapCpuArchitecture(GetInt(cpuRow, "Architecture", -1)));

        var modules = memRows.Select(row => new MemoryModuleInfo(
            BankLabel: GetString(row, "BankLabel", "Ranura"),
            Manufacturer: GetString(row, "Manufacturer", "Desconocido"),
            CapacityBytes: GetLong(row, "Capacity"),
            SpeedMhz: GetInt(row, "Speed"),
            MemoryType: MapMemoryType(GetInt(row, "SMBIOSMemoryType"), GetInt(row, "MemoryType"))))
            .ToArray();

        // Win32_OperatingSystem expone TotalVisibleMemorySize y FreePhysicalMemory en KB.
        var totalRamBytes = GetLong(osRow, "TotalVisibleMemorySize") * 1024L;
        if (totalRamBytes <= 0 && modules.Length > 0)
        {
            totalRamBytes = modules.Sum(m => m.CapacityBytes);
        }

        var freeRamBytes = Math.Clamp(GetLong(osRow, "FreePhysicalMemory") * 1024L, 0, Math.Max(totalRamBytes, 0));
        var usedRamBytes = Math.Max(0, totalRamBytes - freeRamBytes);
        var usedRamPercent = totalRamBytes > 0
            ? Math.Round((double)usedRamBytes / totalRamBytes * 100.0, 1)
            : 0.0;

        var memory = new MemoryInfo(
            TotalBytes: totalRamBytes,
            AvailableBytes: freeRamBytes,
            UsedBytes: usedRamBytes,
            UsedPercentage: usedRamPercent,
            Modules: modules);

        var gpus = gpuRows.Select(row => new GpuInfo(
            Name: GetString(row, "Name", "Adaptador gráfico"),
            DriverVersion: GetString(row, "DriverVersion", "Desconocido"),
            AdapterRamBytes: GetLong(row, "AdapterRAM"),
            VideoProcessor: GetString(row, "VideoProcessor", "Desconocido")))
            .ToArray();

        var boardRow = boardRows.Count > 0 ? boardRows[0] : null;
        var biosRow = biosRows.Count > 0 ? biosRows[0] : null;

        var motherboardBios = new MotherboardBiosInfo(
            BoardManufacturer: GetString(boardRow, "Manufacturer", "Desconocido"),
            BoardProduct: GetString(boardRow, "Product", "Desconocido"),
            BoardSerialNumber: GetString(boardRow, "SerialNumber", "No disponible"),
            BiosManufacturer: GetString(biosRow, "Manufacturer", "Desconocido"),
            BiosVersion: GetString(biosRow, "SMBIOSBIOSVersion", "Desconocido"),
            BiosReleaseDate: ParseDmtfDateTime(GetString(biosRow, "ReleaseDate", string.Empty)));

        return new HardwareSummary(
            MachineName: machineName,
            OsCaption: osCaption,
            OsVersion: osVersion,
            Uptime: uptime,
            Cpu: cpu,
            Memory: memory,
            Gpus: gpus,
            MotherboardBios: motherboardBios);
    }

    private static string GetString(IReadOnlyDictionary<string, object?>? row, string key, string fallback)
    {
        if (row is not null && row.TryGetValue(key, out var val) && val is not null)
        {
            var str = Convert.ToString(val, CultureInfo.InvariantCulture)?.Trim();
            if (!string.IsNullOrWhiteSpace(str))
            {
                return str;
            }
        }

        return fallback;
    }

    private static int GetInt(IReadOnlyDictionary<string, object?>? row, string key, int fallback = 0)
    {
        if (row is not null && row.TryGetValue(key, out var val) && val is not null)
        {
            try
            {
                return Convert.ToInt32(val, CultureInfo.InvariantCulture);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException or InvalidCastException)
            {
                return fallback;
            }
        }

        return fallback;
    }

    private static long GetLong(IReadOnlyDictionary<string, object?>? row, string key, long fallback = 0)
    {
        if (row is not null && row.TryGetValue(key, out var val) && val is not null)
        {
            try
            {
                return Convert.ToInt64(val, CultureInfo.InvariantCulture);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException or InvalidCastException)
            {
                return fallback;
            }
        }

        return fallback;
    }

    public static DateTimeOffset? ParseDmtfDateTime(string? dmtf)
    {
        if (string.IsNullOrWhiteSpace(dmtf) || dmtf.Length < 14)
        {
            return null;
        }

        if (!int.TryParse(dmtf[..4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var year) ||
            !int.TryParse(dmtf[4..6], NumberStyles.Integer, CultureInfo.InvariantCulture, out var month) ||
            !int.TryParse(dmtf[6..8], NumberStyles.Integer, CultureInfo.InvariantCulture, out var day) ||
            !int.TryParse(dmtf[8..10], NumberStyles.Integer, CultureInfo.InvariantCulture, out var hour) ||
            !int.TryParse(dmtf[10..12], NumberStyles.Integer, CultureInfo.InvariantCulture, out var minute) ||
            !int.TryParse(dmtf[12..14], NumberStyles.Integer, CultureInfo.InvariantCulture, out var second))
        {
            return null;
        }

        try
        {
            var offset = TimeSpan.Zero;
            if (dmtf.Length >= 25 && (dmtf[21] == '+' || dmtf[21] == '-') &&
                int.TryParse(dmtf[22..25], NumberStyles.Integer, CultureInfo.InvariantCulture, out var offsetMinutes))
            {
                offset = TimeSpan.FromMinutes(dmtf[21] == '-' ? -offsetMinutes : offsetMinutes);
            }

            return new DateTimeOffset(year, month, day, hour, minute, second, offset).ToUniversalTime();
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static string MapCpuArchitecture(int code) => code switch
    {
        0 => "x86",
        5 => "ARM",
        9 => "x64",
        12 => "ARM64",
        _ => "Desconocida"
    };

    private static string MapMemoryType(int smbiosType, int legacyType)
    {
        var type = smbiosType > 0 ? smbiosType : legacyType;
        return type switch
        {
            20 => "DDR",
            21 => "DDR2",
            24 => "DDR3",
            26 => "DDR4",
            30 => "LPDDR4",
            34 => "DDR5",
            35 => "LPDDR5",
            _ => "RAM"
        };
    }
}
