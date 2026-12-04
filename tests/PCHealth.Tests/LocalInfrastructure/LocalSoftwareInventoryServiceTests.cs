using FluentAssertions;
using Moq;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.Software;
using PCHealth.Infrastructure.Local.Adapters;
using PCHealth.Infrastructure.Local.Services;
using Xunit;

namespace PCHealth.Tests.LocalInfrastructure;

public sealed class LocalSoftwareInventoryServiceTests
{
    private static readonly MachineTarget DummyTarget = new(Guid.NewGuid(), "PC-01", "PC 01");

    [Fact]
    public async Task GetInstalledSoftwareAsync_CombinesHivesDeduplicatesFormatsAndFiltersSystemComponents()
    {
        var registryMock = new Mock<IRegistryReader>();
        registryMock.Setup(r => r.ReadUninstallEntries(It.IsAny<CancellationToken>()))
            .Returns(new[]
            {
                new RawUninstallEntry("k1", SoftwareRegistrySource.LocalMachine64, null, "  Google Chrome ", "131.0", "Google LLC", "20261115", 250000, @"C:\Program Files\Google", 0),
                new RawUninstallEntry("k2", SoftwareRegistrySource.LocalMachine32, null, "Google Chrome", "131.0", "Google LLC", "20261115", 250000, null, 0), // duplicado con menor prioridad
                new RawUninstallEntry("k3", SoftwareRegistrySource.LocalMachine32, null, "7-Zip 24.08", "24.08", "Igor Pavlov", "invalid-date", "not-a-number", null, null),
                new RawUninstallEntry("k4", SoftwareRegistrySource.LoadedUserHive, "S-1-5-21-1001", "Visual Studio Code", "1.95", "Microsoft", "20261201", 400000L, null, 0),
                new RawUninstallEntry("k5", SoftwareRegistrySource.LocalMachine64, null, "Hidden System Component", "1.0", "Microsoft", null, null, null, 1),
                new RawUninstallEntry("k6", SoftwareRegistrySource.CurrentUser, null, "   ", "1.0", "Unknown", null, null, null, 0) // sin DisplayName
            });

        var service = new LocalSoftwareInventoryService(registryMock.Object);
        var reportedCounts = new List<int>();

        var result = await service.GetInstalledSoftwareAsync(
            DummyTarget,
            new SoftwareQueryOptions(IncludeSystemComponents: false),
            new SyncProgress<int>(reportedCounts.Add));

        result.Should().HaveCount(3);
        result[0].DisplayName.Should().Be("7-Zip 24.08");
        result[0].InstallDate.Should().Be("invalid-date");
        result[0].EstimatedSizeKb.Should().BeNull();

        result[1].DisplayName.Should().Be("Google Chrome");
        result[1].Source.Should().Be(SoftwareRegistrySource.LocalMachine64);
        result[1].InstallDate.Should().Be("2026-11-15");
        result[1].EstimatedSizeKb.Should().Be(250000);

        result[2].DisplayName.Should().Be("Visual Studio Code");
        result[2].Source.Should().Be(SoftwareRegistrySource.LoadedUserHive);
        result[2].UserSid.Should().Be("S-1-5-21-1001");

        reportedCounts.Should().Contain(6);

        var withSystem = await service.GetInstalledSoftwareAsync(
            DummyTarget,
            new SoftwareQueryOptions(IncludeSystemComponents: true));
        withSystem.Should().HaveCount(4);
        withSystem.Should().Contain(i => i.DisplayName == "Hidden System Component");
    }

    [Fact]
    public async Task GetInstalledSoftwareAsync_RespectsCancellationToken()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var service = new LocalSoftwareInventoryService(Mock.Of<IRegistryReader>());
        var act = () => service.GetInstalledSoftwareAsync(DummyTarget, cancellationToken: cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public void SourceCode_MustNeverReferenceWmiWin32Product()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PCHealth.sln")))
        {
            dir = dir.Parent;
        }

        dir.Should().NotBeNull();
        var srcDir = Path.Combine(dir!.FullName, "src");

        var offendingFiles = Directory
            .EnumerateFiles(srcDir, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                     && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .Where(file => File.ReadAllText(file).Contains("Win32_Product", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        offendingFiles.Should().BeEmpty("Está estrictamente prohibido usar WMI Win32_Product; debe leerse el Registro Uninstall.");
    }

    private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
