using System.Net;
using FluentAssertions;
using Moq;
using PCHealth.Core.Models.Fleet;
using PCHealth.Infrastructure.Remote.Services;
using PCHealth.Infrastructure.Remote.Transport;
using Xunit;

namespace PCHealth.Tests.RemoteInfrastructure;

public sealed class AgentConnectionServiceTests
{
    [Fact]
    public async Task CheckFleetHealthAsync_MapsOnlineOfflineUnauthorizedAndPreservesOrder()
    {
        var pcOnline = new MachineTarget(Guid.NewGuid(), "PC-ONLINE", "PC Online");
        var pcOffline = new MachineTarget(Guid.NewGuid(), "PC-OFFLINE", "PC Offline");
        var pcUnauth = new MachineTarget(Guid.NewGuid(), "PC-UNAUTH", "PC Unauth");

        var httpMock = new Mock<IAgentHttpClient>();
        httpMock.Setup(c => c.GetJsonAsync<AgentHealthResponse>(pcOnline, "api/v1/health", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AgentHttpResult<AgentHealthResponse>(
                true,
                new AgentHealthResponse("PC-ONLINE", "1.0.0", "Windows 11", DateTimeOffset.UtcNow, "DOM\\admin"),
                HttpStatusCode.OK,
                12));

        httpMock.Setup(c => c.GetJsonAsync<AgentHealthResponse>(pcOffline, "api/v1/health", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AgentHttpResult<AgentHealthResponse>(
                false, null, null, 2000, IsUnreachable: true, ErrorMessage: "Sin conexión"));

        httpMock.Setup(c => c.GetJsonAsync<AgentHealthResponse>(pcUnauth, "api/v1/health", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AgentHttpResult<AgentHealthResponse>(
                false, null, HttpStatusCode.Forbidden, 15, IsUnauthorized: true, ErrorMessage: "Acceso denegado"));

        var service = new AgentConnectionService(httpMock.Object);
        var reported = new List<MachineHealthStatus>();
        var syncProgress = new SynchronousProgress<MachineHealthStatus>(s => reported.Add(s));

        var results = await service.CheckFleetHealthAsync(
            new[] { pcOnline, pcOffline, pcUnauth },
            maxConcurrency: 2,
            progress: syncProgress);

        results.Should().HaveCount(3);
        results[0].Hostname.Should().Be("PC-ONLINE");
        results[0].Reachability.Should().Be(AgentReachability.Online);
        results[0].AgentVersion.Should().Be("1.0.0");

        results[1].Hostname.Should().Be("PC-OFFLINE");
        results[1].Reachability.Should().Be(AgentReachability.Offline);

        results[2].Hostname.Should().Be("PC-UNAUTH");
        results[2].Reachability.Should().Be(AgentReachability.Unauthorized);

        reported.Should().HaveCount(3);
    }

    private sealed class SynchronousProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
