using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using PCHealth.Core.Models.Fleet;

namespace PCHealth.Infrastructure.Remote.Transport;

public sealed class NegotiateAgentHttpClient : IAgentHttpClient
{
    public const string HttpClientName = "PCHealthAgentClient";
    public const string StreamingHttpClientName = "PCHealthAgentStreamingClient";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly IHttpClientFactory _httpClientFactory;

    public NegotiateAgentHttpClient(IHttpClientFactory httpClientFactory)
    {
        _httpClientFactory = httpClientFactory ?? throw new ArgumentNullException(nameof(httpClientFactory));
    }

    public async Task<AgentHttpResult<T>> GetJsonAsync<T>(
        MachineTarget target,
        string relativePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        var sw = Stopwatch.StartNew();

        try
        {
            var client = _httpClientFactory.CreateClient(HttpClientName);
            var requestUri = new Uri(target.GetAgentBaseUri(), relativePath.TrimStart('/'));

            using var response = await client.GetAsync(requestUri, cancellationToken).ConfigureAwait(false);
            sw.Stop();

            return await ReadResultAsync<T>(response, sw.ElapsedMilliseconds, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            sw.Stop();
            return new AgentHttpResult<T>(
                false, default, null, sw.ElapsedMilliseconds,
                IsUnreachable: true,
                ErrorMessage: "Tiempo de espera agotado al conectar con el agente.");
        }
        catch (HttpRequestException ex)
        {
            sw.Stop();
            return new AgentHttpResult<T>(
                false, default, ex.StatusCode, sw.ElapsedMilliseconds,
                IsUnreachable: true,
                ErrorMessage: $"No se pudo conectar con {target.Hostname}:{target.AgentPort}: {ex.Message}");
        }
    }

    public async Task<AgentHttpResult<TResponse>> PostJsonAsync<TRequest, TResponse>(
        MachineTarget target,
        string relativePath,
        TRequest body,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        var sw = Stopwatch.StartNew();

        try
        {
            var client = _httpClientFactory.CreateClient(HttpClientName);
            var requestUri = new Uri(target.GetAgentBaseUri(), relativePath.TrimStart('/'));

            using var response = await client.PostAsJsonAsync(requestUri, body, SerializerOptions, cancellationToken)
                .ConfigureAwait(false);
            sw.Stop();

            return await ReadResultAsync<TResponse>(response, sw.ElapsedMilliseconds, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            sw.Stop();
            return new AgentHttpResult<TResponse>(
                false, default, null, sw.ElapsedMilliseconds,
                IsUnreachable: true,
                ErrorMessage: "Tiempo de espera agotado al conectar con el agente.");
        }
        catch (HttpRequestException ex)
        {
            sw.Stop();
            return new AgentHttpResult<TResponse>(
                false, default, ex.StatusCode, sw.ElapsedMilliseconds,
                IsUnreachable: true,
                ErrorMessage: $"No se pudo conectar con {target.Hostname}:{target.AgentPort}: {ex.Message}");
        }
    }

    public async IAsyncEnumerable<TEvent> PostStreamNdjsonAsync<TRequest, TEvent>(
        MachineTarget target,
        string relativePath,
        TRequest body,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        var client = _httpClientFactory.CreateClient(StreamingHttpClientName);
        var requestUri = new Uri(target.GetAgentBaseUri(), relativePath.TrimStart('/'));

        using var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
        {
            Content = JsonContent.Create(body, options: SerializerOptions)
        };
        request.Headers.Accept.ParseAdd("application/x-ndjson");

        using var response = await client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);

        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream);

        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var item = JsonSerializer.Deserialize<TEvent>(line, SerializerOptions);
            if (item is not null)
            {
                yield return item;
            }
        }
    }

    private static async Task<AgentHttpResult<T>> ReadResultAsync<T>(
        HttpResponseMessage response,
        long elapsedMs,
        CancellationToken cancellationToken)
    {
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return new AgentHttpResult<T>(
                false,
                default,
                response.StatusCode,
                elapsedMs,
                IsUnauthorized: true,
                ErrorMessage: "Acceso denegado por el agente. Verifica tus permisos de dominio.");
        }

        if (!response.IsSuccessStatusCode)
        {
            var bodyText = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return new AgentHttpResult<T>(
                false,
                default,
                response.StatusCode,
                elapsedMs,
                ErrorMessage: string.IsNullOrWhiteSpace(bodyText)
                    ? $"El agente respondió con HTTP {(int)response.StatusCode}."
                    : bodyText);
        }

        var value = await response.Content.ReadFromJsonAsync<T>(SerializerOptions, cancellationToken)
            .ConfigureAwait(false);

        return new AgentHttpResult<T>(true, value, response.StatusCode, elapsedMs);
    }
}
