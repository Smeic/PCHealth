using FluentAssertions;
using Moq;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Fleet;
using PCHealth.ViewModels;
using Xunit;

namespace PCHealth.Tests.ViewModels;

public sealed class MainShellViewModelTests
{
    [Fact]
    public async Task InitializeAndCheckHealth_UpdatesActiveMachineAndStatusAnnouncement()
    {
        var machine = new MachineTarget(Guid.NewGuid(), "PC-01.corp", "Equipo 01");
        var storeMock = new Mock<IMachineInventoryStore>();
        storeMock.Setup(s => s.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { machine });

        var connMock = new Mock<IAgentConnectionService>();
        connMock.Setup(c => c.CheckHealthAsync(machine, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MachineHealthStatus(
                machine.Id, machine.Hostname, AgentReachability.Online, "1.0.0", "Win11", DateTimeOffset.UtcNow, 18));

        var vm = new MainShellViewModel(storeMock.Object, connMock.Object);

        await vm.InitializeAsync();

        vm.Machines.Should().ContainSingle();
        vm.ActiveMachine.Should().Be(machine);
        vm.HasActiveMachine.Should().BeTrue();

        await vm.CheckActiveMachineHealthAsync();

        vm.ActiveMachineHealth.Should().NotBeNull();
        vm.ActiveHealthText.Should().Contain("en línea");
        vm.StatusAnnouncement.Should().Contain("Equipo 01");
    }

    [Fact]
    public void InspectMachine_SetsActiveMachineAndRaisesNavigationEvent()
    {
        var machine = new MachineTarget(Guid.NewGuid(), "PC-02.corp", "Equipo 02");
        var vm = new MainShellViewModel(Mock.Of<IMachineInventoryStore>(), Mock.Of<IAgentConnectionService>());
        vm.SyncMachines(new[] { machine });

        NavigationSection? navigatedTo = null;
        vm.NavigationRequested += (_, section) => navigatedTo = section;

        vm.InspectMachine(machine, NavigationSection.Hardware);

        vm.ActiveMachine.Should().Be(machine);
        vm.SelectedSection.Should().Be(NavigationSection.Hardware);
        navigatedTo.Should().Be(NavigationSection.Hardware);
    }
}
