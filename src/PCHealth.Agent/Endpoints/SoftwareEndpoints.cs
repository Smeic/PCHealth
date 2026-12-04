using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.Software;

namespace PCHealth.Agent.Endpoints;

public static class SoftwareEndpoints
{
    private static readonly MachineTarget LocalAgentTarget = new(
        Guid.Empty,
        Environment.MachineName,
        Environment.MachineName);

    public static IEndpointRouteBuilder MapSoftwareEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/software", async (
                ISoftwareInventoryService softwareService,
                bool includeSystemComponents = false,
                string? search = null,
                SoftwareRegistrySource? source = null,
                CancellationToken ct = default) =>
            {
                var options = new SoftwareQueryOptions(
                    IncludeSystemComponents: includeSystemComponents,
                    SearchTerm: search,
                    SourceFilter: source);

                var items = await softwareService.GetInstalledSoftwareAsync(LocalAgentTarget, options, cancellationToken: ct);
                return Results.Ok(items);
            })
            .RequireAuthorization(HealthEndpoints.OperatorPolicyName)
            .WithName("GetInstalledSoftware");

        return app;
    }
}
