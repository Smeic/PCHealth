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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PCHealth.Core.Models.Fleet;
using Xunit;

namespace PCHealth.Tests.AgentEndpoints;

public sealed class HealthEndpointsTests
{
    [Fact]
    public async Task GetHealth_WithoutAuthentication_Returns401()
    {
        using var factory = CreateFactory(authenticatedUser: null, role: null);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/health");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GetHealth_WithoutRequiredRole_Returns403()
    {
        using var factory = CreateFactory(authenticatedUser: "DOM\\standarduser", role: "DOM\\StandardUsers");
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/health");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task GetHealth_WithAuthorizedOperatorRole_Returns200AndPayload()
    {
        using var factory = CreateFactory(authenticatedUser: "DOM\\techadmin", role: "DOM\\PCHealth-Admins");
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/health");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var payload = await response.Content.ReadFromJsonAsync<AgentHealthResponse>();
        payload.Should().NotBeNull();
        payload!.MachineName.Should().Be(Environment.MachineName);
        payload.AuthenticatedUser.Should().Be("DOM\\techadmin");
    }

    private static WebApplicationFactory<Program> CreateFactory(string? authenticatedUser, string? role)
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
                services.AddSingleton(new TestAuthContext(authenticatedUser, role));
                services.AddAuthentication(options =>
                    {
                        options.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
                        options.DefaultChallengeScheme = TestAuthHandler.SchemeName;
                    })
                    .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            });
        });
    }

    private sealed record TestAuthContext(string? UserName, string? Role);

    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        TestAuthContext authContext)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "TestScheme";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (string.IsNullOrWhiteSpace(authContext.UserName))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var claims = new List<Claim> { new(ClaimTypes.Name, authContext.UserName) };
            if (!string.IsNullOrWhiteSpace(authContext.Role))
            {
                claims.Add(new Claim(ClaimTypes.Role, authContext.Role));
            }

            var identity = new ClaimsIdentity(claims, SchemeName);
            var principal = new ClaimsPrincipal(identity);
            var ticket = new AuthenticationTicket(principal, SchemeName);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }
}
