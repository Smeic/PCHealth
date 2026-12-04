using FluentAssertions;
using Moq;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Audit;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.Updates;
using PCHealth.ViewModels;
using Xunit;

namespace PCHealth.Tests.ViewModels;

public sealed class WindowsUpdateViewModelTests
{
    private readonly MachineTarget _machine = new(Guid.NewGuid(), "PC-WU-01.corp", "Contabilidad 01");
    private readonly Mock<IWindowsUpdateService> _updateMock = new();
    private readonly Mock<IMaintenanceAuditLogger> _auditMock = new();
    private readonly Mock<IDialogService> _dialogMock = new();
    private readonly MainShellViewModel _shellVm;

    public WindowsUpdateViewModelTests()
    {
        _shellVm = new MainShellViewModel(Mock.Of<IMachineInventoryStore>(), Mock.Of<IAgentConnectionService>());
        _shellVm.SyncMachines([_machine]);
    }

    [Fact]
    public async Task CheckAndInstallSelected_WhenConfirmed_InstallsRemovesSucceededAndLogsAudit()
    {
        var u1 = new WindowsUpdateItem("u1", "KB5045001 Seguridad", ["KB5045001"], 200_000_000, UpdateSeverity.Critical, false, true, null);
        var u2 = new WindowsUpdateItem("u2", "KB5045002 .NET", ["KB5045002"], 50_000_000, UpdateSeverity.Important, true, false, null);

        _updateMock.Setup(s => s.CheckForUpdatesAsync(_machine, It.IsAny<IProgress<UpdateOperationProgress>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UpdateStatusSummary("PC-WU-01", DateTimeOffset.UtcNow, false, "Disponible", [u1, u2]));

        _dialogMock.Setup(d => d.ShowConfirmationAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(true);

        _updateMock.Setup(s => s.DownloadAndInstallAsync(
                _machine,
                It.Is<IReadOnlyCollection<string>>(ids => ids.Count == 2),
                It.IsAny<IProgress<UpdateOperationProgress>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UpdateExecutionResult(
                "PC-WU-01",
                Succeeded: false,
                RebootRequired: true,
                CompletedAtUtc: DateTimeOffset.UtcNow,
                ItemResults:
                [
                    new UpdateItemResult("u1", u1.Title, true, 0, true),
                    new UpdateItemResult("u2", u2.Title, false, unchecked((int)0x80240022), false, "Error parcial")
                ],
                ErrorMessage: "1 fallo parcial"));

        using var vm = new WindowsUpdateViewModel(_updateMock.Object, _auditMock.Object, _dialogMock.Object, _shellVm);

        await vm.CheckUpdatesAsync();

        vm.PendingUpdates.Should().HaveCount(2);
        vm.SelectedUpdatesCount.Should().Be(2);
        vm.CanInstallSelected.Should().BeTrue();

        await vm.InstallSelectedAsync();

        vm.IsRebootPending.Should().BeTrue();
        vm.PendingUpdates.Should().ContainSingle(u => u.UpdateId == "u2");
        vm.InfoBarSeverity.Should().Be(AuditSeverity.Error);
        vm.AssertiveAnnouncement.Should().Contain("Contabilidad 01");

        _auditMock.Verify(a => a.LogAsync(
            It.Is<MaintenanceAuditEntry>(e =>
                e.ActionType == MaintenanceActionType.WindowsUpdateInstall &&
                e.TargetHostname == "PC-WU-01.corp"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task InstallSelected_WhenUserCancelsDialog_DoesNotCallService()
    {
        var u1 = new WindowsUpdateItem("u1", "KB5045001", ["KB5045001"], 100_000, UpdateSeverity.Important, false, false, null);
        _updateMock.Setup(s => s.CheckForUpdatesAsync(_machine, It.IsAny<IProgress<UpdateOperationProgress>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UpdateStatusSummary("PC-WU-01", DateTimeOffset.UtcNow, false, "Disponible", [u1]));

        _dialogMock.Setup(d => d.ShowConfirmationAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(false);

        using var vm = new WindowsUpdateViewModel(_updateMock.Object, _auditMock.Object, _dialogMock.Object, _shellVm);
        await vm.CheckUpdatesAsync();
        await vm.InstallSelectedAsync();

        _updateMock.Verify(s => s.DownloadAndInstallAsync(
            It.IsAny<MachineTarget>(),
            It.IsAny<IReadOnlyCollection<string>>(),
            It.IsAny<IProgress<UpdateOperationProgress>?>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }
}
