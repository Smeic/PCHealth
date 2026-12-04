using FluentAssertions;
using Moq;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.SystemInfo;
using PCHealth.Infrastructure.Local.Adapters;
using PCHealth.Infrastructure.Local.Services;
using Xunit;

namespace PCHealth.Tests.LocalInfrastructure;

public sealed class LocalSystemInfoServiceTests
{
    private static readonly MachineTarget DummyTarget = new(Guid.NewGuid(), "PC-01", "PC 01");

    [Fact]
    public async Task GetDiskDrivesAsync_FiltersUnreadyDrivesAndComputesAlertLevels()
    {
        var drivesMock = new Mock<IDriveInfoProvider>();
        drivesMock.Setup(d => d.GetDrives()).Returns(new[]
        {
            new RawDriveSnapshot("C:\\", "Windows", "NTFS", "Fixed", true, 1000, 300),     // 70% Normal
            new RawDriveSnapshot("D:\\", "Datos", "NTFS", "Fixed", true, 1000, 120),       // 88% Warning
            new RawDriveSnapshot("E:\\", "Backups", "NTFS", "Fixed", true, 1000, 30),      // 97% Critical
            new RawDriveSnapshot("F:\\", "", "", "CDRom", false, 0, 0)                     // Not ready -> skipped
        });

        var service = new LocalSystemInfoService(Mock.Of<IWmiQueryExecutor>(), drivesMock.Object);

        var disks = await service.GetDiskDrivesAsync(DummyTarget);

        disks.Should().HaveCount(3);
        disks[0].Name.Should().Be("C:\\");
        disks[0].AlertLevel.Should().Be(DiskAlertLevel.Normal);
        disks[0].UsedPercentage.Should().Be(70.0);

        disks[1].Name.Should().Be("D:\\");
        disks[1].AlertLevel.Should().Be(DiskAlertLevel.Warning);

        disks[2].Name.Should().Be("E:\\");
        disks[2].AlertLevel.Should().Be(DiskAlertLevel.Critical);
    }

