using FluentAssertions;
using Moq;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.Updates;
using PCHealth.Infrastructure.Remote.Services;
using PCHealth.Infrastructure.Remote.Transport;
using Xunit;

namespace PCHealth.Tests.RemoteInfrastructure;

public sealed class RemoteWindowsUpdateServiceTests
{
    private static readonly MachineTarget Target = new(Guid.NewGuid(), "PC-WU-REM.corp", "Remoto WU");

    [Fact]
    public async Task DownloadAndInstallAsync_ForwardsAllStreamedProgressEventsAndReturnsResult()
    {
        var expectedResult = new UpdateExecutionResult(
            "PC-WU-REM",
            Succeeded: true,
            RebootRequired: true,
            CompletedAtUtc: DateTimeOffset.UtcNow,
            ItemResults: [new UpdateItemResult("u1", "KB5045001", true, 0, true)]);

        var events = new[]
        {
            new UpdateStreamEvent("progress", Progress: new UpdateOperationProgress(UpdateOperationPhase.Downloading, 30, 50, "Descargando...")),
            new UpdateStreamEvent("progress", Progress: new UpdateOperationProgress(UpdateOperationPhase.Installing, 75, 50, "Instalando...")),
            new UpdateStreamEvent("result", Result: expectedResult)
        };

        var httpMock = new Mock<IAgentHttpClient>();
        httpMock.Setup(c => c.PostStreamNdjsonAsync<UpdateInstallRequest, UpdateStreamEvent>(
                Target, "api/v1/updates/install", It.IsAny<UpdateInstallRequest>(), It.IsAny<CancellationToken>()))
            .Returns(ToAsyncEnumerable(events));

        var reported = new List<UpdateOperationProgress>();
        var service = new RemoteWindowsUpdateService(httpMock.Object);

        var actual = await service.DownloadAndInstallAsync(Target, ["u1"], new SyncProgress<UpdateOperationProgress>(reported.Add));

        actual.Should().BeEquivalentTo(expectedResult);
        reported.Select(p => p.Phase).Should().ContainInOrder(
            UpdateOperationPhase.Initializing,
            UpdateOperationPhase.Downloading,
            UpdateOperationPhase.Installing);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_WhenStreamEmitsError_ThrowsInvalidOperationException()
    {
        var events = new[]
        {
            new UpdateStreamEvent("error", ErrorMessage: "Servicio wuauserv deshabilitado")
        };

        var httpMock = new Mock<IAgentHttpClient>();
        httpMock.Setup(c => c.PostStreamNdjsonAsync<UpdateCheckRequest, UpdateStreamEvent>(
                Target, "api/v1/updates/check", It.IsAny<UpdateCheckRequest>(), It.IsAny<CancellationToken>()))
            .Returns(ToAsyncEnumerable(events));

        var service = new RemoteWindowsUpdateService(httpMock.Object);
        var act = () => service.CheckForUpdatesAsync(Target);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*wuauserv deshabilitado*");
    }

    private static async IAsyncEnumerable<T> ToAsyncEnumerable<T>(IEnumerable<T> items)
    {
        foreach (var item in items)
        {
            await Task.Yield();
            yield return item;
        }
    }

    private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
