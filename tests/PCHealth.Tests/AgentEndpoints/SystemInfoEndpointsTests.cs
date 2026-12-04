using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.SystemInfo;
using PCHealth.Tests.RemoteInfrastructure;
using Xunit;

namespace PCHealth.Tests.AgentEndpoints;

public sealed class SystemInfoEndpointsTests
{
    [Fact]
    public async Task GetSystemSnapshot_WithAuthorizedRole_ReturnsSnapshotFromService()
    {
        var expected = RemoteSystemInfoServiceTests.CreateSampleSnapshot("AGENT-PC-01");
        var sysInfoMock = new Mock<ISystemInfoService>();
        sysInfoMock.Setup(s => s.GetSystemSnapshotAsync(It.IsAny<MachineTarget>(), It.IsAny<IProgress<string>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        using var factory = CreateFactory(authenticated: true, sysInfoMock.Object);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/system/snapshot");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var actual = await response.Content.ReadFromJsonAsync<SystemSnapshot>();
        actual.Should().NotBeNull();
        actual!.MachineName.Should().Be("AGENT-PC-01");
        actual.Disks.Should().ContainSingle();
    }

    [Fact]
    public async Task GetSystemSnapshot_Unauthenticated_Returns401()
    {
        using var factory = CreateFactory(authenticated: false, Mock.Of<ISystemInfoService>());
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/system/snapshot");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private static WebApplicationFactory<Program> CreateFactory(bool authenticated, ISystemInfoService systemInfoService)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Agent:AuthorizedRole"] = "DOM\\PCHealth-Admins",
                    ["Agent:AuditLogDirectory"] = Path.Combine(Path.GetTempPath(), "PCHealthAgentTests")
                });
            });

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<ISystemInfoService>();
                services.AddSingleton(systemInfoService);
                services.AddSingleton(new AuthState(authenticated));
                services.AddAuthentication(options =>
                    {
                        options.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
                        options.DefaultChallengeScheme = TestAuthHandler.SchemeName;
                    })
                    .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            });
        });
    }

    private sealed record AuthState(bool Authenticated);

    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        AuthState state)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "TestScheme";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!state.Authenticated)
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var claims = new[]
            {
                new Claim(ClaimTypes.Name, "DOM\\techadmin"),
                new Claim(ClaimTypes.Role, "DOM\\PCHealth-Admins")
            };
            var identity = new ClaimsIdentity(claims, SchemeName);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
        }
    }
}
