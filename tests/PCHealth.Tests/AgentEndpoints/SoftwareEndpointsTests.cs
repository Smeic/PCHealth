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
using PCHealth.Core.Models.Software;
using Xunit;

namespace PCHealth.Tests.AgentEndpoints;

public sealed class SoftwareEndpointsTests
{
    [Fact]
    public async Task GetSoftware_WithAuthorizedOperator_PassesQueryOptionsAndReturnsItems()
    {
        SoftwareQueryOptions? capturedOptions = null;
        var swMock = new Mock<ISoftwareInventoryService>();
        swMock.Setup(s => s.GetInstalledSoftwareAsync(
                It.IsAny<MachineTarget>(),
                It.IsAny<SoftwareQueryOptions?>(),
                It.IsAny<IProgress<int>?>(),
                It.IsAny<CancellationToken>()))
            .Callback<MachineTarget, SoftwareQueryOptions?, IProgress<int>?, CancellationToken>((_, opt, _, _) => capturedOptions = opt)
            .ReturnsAsync(new[]
            {
                new InstalledSoftwareItem("Git", "2.47", "Git Community", "2026-11-01", 310000, null, SoftwareRegistrySource.LocalMachine64)
            });

        using var factory = CreateFactory(authenticated: true, swMock.Object);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/software?includeSystemComponents=true&search=Git");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var items = await response.Content.ReadFromJsonAsync<InstalledSoftwareItem[]>();
        items.Should().ContainSingle(i => i.DisplayName == "Git");
        capturedOptions.Should().NotBeNull();
        capturedOptions!.IncludeSystemComponents.Should().BeTrue();
        capturedOptions.SearchTerm.Should().Be("Git");
    }

    [Fact]
    public async Task GetSoftware_Unauthenticated_Returns401()
    {
        using var factory = CreateFactory(authenticated: false, Mock.Of<ISoftwareInventoryService>());
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/software");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private static WebApplicationFactory<Program> CreateFactory(bool authenticated, ISoftwareInventoryService softwareService)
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
                services.RemoveAll<ISoftwareInventoryService>();
                services.AddSingleton(softwareService);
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
