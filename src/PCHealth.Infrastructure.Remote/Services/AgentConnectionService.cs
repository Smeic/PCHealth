using System.Collections.Concurrent;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Fleet;
using PCHealth.Infrastructure.Remote.Transport;

namespace PCHealth.Infrastructure.Remote.Services;

public sealed class AgentConnectionService : IAgentConnectionService
{
    private readonly IAgentHttpClient _httpClient;

    public AgentConnectionService(IAgentHttpClient httpClient)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    }

    public async Task<MachineHealthStatus> CheckHealthAsync(
        MachineTarget target,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        var result = await _httpClient.GetJsonAsync<AgentHealthResponse>(
            target,
            "api/v1/health",
            cancellationToken).ConfigureAwait(false);

        if (result.IsSuccess && result.Value is not null)
        {
            return new MachineHealthStatus(
                MachineId: target.Id,
                Hostname: target.Hostname,
                Reachability: AgentReachability.Online,
                AgentVersion: result.Value.AgentVersion,
                OsVersion: result.Value.OsVersion,
                CheckedAtUtc: DateTimeOffset.UtcNow,
                LatencyMs: result.ElapsedMs);
        }

        var reachability = result.IsUnauthorized
            ? AgentReachability.Unauthorized
            : result.IsUnreachable
                ? AgentReachability.Offline
                : AgentReachability.Error;

        return new MachineHealthStatus(
            MachineId: target.Id,
            Hostname: target.Hostname,
            Reachability: reachability,
            AgentVersion: null,
            OsVersion: null,
            CheckedAtUtc: DateTimeOffset.UtcNow,
            LatencyMs: result.ElapsedMs,
            ErrorMessage: result.ErrorMessage ?? "No se obtuvo respuesta válida del agente.");
    }

    public async Task<IReadOnlyList<MachineHealthStatus>> CheckFleetHealthAsync(
        IReadOnlyCollection<MachineTarget> targets,
        int maxConcurrency = 8,
        IProgress<MachineHealthStatus>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(targets);

        if (targets.Count == 0)
        {
            return Array.Empty<MachineHealthStatus>();
        }

        var effectiveConcurrency = Math.Clamp(maxConcurrency, 1, 32);
        using var semaphore = new SemaphoreSlim(effectiveConcurrency, effectiveConcurrency);
        var results = new ConcurrentBag<MachineHealthStatus>();

        var tasks = targets.Select(async target =>
        {
            await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var status = await CheckHealthAsync(target, cancellationToken).ConfigureAwait(false);
                results.Add(status);
                progress?.Report(status);
            }
            finally
            {
                semaphore.Release();
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);

        var orderLookup = targets
            .Select((target, index) => (target.Id, index))
            .ToDictionary(x => x.Id, x => x.index);

        return results
            .OrderBy(r => orderLookup.GetValueOrDefault(r.MachineId, int.MaxValue))
            .ToArray();
    }
}
