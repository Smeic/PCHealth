namespace PCHealth.Core.Models.SystemInfo;

public enum DiskAlertLevel
{
    Normal = 0,
    Warning = 1,
    Critical = 2
}

public sealed record DiskDriveInfo(
    string Name,
    string VolumeLabel,
    string DriveFormat,
    string DriveType,
    long TotalBytes,
    long FreeBytes,
    long UsedBytes,
    double UsedPercentage,
    DiskAlertLevel AlertLevel);

public sealed record CpuInfo(
    string Name,
    string Manufacturer,
    int PhysicalCores,
    int LogicalProcessors,
    int MaxClockSpeedMhz,
    string Architecture);

public sealed record MemoryModuleInfo(
    string BankLabel,
    string Manufacturer,
    long CapacityBytes,
    int SpeedMhz,
    string MemoryType);

public sealed record MemoryInfo(
    long TotalBytes,
    long AvailableBytes,
    long UsedBytes,
    double UsedPercentage,
    IReadOnlyList<MemoryModuleInfo> Modules);

public sealed record GpuInfo(
    string Name,
    string DriverVersion,
    long AdapterRamBytes,
    string VideoProcessor);

public sealed record MotherboardBiosInfo(
    string BoardManufacturer,
    string BoardProduct,
    string BoardSerialNumber,
    string BiosManufacturer,
    string BiosVersion,
    DateTimeOffset? BiosReleaseDate);

public sealed record HardwareSummary(
    string MachineName,
    string OsCaption,
    string OsVersion,
    TimeSpan Uptime,
    CpuInfo Cpu,
    MemoryInfo Memory,
    IReadOnlyList<GpuInfo> Gpus,
    MotherboardBiosInfo MotherboardBios);

public sealed record SystemSnapshot(
    string MachineName,
    DateTimeOffset CollectedAtUtc,
    HardwareSummary Hardware,
    IReadOnlyList<DiskDriveInfo> Disks);
