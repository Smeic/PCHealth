using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Cleanup;
using PCHealth.Core.Models.Fleet;

namespace PCHealth.Agent.Endpoints;

public static class CleanupEndpoints
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private static readonly MachineTarget LocalAgentTarget = new(
        Guid.Empty,
        Environment.MachineName,
        Environment.MachineName);

    public static IEndpointRouteBuilder MapCleanupEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/cleanup")
            .RequireAuthorization(HealthEndpoints.OperatorPolicyName);

        group.MapPost("/temp", async (
                HttpContext httpContext,
                TempCleanupRequest request,
                ICleanupService cleanupService,
                CancellationToken ct) =>
            {
                if (request is null || request.Scope == TempCleanupScope.None)
                {
                    httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
                    await httpContext.Response.WriteAsync("Debe seleccionar al menos una ubicación temporal.", ct);
                    return;
                }

                await StreamCleanupAsync(
                    httpContext,
                    async (progress, token) =>
                    {
                        var report = await cleanupService.CleanTemporaryFilesAsync(
                            LocalAgentTarget,
                            request.Scope,
                            request.DryRun,
                            progress,
                            token);
                        return new CleanupStreamEvent("tempReport", TempReport: report);
                    },
                    ct);
            })
            .WithName("CleanTemporaryFiles");

        group.MapGet("/profiles", async (
                ICleanupService cleanupService,
                int minInactiveDays = 90,
                CancellationToken ct = default) =>
            {
                if (minInactiveDays < 0)
                {
                    return Results.BadRequest("minInactiveDays no puede ser negativo.");
                }

                var profiles = await cleanupService.GetInactiveUserProfilesAsync(LocalAgentTarget, minInactiveDays, ct);
                return Results.Ok(profiles);
            })
            .WithName("GetInactiveProfiles");

        group.MapPost("/profiles/delete", async (
                HttpContext httpContext,
                ProfileDeletionRequest request,
                ICleanupService cleanupService,
                CancellationToken ct) =>
            {
                if (request?.ProfileSids is null || request.ProfileSids.Count == 0)
                {
                    httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
                    await httpContext.Response.WriteAsync("Debe proporcionar al menos un SID de perfil.", ct);
                    return;
                }

                await StreamCleanupAsync(
                    httpContext,
                    async (progress, token) =>
                    {
                        var report = await cleanupService.DeleteInactiveProfilesAsync(
                            LocalAgentTarget,
                            request.ProfileSids,
                            request.MinInactiveDays,
                            request.DryRun,
                            progress,
                            token);
                        return new CleanupStreamEvent("profileReport", ProfileReport: report);
                    },
                    ct);
            })
            .WithName("DeleteInactiveProfiles");

        return app;
    }

    private static async Task StreamCleanupAsync(
        HttpContext httpContext,
        Func<IProgress<CleanupProgress>, CancellationToken, Task<CleanupStreamEvent>> operation,
        CancellationToken cancellationToken)
    {
        httpContext.Response.StatusCode = StatusCodes.Status200OK;
        httpContext.Response.ContentType = "application/x-ndjson; charset=utf-8";

        var channel = Channel.CreateUnbounded<CleanupStreamEvent>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });

        var progress = new ChannelProgress(channel.Writer);

        var producer = Task.Run(async () =>
        {
            try
            {
                var finalEvent = await operation(progress, cancellationToken).ConfigureAwait(false);
                await channel.Writer.WriteAsync(finalEvent, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                channel.Writer.TryWrite(new CleanupStreamEvent("error", ErrorMessage: "Operación cancelada."));
            }
            catch (Exception ex)
            {
                channel.Writer.TryWrite(new CleanupStreamEvent("error", ErrorMessage: ex.Message));
            }
            finally
            {
                channel.Writer.TryComplete();
            }
        }, CancellationToken.None);

        await foreach (var evt in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            var line = JsonSerializer.Serialize(evt, JsonOptions) + "\n";
            var bytes = Encoding.UTF8.GetBytes(line);
            await httpContext.Response.Body.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            await httpContext.Response.Body.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        await producer.ConfigureAwait(false);
    }

    private sealed class ChannelProgress(ChannelWriter<CleanupStreamEvent> writer) : IProgress<CleanupProgress>
    {
        public void Report(CleanupProgress value)
        {
            writer.TryWrite(new CleanupStreamEvent("progress", Progress: value));
        }
    }
}
