using FluentAssertions;
using Moq;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Audit;
using PCHealth.Core.Models.Cleanup;
using PCHealth.Core.Models.Fleet;
using PCHealth.Infrastructure.Remote.Services;
using Xunit;

namespace PCHealth.Tests.RemoteInfrastructure;

public sealed class BatchMaintenanceCoordinatorTests
{
    [Fact]
    public async Task ExecuteBatchAsync_RespectsMaxConcurrencyIsolatesFailuresAndWritesAudit()
    {
        var targets = Enumerable.Range(1, 5)
            .Select(i => new MachineTarget(Guid.NewGuid(), $"PC-0{i}", $"Equipo 0{i}"))
            .ToArray();

        var activeNow = 0;
        var peakActive = 0;

        var cleanupMock = new Mock<ICleanupService>();
        cleanupMock.Setup(c => c.CleanTemporaryFilesAsync(
                It.IsAny<MachineTarget>(),
                It.IsAny<TempCleanupScope>(),
                true,
                It.IsAny<IProgress<CleanupProgress>?>(),
                It.IsAny<CancellationToken>()))
            .Returns<MachineTarget, TempCleanupScope, bool, IProgress<CleanupProgress>?, CancellationToken>(
                async (target, scope, dryRun, _, ct) =>
                {
                    var current = Interlocked.Increment(ref activeNow);
                    int observedPeak;
                    do
                    {
                        observedPeak = peakActive;
                        if (current <= observedPeak) break;
                    } while (Interlocked.CompareExchange(ref peakActive, current, observedPeak) != observedPeak);

                    try
                    {
                        await Task.Delay(35, ct);
                        if (target.Hostname == "PC-03")
                        {
                            throw new InvalidOperationException("Agente sin conexión");
                        }

                        return new TempCleanupReport(
                            target.Hostname, scope, dryRun, 10, 10, 0, 10_485_760, [@"C:\Windows\Temp"],
                            Array.Empty<TempCleanupSkippedItem>(), DateTimeOffset.UtcNow);
                    }
                    finally
                    {
                        Interlocked.Decrement(ref activeNow);
                    }
                });

        var auditMock = new Mock<IMaintenanceAuditLogger>();
        var coordinator = new BatchMaintenanceCoordinator(
            Mock.Of<IWindowsUpdateService>(),
            cleanupMock.Object,
            auditMock.Object);

        var request = new BatchActionRequest(BatchActionType.CleanTemporaryFiles, DryRun: true);
        var report = await coordinator.ExecuteBatchAsync(targets, request, maxConcurrency: 2);

        peakActive.Should().BeLessThanOrEqualTo(2);
        report.Results.Should().HaveCount(5);
        report.Results.Count(r => r.State == BatchTargetState.Succeeded).Should().Be(4);
        report.Results.Should().ContainSingle(r => r.Hostname == "PC-03" && r.State == BatchTargetState.Failed);

        auditMock.Verify(a => a.LogAsync(
            It.Is<MaintenanceAuditEntry>(e =>
                e.ActionType == MaintenanceActionType.BatchOperation &&
                e.DryRun &&
                e.Severity == AuditSeverity.Error),
            It.IsAny<CancellationToken>()), Times.Once);
    }
}