    [Fact]
    public async Task GetSystemSnapshotAsync_MapsAllWmiHardwareSectionsAndReportsProgress()
    {
        var wmiMock = new Mock<IWmiQueryExecutor>();
        wmiMock.Setup(w => w.QueryAsync(It.Is<string>(q => q.Contains("Win32_OperatingSystem")), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IReadOnlyDictionary<string, object?>[]
            {
                new Dictionary<string, object?>
                {
                    ["CSName"] = "PC-CORP-01",
                    ["Caption"] = "Microsoft Windows 11 Enterprise",
                    ["Version"] = "10.0.26100",
                    ["LastBootUpTime"] = "20261203120000.000000+000",
                    ["TotalVisibleMemorySize"] = 16777216UL, // 16 GB in KB
                    ["FreePhysicalMemory"] = 4194304UL       // 4 GB in KB
                }
            });

        wmiMock.Setup(w => w.QueryAsync(It.Is<string>(q => q.Contains("Win32_Processor")), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IReadOnlyDictionary<string, object?>[]
            {
                new Dictionary<string, object?>
                {
                    ["Name"] = "Intel Core i7-13700",
                    ["Manufacturer"] = "GenuineIntel",
                    ["NumberOfCores"] = 16,
                    ["NumberOfLogicalProcessors"] = 24,
                    ["MaxClockSpeed"] = 5200,
                    ["Architecture"] = 9
                }
            });

        wmiMock.Setup(w => w.QueryAsync(It.Is<string>(q => q.Contains("Win32_PhysicalMemory")), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IReadOnlyDictionary<string, object?>[]
            {
                new Dictionary<string, object?>
                {
                    ["BankLabel"] = "BANK 0",
                    ["Manufacturer"] = "Kingston",
                    ["Capacity"] = 8589934592UL,
                    ["Speed"] = 4800,
                    ["SMBIOSMemoryType"] = 34
                },
                new Dictionary<string, object?>
                {
                    ["BankLabel"] = "BANK 1",
                    ["Manufacturer"] = "Kingston",
                    ["Capacity"] = 8589934592UL,
                    ["Speed"] = 4800,
                    ["SMBIOSMemoryType"] = 34
                }
            });

        wmiMock.Setup(w => w.QueryAsync(It.Is<string>(q => q.Contains("Win32_VideoController")), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IReadOnlyDictionary<string, object?>[]
            {
                new Dictionary<string, object?>
                {
                    ["Name"] = "Intel UHD Graphics 770",
                    ["DriverVersion"] = "31.0.101.5186",
                    ["AdapterRAM"] = 1073741824UL,
                    ["VideoProcessor"] = "Intel UHD"
                }
            });

        wmiMock.Setup(w => w.QueryAsync(It.Is<string>(q => q.Contains("Win32_BaseBoard")), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IReadOnlyDictionary<string, object?>[]
            {
                new Dictionary<string, object?>
                {
                    ["Manufacturer"] = "Dell Inc.",
                    ["Product"] = "0ABC12",
                    ["SerialNumber"] = "SN-999"
                }
            });

        wmiMock.Setup(w => w.QueryAsync(It.Is<string>(q => q.Contains("Win32_BIOS")), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IReadOnlyDictionary<string, object?>[]
            {
                new Dictionary<string, object?>
                {
                    ["Manufacturer"] = "Dell Inc.",
                    ["SMBIOSBIOSVersion"] = "1.18.0",
                    ["ReleaseDate"] = "20250615000000.000000+000"
                }
            });

        var drivesMock = new Mock<IDriveInfoProvider>();
        drivesMock.Setup(d => d.GetDrives()).Returns(new[]
        {
            new RawDriveSnapshot("C:\\", "OS", "NTFS", "Fixed", true, 500_000_000_000, 200_000_000_000)
        });

        var messages = new List<string>();
        var progress = new SyncProgress<string>(messages.Add);
        var service = new LocalSystemInfoService(wmiMock.Object, drivesMock.Object);

        var snapshot = await service.GetSystemSnapshotAsync(DummyTarget, progress);

        snapshot.MachineName.Should().Be("PC-CORP-01");
        snapshot.Disks.Should().ContainSingle();
        snapshot.Hardware.Cpu.Name.Should().Be("Intel Core i7-13700");
        snapshot.Hardware.Cpu.Architecture.Should().Be("x64");
        snapshot.Hardware.Memory.UsedPercentage.Should().Be(75.0);
        snapshot.Hardware.Memory.Modules.Should().HaveCount(2);
        snapshot.Hardware.Memory.Modules[0].MemoryType.Should().Be("DDR5");
        snapshot.Hardware.Gpus.Should().ContainSingle(g => g.Name == "Intel UHD Graphics 770");
        snapshot.Hardware.MotherboardBios.BiosVersion.Should().Be("1.18.0");
        snapshot.Hardware.MotherboardBios.BiosReleaseDate.Should().NotBeNull();
        messages.Should().NotBeEmpty();
    }

    [Fact]
    public async Task GetHardwareSummaryAsync_HandlesEmptyWmiResponsesWithoutThrowing()
    {
        var wmiMock = new Mock<IWmiQueryExecutor>();
        wmiMock.Setup(w => w.QueryAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<IReadOnlyDictionary<string, object?>>());

        var service = new LocalSystemInfoService(wmiMock.Object, Mock.Of<IDriveInfoProvider>());

        var summary = await service.GetHardwareSummaryAsync(DummyTarget);

        summary.Cpu.Name.Should().Be("Procesador desconocido");
        summary.Memory.Modules.Should().BeEmpty();
        summary.Gpus.Should().BeEmpty();
        summary.MotherboardBios.BiosVersion.Should().Be("Desconocido");
    }

    [Fact]
    public async Task GetDiskDrivesAsync_RespectsCancellationToken()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var service = new LocalSystemInfoService(Mock.Of<IWmiQueryExecutor>(), Mock.Of<IDriveInfoProvider>());
        var act = () => service.GetDiskDrivesAsync(DummyTarget, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    private sealed class SyncProgress<T>(Action<T> onReport) : IProgress<T>
    {
        public void Report(T value) => onReport(value);
    }
}
