using System.Net;
using FluentAssertions;
using Moq;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.SystemInfo;
using PCHealth.Infrastructure.Remote.Services;
using PCHealth.Infrastructure.Remote.Transport;
using Xunit;

namespace PCHealth.Tests.RemoteInfrastructure;

public sealed class RemoteSystemInfoServiceTests
{
    private static readonly MachineTarget Target = new(Guid.NewGuid(), "PC-REM-01.corp", "Remoto 01");

    [Fact]
    public async Task GetSystemSnapshotAsync_ReturnsSnapshotAndReportsProgress()
    {
        var expected = CreateSampleSnapshot("PC-REM-01");
        var httpMock = new Mock<IAgentHttpClient>();
        httpMock.Setup(c => c.GetJsonAsync<SystemSnapshot>(Target, "api/v1/system/snapshot", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AgentHttpResult<SystemSnapshot>(true, expected, HttpStatusCode.OK, 25));

        var reported = new List<string>();
        var service = new RemoteSystemInfoService(httpMock.Object);

        var actual = await service.GetSystemSnapshotAsync(Target, new SyncProgress<string>(reported.Add));

        actual.Should().BeEquivalentTo(expected);
        reported.Should().HaveCountGreaterThanOrEqualTo(2);
    }

    [Fact]
    public async Task GetSystemSnapshotAsync_WhenAgentUnreachable_ThrowsDescriptiveException()
    {
        var httpMock = new Mock<IAgentHttpClient>();
        httpMock.Setup(c => c.GetJsonAsync<SystemSnapshot>(Target, "api/v1/system/snapshot", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AgentHttpResult<SystemSnapshot>(
                false, null, null, 3000, IsUnreachable: true, ErrorMessage: "No se pudo conectar con el agente."));

        var service = new RemoteSystemInfoService(httpMock.Object);
        var act = () => service.GetSystemSnapshotAsync(Target);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*No se pudo conectar*");
    }

    internal static SystemSnapshot CreateSampleSnapshot(string machineName, DiskAlertLevel alert = DiskAlertLevel.Normal)
    {
        var usedPct = alert switch
        {
            DiskAlertLevel.Critical => 96.5,
            DiskAlertLevel.Warning => 88.0,
            _ => 52.0
        };

        var disk = new DiskDriveInfo(
            "C:\\", "Windows", "NTFS", "Fixed",
            TotalBytes: 500_000_000_000,
            FreeBytes: (long)(500_000_000_000 * (100 - usedPct) / 100.0),
            UsedBytes: (long)(500_000_000_000 * usedPct / 100.0),
            UsedPercentage: usedPct,
            AlertLevel: alert);

        var hardware = new HardwareSummary(
            MachineName: machineName,
            OsCaption: "Windows 11 Pro",
            OsVersion: "10.0.26100",
            Uptime: TimeSpan.FromHours(14),
            Cpu: new CpuInfo("AMD Ryzen 7", "AuthenticAMD", 8, 16, 4500, "x64"),
            Memory: new MemoryInfo(16_000_000_000, 6_000_000_000, 10_000_000_000, 62.5,
                [new MemoryModuleInfo("DIMM A1", "Crucial", 16_000_000_000, 5600, "DDR5")]),
            Gpus: [new GpuInfo("AMD Radeon Graphics", "31.0.2", 2_000_000_000, "Radeon")],
            MotherboardBios: new MotherboardBiosInfo("Lenovo", "21AB", "SN1", "LENOVO", "N3AET", DateTimeOffset.UtcNow.AddMonths(-6)));

        return new SystemSnapshot(machineName, DateTimeOffset.UtcNow, hardware, [disk]);
    }

    private sealed class SyncProgress<T>(Action<T> onReport) : IProgress<T>
    {
        public void Report(T value) => onReport(value);
    }
}
