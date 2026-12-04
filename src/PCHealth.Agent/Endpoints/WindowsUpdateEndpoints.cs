using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.Updates;

namespace PCHealth.Agent.Endpoints;

public static class WindowsUpdateEndpoints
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

    public static IEndpointRouteBuilder MapWindowsUpdateEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/updates")
            .RequireAuthorization(HealthEndpoints.OperatorPolicyName);

        group.MapPost("/check", async (HttpContext httpContext, IWindowsUpdateService updateService, CancellationToken ct) =>
            {
                await StreamOperationAsync(
                    httpContext,
                    async (progress, token) =>
                    {
                        var summary = await updateService.CheckForUpdatesAsync(LocalAgentTarget, progress, token);
                        return new UpdateStreamEvent("summary", Summary: summary);
                    },
                    ct);
            })
            .WithName("CheckWindowsUpdates");

        group.MapPost("/install", async (
                HttpContext httpContext,
                UpdateInstallRequest request,
                IWindowsUpdateService updateService,
                CancellationToken ct) =>
            {
                if (request?.UpdateIds is null || request.UpdateIds.Count == 0)
                {
                    httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
                    await httpContext.Response.WriteAsync("Debe proporcionar al menos un UpdateId.", ct);
                    return;
                }

                await StreamOperationAsync(
                    httpContext,
                    async (progress, token) =>
                    {
                        var result = await updateService.DownloadAndInstallAsync(
                            LocalAgentTarget,
                            request.UpdateIds,
                            progress,
                            token);
                        return new UpdateStreamEvent("result", Result: result);
                    },
                    ct);
            })
            .WithName("InstallWindowsUpdates");

        return app;
    }

    private static async Task StreamOperationAsync(
        HttpContext httpContext,
        Func<IProgress<UpdateOperationProgress>, CancellationToken, Task<UpdateStreamEvent>> operation,
        CancellationToken cancellationToken)
    {
        httpContext.Response.StatusCode = StatusCodes.Status200OK;
        httpContext.Response.ContentType = "application/x-ndjson; charset=utf-8";

        var channel = Channel.CreateUnbounded<UpdateStreamEvent>(new UnboundedChannelOptions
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
                channel.Writer.TryWrite(new UpdateStreamEvent(
                    "progress",
                    Progress: new UpdateOperationProgress(UpdateOperationPhase.Cancelled, 0, 0, "Operación cancelada.")));
            }
            catch (Exception ex)
            {
                channel.Writer.TryWrite(new UpdateStreamEvent("error", ErrorMessage: ex.Message));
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

    private sealed class ChannelProgress(ChannelWriter<UpdateStreamEvent> writer) : IProgress<UpdateOperationProgress>
    {
        public void Report(UpdateOperationProgress value)
        {
            writer.TryWrite(new UpdateStreamEvent("progress", Progress: value));
        }
    }
}
