using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.Software;
using PCHealth.Infrastructure.Remote.Transport;

namespace PCHealth.Infrastructure.Remote.Services;

public sealed class RemoteSoftwareInventoryService : ISoftwareInventoryService
{
    private readonly IAgentHttpClient _httpClient;

    public RemoteSoftwareInventoryService(IAgentHttpClient httpClient)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    }

    public async Task<IReadOnlyList<InstalledSoftwareItem>> GetInstalledSoftwareAsync(
        MachineTarget target,
        SoftwareQueryOptions? options = null,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        var queryParts = new List<string>();
        if (options is not null)
        {
            if (options.IncludeSystemComponents)
            {
                queryParts.Add("includeSystemComponents=true");
            }

            if (!string.IsNullOrWhiteSpace(options.SearchTerm))
            {
                queryParts.Add($"search={Uri.EscapeDataString(options.SearchTerm.Trim())}");
            }

            if (options.SourceFilter.HasValue)
            {
                queryParts.Add($"source={options.SourceFilter.Value}");
            }
        }

        var path = queryParts.Count == 0
            ? "api/v1/software"
            : "api/v1/software?" + string.Join('&', queryParts);

        var result = await _httpClient.GetJsonAsync<InstalledSoftwareItem[]>(
            target,
            path,
            cancellationToken).ConfigureAwait(false);

        if (!result.IsSuccess || result.Value is null)
        {
            throw new InvalidOperationException(
                result.ErrorMessage ?? $"No se pudo leer el inventario de software de {target.Hostname}.");
        }

        progress?.Report(result.Value.Length);
        return result.Value;
    }
}
