using FluentAssertions;
using Moq;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Audit;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.SystemInfo;
using PCHealth.Tests.RemoteInfrastructure;
using PCHealth.ViewModels;
using Xunit;

namespace PCHealth.Tests.ViewModels;

public sealed class HardwareAndDashboardViewModelTests
{
    [Fact]
    public async Task HardwareViewModel_LoadAsync_PopulatesHardwareAndRaisesCriticalDiskAlert()
    {
        var machine = new MachineTarget(Guid.NewGuid(), "PC-01.corp", "Equipo 01");
        var shellVm = new MainShellViewModel(Mock.Of<IMachineInventoryStore>(), Mock.Of<IAgentConnectionService>());
        shellVm.SyncMachines([machine]);

        var sysInfoMock = new Mock<ISystemInfoService>();
        sysInfoMock.Setup(s => s.GetSystemSnapshotAsync(machine, It.IsAny<IProgress<string>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteSystemInfoServiceTests.CreateSampleSnapshot("PC-01", DiskAlertLevel.Critical));

        using var vm = new HardwareViewModel(sysInfoMock.Object, shellVm);

        await vm.LoadAsync();

        vm.HasData.Should().BeTrue();
        vm.Disks.Should().ContainSingle();
        vm.Disks[0].IsCritical.Should().BeTrue();
        vm.Disks[0].AutomationDescription.Should().Contain("Crítico");
        vm.MemoryModules.Should().ContainSingle();
        vm.Gpus.Should().ContainSingle();
        vm.CpuName.Should().Be("AMD Ryzen 7");
        vm.IsInfoBarOpen.Should().BeTrue();
        vm.InfoBarSeverity.Should().Be(AuditSeverity.Error);
    }

    [Fact]
    public async Task HardwareViewModel_WhenActiveMachineChanges_ClearsPreviousData()
    {
        var m1 = new MachineTarget(Guid.NewGuid(), "PC-01", "PC 01");
        var m2 = new MachineTarget(Guid.NewGuid(), "PC-02", "PC 02");
        var shellVm = new MainShellViewModel(Mock.Of<IMachineInventoryStore>(), Mock.Of<IAgentConnectionService>());
        shellVm.SyncMachines([m1, m2]);

        var sysInfoMock = new Mock<ISystemInfoService>();
        sysInfoMock.Setup(s => s.GetSystemSnapshotAsync(m1, It.IsAny<IProgress<string>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteSystemInfoServiceTests.CreateSampleSnapshot("PC-01"));

        using var vm = new HardwareViewModel(sysInfoMock.Object, shellVm);
        await vm.LoadAsync();
        vm.HasData.Should().BeTrue();

        shellVm.ActiveMachine = m2;

        vm.HasData.Should().BeFalse();
        vm.Disks.Should().BeEmpty();
        vm.MachineDisplayHeader.Should().Contain("PC 02");
    }

    [Fact]
    public async Task DashboardViewModel_RefreshAsync_PopulatesCardsAndHandlesErrors()
    {
        var machine = new MachineTarget(Guid.NewGuid(), "PC-01.corp", "Recepción 01", 5443, "Recepción");
        var shellVm = new MainShellViewModel(Mock.Of<IMachineInventoryStore>(), Mock.Of<IAgentConnectionService>());
        shellVm.SyncMachines([machine]);

        var sysInfoMock = new Mock<ISystemInfoService>();
        sysInfoMock.Setup(s => s.GetSystemSnapshotAsync(machine, It.IsAny<IProgress<string>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RemoteSystemInfoServiceTests.CreateSampleSnapshot("PC-01", DiskAlertLevel.Warning));

        using var vm = new DashboardViewModel(sysInfoMock.Object, shellVm);
        await vm.RefreshAsync();

        vm.HasSnapshot.Should().BeTrue();
        vm.StorageStatusText.Should().Contain("advertencia");
        vm.IsInfoBarOpen.Should().BeTrue();
        vm.InfoBarSeverity.Should().Be(AuditSeverity.Warning);
        vm.HardwareHeadline.Should().Be("AMD Ryzen 7");

        // Error case
        sysInfoMock.Setup(s => s.GetSystemSnapshotAsync(machine, It.IsAny<IProgress<string>?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Agente caído"));

        await vm.RefreshAsync();

        vm.HasSnapshot.Should().BeFalse();
        vm.InfoBarSeverity.Should().Be(AuditSeverity.Error);
        vm.InfoBarMessage.Should().Contain("Agente caído");
    }
}
