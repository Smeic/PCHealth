using FluentAssertions;
using Moq;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Audit;
using PCHealth.Core.Models.Cleanup;
using PCHealth.Core.Models.Fleet;
using PCHealth.ViewModels;
using Xunit;

namespace PCHealth.Tests.ViewModels;

public sealed class CleanupBatchAndAuditViewModelTests
{
    [Fact]
    public async Task CleanupViewModel_DefaultsToDryRunAndRequiresConfirmationForRealMode()
    {
        var machine = new MachineTarget(Guid.NewGuid(), "PC-01", "Equipo 01");
        var shellVm = new MainShellViewModel(Mock.Of<IMachineInventoryStore>(), Mock.Of<IAgentConnectionService>());
        shellVm.SyncMachines([machine]);

        var cleanupMock = new Mock<ICleanupService>();
        cleanupMock.Setup(c => c.CleanTemporaryFilesAsync(machine, TempCleanupScope.All, true, It.IsAny<IProgress<CleanupProgress>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TempCleanupReport("PC-01", TempCleanupScope.All, true, 5, 5, 0, 5000, [@"C:\Windows\Temp"], [], DateTimeOffset.UtcNow));

        var dialogMock = new Mock<IDialogService>();
        dialogMock.Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(false);

        var auditMock = new Mock<IMaintenanceAuditLogger>();
        using var vm = new CleanupViewModel(cleanupMock.Object, auditMock.Object, dialogMock.Object, shellVm);

        vm.IsDryRunMode.Should().BeTrue("DryRun debe estar activado por defecto por seguridad.");

        // En simulación no pide diálogo destructivo
        await vm.RunTempCleanupAsync();
        dialogMock.Verify(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        cleanupMock.Verify(c => c.CleanTemporaryFilesAsync(machine, TempCleanupScope.All, true, It.IsAny<IProgress<CleanupProgress>?>(), It.IsAny<CancellationToken>()), Times.Once);

        // En modo real pide confirmación; si se cancela, no ejecuta borrado real
        vm.IsDryRunMode = false;
        await vm.RunTempCleanupAsync();
        dialogMock.Verify(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Once);
        cleanupMock.Verify(c => c.CleanTemporaryFilesAsync(machine, TempCleanupScope.All, false, It.IsAny<IProgress<CleanupProgress>?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task BatchOperationsViewModel_ExecutesDryRunAndUpdatesTargetStates()
    {
        var m1 = new MachineTarget(Guid.NewGuid(), "PC-01", "Equipo 01");
        var m2 = new MachineTarget(Guid.NewGuid(), "PC-02", "Equipo 02");
        var shellVm = new MainShellViewModel(Mock.Of<IMachineInventoryStore>(), Mock.Of<IAgentConnectionService>());
        shellVm.SyncMachines([m1, m2]);

        var fleetVm = new FleetViewModel(
            Mock.Of<IMachineInventoryStore>(),
            Mock.Of<IAgentConnectionService>(),
            Mock.Of<IMaintenanceAuditLogger>(),
            Mock.Of<IDialogService>(),
            shellVm);

        var coordMock = new Mock<IBatchMaintenanceCoordinator>();
        coordMock.Setup(c => c.ExecuteBatchAsync(
                It.IsAny<IReadOnlyCollection<MachineTarget>>(),
                It.Is<BatchActionRequest>(r => r.ActionType == BatchActionType.CleanTemporaryFiles && r.DryRun),
                It.IsAny<int>(),
                It.IsAny<IProgress<BatchTargetProgress>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BatchExecutionReport(
                BatchActionType.CleanTemporaryFiles,
                DryRun: true,
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow,
                [
                    new BatchTargetProgress(m1.Id, m1.Hostname, BatchTargetState.Succeeded, 100, "[Simulación] 12 MB"),
                    new BatchTargetProgress(m2.Id, m2.Hostname, BatchTargetState.Failed, 100, "Error", "Offline")
                ]));

        using var vm = new BatchOperationsViewModel(coordMock.Object, Mock.Of<IDialogService>(), fleetVm, shellVm);
        vm.LoadTargets([m1, m2]);
        vm.SelectedAction = BatchOperationsViewModel.ActionCleanTemp;

        await vm.ExecuteBatchAsync();

        vm.OverallPercent.Should().Be(100);
        vm.TargetItems[0].State.Should().Be(BatchTargetState.Succeeded);
        vm.TargetItems[1].State.Should().Be(BatchTargetState.Failed);
        vm.InfoBarSeverity.Should().Be(AuditSeverity.Error);
    }

    [Fact]
    public async Task AuditLogViewModel_LoadsAndFiltersBySeverityAndText()
    {
        var entries = new[]
        {
            new MaintenanceAuditEntry(Guid.NewGuid(), DateTimeOffset.UtcNow, "DOM\\admin", "PC-01", MaintenanceActionType.TempCleanup, true, true, AuditSeverity.Information, "Simulación ok"),
            new MaintenanceAuditEntry(Guid.NewGuid(), DateTimeOffset.UtcNow, "DOM\\admin", "PC-02", MaintenanceActionType.WindowsUpdateInstall, false, false, AuditSeverity.Error, "Error WUA")
        };

        var auditMock = new Mock<IMaintenanceAuditLogger>();
        auditMock.Setup(a => a.GetRecentEntriesAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(entries);

        var vm = new AuditLogViewModel(auditMock.Object);
        await vm.LoadAsync();

        vm.VisibleEntries.Should().HaveCount(2);

        vm.SelectedSeverityFilter = AuditLogViewModel.SeverityError;
        vm.VisibleEntries.Should().ContainSingle(e => e.TargetHostname == "PC-02");

        vm.SelectedSeverityFilter = AuditLogViewModel.SeverityAll;
        vm.SearchText = "PC-01";
        vm.VisibleEntries.Should().ContainSingle(e => e.TargetHostname == "PC-01");
    }
}
