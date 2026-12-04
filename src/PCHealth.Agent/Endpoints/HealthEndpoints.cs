using System.Reflection;
using System.Security.Claims;
using PCHealth.Core.Models.Fleet;

namespace PCHealth.Agent.Endpoints;

public static class HealthEndpoints
{
    public const string OperatorPolicyName = "PCHealthOperator";

    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

        app.MapGet("/api/v1/health", (ClaimsPrincipal user) =>
            {
                var payload = new AgentHealthResponse(
                    MachineName: Environment.MachineName,
                    AgentVersion: version,
                    OsVersion: Environment.OSVersion.VersionString,
                    ServerTimeUtc: DateTimeOffset.UtcNow,
                    AuthenticatedUser: user.Identity?.Name);

                return Results.Ok(payload);
            })
            .RequireAuthorization(OperatorPolicyName)
            .WithName("GetAgentHealth");

        return app;
    }
}
