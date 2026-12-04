using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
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
using PCHealth.Core.Models.Cleanup;
using PCHealth.Core.Models.Fleet;
using Xunit;

namespace PCHealth.Tests.AgentEndpoints;

public sealed class CleanupEndpointsTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task PostCleanupTemp_WithAuthorizedOperator_StreamsProgressAndReport()
    {
        var report = new TempCleanupReport(
            "AGENT-01", TempCleanupScope.All, true, 12, 12, 0, 2_048_000,
            [@"C:\Windows\Temp"], Array.Empty<TempCleanupSkippedItem>(), DateTimeOffset.UtcNow);

        var cleanupMock = new Mock<ICleanupService>();
        cleanupMock.Setup(s => s.CleanTemporaryFilesAsync(
                It.IsAny<MachineTarget>(),
                TempCleanupScope.All,
                true,
                It.IsAny<IProgress<CleanupProgress>?>(),
                It.IsAny<CancellationToken>()))
            .Callback<MachineTarget, TempCleanupScope, bool, IProgress<CleanupProgress>?, CancellationToken>((_, _, _, p, _) =>
            {
                p?.Report(new CleanupProgress("Simulación", 50, 6, 1_024_000, "Analizando..."));
            })
            .ReturnsAsync(report);

        using var factory = CreateFactory(authenticated: true, cleanupMock.Object);
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/cleanup/temp", new TempCleanupRequest(TempCleanupScope.All, DryRun: true));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var lines = (await response.Content.ReadAsStringAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var events = lines.Select(l => JsonSerializer.Deserialize<CleanupStreamEvent>(l, JsonOptions)!).ToArray();
        events.Should().Contain(e => e.EventType == "progress");
        events.Should().Contain(e => e.EventType == "tempReport" && e.TempReport!.DryRun && e.TempReport.FilesDeleted == 12);
    }

    [Fact]
    public async Task PostCleanupProfilesDelete_WithEmptySids_Returns400()
    {
        using var factory = CreateFactory(authenticated: true, Mock.Of<ICleanupService>());
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/cleanup/profiles/delete",
            new ProfileDeletionRequest(Array.Empty<string>(), 90, true));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GetInactiveProfiles_Unauthenticated_Returns401()
    {
        using var factory = CreateFactory(authenticated: false, Mock.Of<ICleanupService>());
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/cleanup/profiles?minInactiveDays=90");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private static WebApplicationFactory<Program> CreateFactory(bool authenticated, ICleanupService cleanupService)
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
                services.RemoveAll<ICleanupService>();
                services.AddSingleton(cleanupService);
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
