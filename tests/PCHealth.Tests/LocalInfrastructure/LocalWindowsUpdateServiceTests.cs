using FluentAssertions;
using Moq;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Audit;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.Updates;
using PCHealth.Infrastructure.Local.Adapters;
using PCHealth.Infrastructure.Local.Services;
using Xunit;

namespace PCHealth.Tests.LocalInfrastructure;

public sealed class LocalWindowsUpdateServiceTests
{
    private static readonly MachineTarget DummyTarget = new(Guid.NewGuid(), "PC-WU-01", "Equipo WU 01");

    [Fact]
    public async Task CheckForUpdatesAsync_ReturnsSummaryAndLogsAudit()
    {
        var summary = new UpdateStatusSummary(
            "PC-WU-01",
            DateTimeOffset.UtcNow,
            RebootPending: true,
            ServiceStatus: "Disponible (WUA)",
            PendingUpdates:
            [
                new WindowsUpdateItem("u1", "Actualización acumulativa KB5045001", ["KB5045001"], 450_000_000, UpdateSeverity.Critical, false, true, null)
            ]);

        var clientMock = new Mock<IWindowsUpdateClient>();
        clientMock.Setup(c => c.SearchPendingUpdatesAsync(It.IsAny<IProgress<UpdateOperationProgress>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(summary);

        var auditMock = new Mock<IMaintenanceAuditLogger>();
        var service = new LocalWindowsUpdateService(clientMock.Object, auditMock.Object);

        var result = await service.CheckForUpdatesAsync(DummyTarget);

        result.PendingUpdates.Should().ContainSingle();
        result.RebootPending.Should().BeTrue();

        auditMock.Verify(a => a.LogAsync(
            It.Is<MaintenanceAuditEntry>(e =>
                e.ActionType == MaintenanceActionType.WindowsUpdateCheck &&
                e.Succeeded &&
                e.Severity == AuditSeverity.Warning),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DownloadAndInstallAsync_DeduplicatesIdsAndLogsInstallResult()
    {
        IReadOnlyCollection<string>? passedIds = null;
        var execResult = new UpdateExecutionResult(
            "PC-WU-01",
            Succeeded: true,
            RebootRequired: true,
            CompletedAtUtc: DateTimeOffset.UtcNow,
            ItemResults:
            [
                new UpdateItemResult("u1", "KB5045001", true, 0, true)
            ]);

        var clientMock = new Mock<IWindowsUpdateClient>();
        clientMock.Setup(c => c.DownloadAndInstallUpdatesAsync(
                It.IsAny<IReadOnlyCollection<string>>(),
                It.IsAny<IProgress<UpdateOperationProgress>?>(),
                It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyCollection<string>, IProgress<UpdateOperationProgress>?, CancellationToken>((ids, _, _) => passedIds = ids)
            .ReturnsAsync(execResult);

        var auditMock = new Mock<IMaintenanceAuditLogger>();
        var service = new LocalWindowsUpdateService(clientMock.Object, auditMock.Object);

        var result = await service.DownloadAndInstallAsync(DummyTarget, ["u1", "U1", " "]);

        passedIds.Should().ContainSingle().Which.Should().Be("u1");
        result.Succeeded.Should().BeTrue();
        result.RebootRequired.Should().BeTrue();

        auditMock.Verify(a => a.LogAsync(
            It.Is<MaintenanceAuditEntry>(e =>
                e.ActionType == MaintenanceActionType.WindowsUpdateInstall &&
                e.Succeeded &&
                e.Severity == AuditSeverity.Warning &&
                e.Details!.Contains("KB5045001")),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DownloadAndInstallAsync_WithEmptyList_ThrowsArgumentException()
    {
        var service = new LocalWindowsUpdateService(Mock.Of<IWindowsUpdateClient>(), Mock.Of<IMaintenanceAuditLogger>());

        var act = () => service.DownloadAndInstallAsync(DummyTarget, Array.Empty<string>());

        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task DownloadAndInstallAsync_WhenCancelled_LogsWarningAndRethrows()
    {
        var clientMock = new Mock<IWindowsUpdateClient>();
        clientMock.Setup(c => c.DownloadAndInstallUpdatesAsync(
                It.IsAny<IReadOnlyCollection<string>>(),
                It.IsAny<IProgress<UpdateOperationProgress>?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException());

        var auditMock = new Mock<IMaintenanceAuditLogger>();
        var service = new LocalWindowsUpdateService(clientMock.Object, auditMock.Object);

        var act = () => service.DownloadAndInstallAsync(DummyTarget, ["u1"]);
        await act.Should().ThrowAsync<OperationCanceledException>();

        auditMock.Verify(a => a.LogAsync(
            It.Is<MaintenanceAuditEntry>(e =>
                e.ActionType == MaintenanceActionType.WindowsUpdateInstall &&
                !e.Succeeded &&
                e.Severity == AuditSeverity.Warning),
            It.IsAny<CancellationToken>()), Times.Once);
    }
}
