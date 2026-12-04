using System.Net;
using FluentAssertions;
using Moq;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.Software;
using PCHealth.Infrastructure.Remote.Services;
using PCHealth.Infrastructure.Remote.Transport;
using Xunit;

namespace PCHealth.Tests.RemoteInfrastructure;

public sealed class RemoteSoftwareInventoryServiceTests
{
    private static readonly MachineTarget Target = new(Guid.NewGuid(), "PC-SW-01.corp", "Equipo SW 01");

    [Fact]
    public async Task GetInstalledSoftwareAsync_BuildsQueryStringAndReturnsItems()
    {
        var expected = new[]
        {
            new InstalledSoftwareItem("7-Zip", "24.08", "Igor Pavlov", "2026-10-01", 4096, null, SoftwareRegistrySource.LocalMachine64)
        };

        var httpMock = new Mock<IAgentHttpClient>();
        httpMock.Setup(c => c.GetJsonAsync<InstalledSoftwareItem[]>(
                Target,
                "api/v1/software?includeSystemComponents=true&search=7-Zip&source=LocalMachine64",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AgentHttpResult<InstalledSoftwareItem[]>(true, expected, HttpStatusCode.OK, 18));

        var service = new RemoteSoftwareInventoryService(httpMock.Object);
        var items = await service.GetInstalledSoftwareAsync(
            Target,
            new SoftwareQueryOptions(IncludeSystemComponents: true, SearchTerm: "7-Zip", SourceFilter: SoftwareRegistrySource.LocalMachine64));

        items.Should().ContainSingle(i => i.DisplayName == "7-Zip");
    }

    [Fact]
    public async Task GetInstalledSoftwareAsync_WhenError_ThrowsInvalidOperationException()
    {
        var httpMock = new Mock<IAgentHttpClient>();
        httpMock.Setup(c => c.GetJsonAsync<InstalledSoftwareItem[]>(Target, "api/v1/software", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AgentHttpResult<InstalledSoftwareItem[]>(false, null, HttpStatusCode.Forbidden, 12, IsUnauthorized: true, ErrorMessage: "Acceso denegado"));

        var service = new RemoteSoftwareInventoryService(httpMock.Object);
        var act = () => service.GetInstalledSoftwareAsync(Target);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Acceso denegado*");
    }
}
