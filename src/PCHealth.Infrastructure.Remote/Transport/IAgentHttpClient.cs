using System.Net;
using PCHealth.Core.Models.Fleet;

namespace PCHealth.Infrastructure.Remote.Transport;

public sealed record AgentHttpResult<T>(
    bool IsSuccess,
    T? Value,
    HttpStatusCode? StatusCode,
    long ElapsedMs,
    bool IsUnauthorized = false,
    bool IsUnreachable = false,
    string? ErrorMessage = null);

public interface IAgentHttpClient
{
    Task<AgentHttpResult<T>> GetJsonAsync<T>(
        MachineTarget target,
        string relativePath,
        CancellationToken cancellationToken = default);

    Task<AgentHttpResult<TResponse>> PostJsonAsync<TRequest, TResponse>(
        MachineTarget target,
        string relativePath,
        TRequest body,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<TEvent> PostStreamNdjsonAsync<TRequest, TEvent>(
        MachineTarget target,
        string relativePath,
        TRequest body,
        CancellationToken cancellationToken = default);
}
