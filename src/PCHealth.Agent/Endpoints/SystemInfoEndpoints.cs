using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Fleet;

namespace PCHealth.Agent.Endpoints;

public static class SystemInfoEndpoints
{
    private static readonly MachineTarget LocalAgentTarget = new(
        Guid.Empty,
        Environment.MachineName,
        Environment.MachineName);

    public static IEndpointRouteBuilder MapSystemInfoEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/system")
            .RequireAuthorization(HealthEndpoints.OperatorPolicyName);

        group.MapGet("/snapshot", async (ISystemInfoService systemInfoService, CancellationToken ct) =>
            {
                var snapshot = await systemInfoService.GetSystemSnapshotAsync(LocalAgentTarget, cancellationToken: ct);
                return Results.Ok(snapshot);
            })
            .WithName("GetSystemSnapshot");

        group.MapGet("/disks", async (ISystemInfoService systemInfoService, CancellationToken ct) =>
            {
                var disks = await systemInfoService.GetDiskDrivesAsync(LocalAgentTarget, ct);
                return Results.Ok(disks);
            })
            .WithName("GetSystemDisks");

        group.MapGet("/hardware", async (ISystemInfoService systemInfoService, CancellationToken ct) =>
            {
                var hardware = await systemInfoService.GetHardwareSummaryAsync(LocalAgentTarget, cancellationToken: ct);
                return Results.Ok(hardware);
            })
            .WithName("GetSystemHardware");

        return app;
    }
}
