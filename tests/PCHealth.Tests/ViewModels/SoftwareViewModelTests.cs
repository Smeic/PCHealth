using FluentAssertions;
using Moq;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Audit;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.Software;
using PCHealth.ViewModels;
using Xunit;

namespace PCHealth.Tests.ViewModels;

public sealed class SoftwareViewModelTests
{
    [Fact]
    public async Task LoadFilterAndSort_UpdatesVisibleItemsAndLiveAnnouncement()
    {
        var machine = new MachineTarget(Guid.NewGuid(), "PC-01", "Equipo 01");
        var shellVm = new MainShellViewModel(Mock.Of<IMachineInventoryStore>(), Mock.Of<IAgentConnectionService>());
        shellVm.SyncMachines([machine]);

        var swMock = new Mock<ISoftwareInventoryService>();
        swMock.Setup(s => s.GetInstalledSoftwareAsync(machine, It.IsAny<SoftwareQueryOptions?>(), It.IsAny<IProgress<int>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new InstalledSoftwareItem("Adobe Reader", "24.1", "Adobe", "2026-09-01", 400000, null, SoftwareRegistrySource.LocalMachine32),
                new InstalledSoftwareItem("VS Code", "1.95", "Microsoft", "2026-12-01", 500000, null, SoftwareRegistrySource.LoadedUserHive, "S-1-5-21-1001"),
                new InstalledSoftwareItem("7-Zip", "24.08", "Igor Pavlov", "2026-01-10", 5000, null, SoftwareRegistrySource.LocalMachine64)
            });

        using var vm = new SoftwareViewModel(swMock.Object, shellVm);
        await vm.LoadAsync();

        vm.TotalCount.Should().Be(3);
        vm.VisibleItems.Select(i => i.DisplayName).Should().ContainInOrder("7-Zip", "Adobe Reader", "VS Code");
        vm.LiveStatusAnnouncement.Should().Contain("3 aplicaciones");

        vm.SelectedSort = SoftwareViewModel.SortSizeDesc;
        vm.VisibleItems.Select(i => i.DisplayName).Should().ContainInOrder("VS Code", "Adobe Reader", "7-Zip");

        vm.SelectedSourceFilter = SoftwareViewModel.SourceUser;
        vm.VisibleItems.Should().ContainSingle(i => i.DisplayName == "VS Code");
        vm.ResultsCountSummary.Should().Contain("Mostrando 1 de 3");

        vm.SelectedSourceFilter = SoftwareViewModel.SourceAll;
        vm.SearchText = "Adobe";
        vm.VisibleItems.Should().ContainSingle(i => i.DisplayName == "Adobe Reader");
    }

    [Fact]
    public async Task LoadAsync_WhenServiceFails_OpensErrorInfoBar()
    {
        var machine = new MachineTarget(Guid.NewGuid(), "PC-01", "Equipo 01");
        var shellVm = new MainShellViewModel(Mock.Of<IMachineInventoryStore>(), Mock.Of<IAgentConnectionService>());
        shellVm.SyncMachines([machine]);

        var swMock = new Mock<ISoftwareInventoryService>();
        swMock.Setup(s => s.GetInstalledSoftwareAsync(machine, It.IsAny<SoftwareQueryOptions?>(), It.IsAny<IProgress<int>?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Timeout del agente"));

        using var vm = new SoftwareViewModel(swMock.Object, shellVm);
        await vm.LoadAsync();

        vm.HasLoaded.Should().BeFalse();
        vm.IsInfoBarOpen.Should().BeTrue();
        vm.InfoBarSeverity.Should().Be(AuditSeverity.Error);
        vm.InfoBarMessage.Should().Contain("Timeout del agente");
    }
}
