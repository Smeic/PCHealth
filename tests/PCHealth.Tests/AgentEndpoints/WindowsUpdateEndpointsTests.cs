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
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.Updates;
using Xunit;

namespace PCHealth.Tests.AgentEndpoints;

public sealed class WindowsUpdateEndpointsTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task PostUpdatesCheck_WithAuthorizedOperator_StreamsProgressAndSummaryNdjson()
    {
        var summary = new UpdateStatusSummary(
            "AGENT-WU",
            DateTimeOffset.UtcNow,
            false,
            "Disponible (WUA)",
            [new WindowsUpdateItem("u1", "Security Update", ["KB5001"], 1024, UpdateSeverity.Important, false, false, null)]);

        var updateMock = new Mock<IWindowsUpdateService>();
        updateMock.Setup(s => s.CheckForUpdatesAsync(
                It.IsAny<MachineTarget>(),
                It.IsAny<IProgress<UpdateOperationProgress>?>(),
                It.IsAny<CancellationToken>()))
            .Callback<MachineTarget, IProgress<UpdateOperationProgress>?, CancellationToken>((_, p, _) =>
            {
                p?.Report(new UpdateOperationProgress(UpdateOperationPhase.Searching, 50, 0, "Buscando..."));
            })
            .ReturnsAsync(summary);

        using var factory = CreateFactory(authenticated: true, updateMock.Object);
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/updates/check", new UpdateCheckRequest());

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadAsStringAsync();
        var lines = body.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        lines.Should().HaveCountGreaterThanOrEqualTo(2);

        var events = lines.Select(l => JsonSerializer.Deserialize<UpdateStreamEvent>(l, JsonOptions)!).ToArray();
        events.Should().Contain(e => e.EventType == "progress" && e.Progress!.Phase == UpdateOperationPhase.Searching);
        events.Should().Contain(e => e.EventType == "summary" && e.Summary!.PendingUpdates.Count == 1);
    }

    [Fact]
    public async Task PostUpdatesInstall_WithEmptyIds_Returns400()
    {
        using var factory = CreateFactory(authenticated: true, Mock.Of<IWindowsUpdateService>());
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/updates/install", new UpdateInstallRequest(Array.Empty<string>()));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task PostUpdatesCheck_Unauthenticated_Returns401()
    {
        using var factory = CreateFactory(authenticated: false, Mock.Of<IWindowsUpdateService>());
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/updates/check", new UpdateCheckRequest());

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private static WebApplicationFactory<Program> CreateFactory(bool authenticated, IWindowsUpdateService updateService)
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
                services.RemoveAll<IWindowsUpdateService>();
                services.AddSingleton(updateService);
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
