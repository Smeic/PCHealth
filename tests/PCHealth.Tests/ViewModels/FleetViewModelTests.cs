using System.Text;
using FluentAssertions;
using Moq;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Audit;
using PCHealth.Core.Models.Fleet;
using PCHealth.ViewModels;
using Xunit;

namespace PCHealth.Tests.ViewModels;

public sealed class FleetViewModelTests
{
    private readonly Mock<IMachineInventoryStore> _storeMock = new();
    private readonly Mock<IAgentConnectionService> _connMock = new();
    private readonly Mock<IMaintenanceAuditLogger> _auditMock = new();
    private readonly Mock<IDialogService> _dialogMock = new();
    private readonly MainShellViewModel _shellVm;
    private readonly FleetViewModel _sut;

    public FleetViewModelTests()
    {
        _shellVm = new MainShellViewModel(_storeMock.Object, _connMock.Object);
        _sut = new FleetViewModel(
            _storeMock.Object,
            _connMock.Object,
            _auditMock.Object,
            _dialogMock.Object,
            _shellVm);
    }

    [Fact]
    public async Task LoadAndFilter_FiltersByGroupAndSearchText()
    {
        var machines = new[]
        {
            new MachineTarget(Guid.NewGuid(), "PC-FIN-01", "Finanzas 01", 5443, "Finanzas"),
            new MachineTarget(Guid.NewGuid(), "PC-IT-01", "Sistemas 01", 5443, "Sistemas")
        };
        _storeMock.Setup(s => s.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(machines);

        await _sut.LoadAsync();

        _sut.VisibleMachines.Should().HaveCount(2);
        _sut.TotalMachinesCount.Should().Be(2);
        _sut.Groups.Should().Contain(new[] { FleetViewModel.AllGroupsOption, "Finanzas", "Sistemas" });

        _sut.SelectedGroup = "Finanzas";
        _sut.VisibleMachines.Should().ContainSingle(m => m.Hostname == "PC-FIN-01");

        _sut.SelectedGroup = FleetViewModel.AllGroupsOption;
        _sut.SearchText = "Sistemas";
        _sut.VisibleMachines.Should().ContainSingle(m => m.Hostname == "PC-IT-01");
    }

    [Fact]
    public async Task CheckAllHealthAsync_UpdatesStatusesAndWritesAuditEntry()
    {
        var m1 = new MachineTarget(Guid.NewGuid(), "PC-01", "PC 01");
        var m2 = new MachineTarget(Guid.NewGuid(), "PC-02", "PC 02");
        _storeMock.Setup(s => s.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { m1, m2 });

        _connMock.Setup(c => c.CheckFleetHealthAsync(
                It.IsAny<IReadOnlyCollection<MachineTarget>>(),
                It.IsAny<int>(),
                It.IsAny<IProgress<MachineHealthStatus>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new MachineHealthStatus(m1.Id, m1.Hostname, AgentReachability.Online, "1.0.0", "Win11", DateTimeOffset.UtcNow, 10),
                new MachineHealthStatus(m2.Id, m2.Hostname, AgentReachability.Offline, null, null, DateTimeOffset.UtcNow, 1500, "Timeout")
            });

        await _sut.LoadAsync();
        await _sut.CheckAllHealthAsync();

        _sut.OnlineMachinesCount.Should().Be(1);
        _sut.IsInfoBarOpen.Should().BeTrue();
        _sut.InfoBarSeverity.Should().Be(AuditSeverity.Warning);

        _auditMock.Verify(a => a.LogAsync(
            It.Is<MaintenanceAuditEntry>(e => e.ActionType == MaintenanceActionType.HealthCheck && e.TargetHostname == "FLEET"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ImportCsvFromStreamAsync_ReloadsInventoryAndLogsAudit()
    {
        _storeMock.Setup(s => s.ImportFromCsvAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CsvImportResult(2, 1, 0, Array.Empty<CsvImportError>()));
        _storeMock.Setup(s => s.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<MachineTarget>());

        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes("Hostname\nPC-01\nPC-02"));
        var result = await _sut.ImportCsvFromStreamAsync(stream, "equipos.csv");

        result.Should().NotBeNull();
        result!.AddedCount.Should().Be(2);
        _auditMock.Verify(a => a.LogAsync(
            It.Is<MaintenanceAuditEntry>(e => e.ActionType == MaintenanceActionType.CsvImport && e.Succeeded),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SelectAllVisibleAndClearSelection_UpdatesBatchSelectionCount()
    {
        var machines = new[]
        {
            new MachineTarget(Guid.NewGuid(), "PC-01", "PC 01"),
            new MachineTarget(Guid.NewGuid(), "PC-02", "PC 02")
        };
        _storeMock.Setup(s => s.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(machines);

        await _sut.LoadAsync();

        _sut.SelectAllVisible();
        _sut.SelectedForBatchCount.Should().Be(2);
        _sut.HasBatchSelection.Should().BeTrue();
        _sut.GetSelectedBatchTargets().Should().HaveCount(2);

        _sut.ClearSelection();
        _sut.SelectedForBatchCount.Should().Be(0);
        _sut.HasBatchSelection.Should().BeFalse();
    }
}
