using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.SystemInfo;
using PCHealth.Infrastructure.Remote.Transport;

namespace PCHealth.Infrastructure.Remote.Services;

public sealed class RemoteSystemInfoService : ISystemInfoService
{
    private readonly IAgentHttpClient _httpClient;

    public RemoteSystemInfoService(IAgentHttpClient httpClient)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    }

    public async Task<SystemSnapshot> GetSystemSnapshotAsync(
        MachineTarget target,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        progress?.Report($"Solicitando información del equipo {target.DisplayName} ({target.Hostname})...");

        var result = await _httpClient.GetJsonAsync<SystemSnapshot>(
            target,
            "api/v1/system/snapshot",
            cancellationToken).ConfigureAwait(false);

        if (!result.IsSuccess || result.Value is null)
        {
            throw new InvalidOperationException(
                result.ErrorMessage ?? $"No se pudo obtener la información del equipo {target.Hostname}.");
        }

        progress?.Report($"Información recibida de {target.DisplayName}.");
        return result.Value;
    }

    public async Task<IReadOnlyList<DiskDriveInfo>> GetDiskDrivesAsync(
        MachineTarget target,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        var result = await _httpClient.GetJsonAsync<DiskDriveInfo[]>(
            target,
            "api/v1/system/disks",
            cancellationToken).ConfigureAwait(false);

        if (!result.IsSuccess || result.Value is null)
        {
            throw new InvalidOperationException(
                result.ErrorMessage ?? $"No se pudieron consultar los discos de {target.Hostname}.");
        }

        return result.Value;
    }

    public async Task<HardwareSummary> GetHardwareSummaryAsync(
        MachineTarget target,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        progress?.Report($"Consultando hardware de {target.DisplayName}...");

        var result = await _httpClient.GetJsonAsync<HardwareSummary>(
            target,
            "api/v1/system/hardware",
            cancellationToken).ConfigureAwait(false);

        if (!result.IsSuccess || result.Value is null)
        {
            throw new InvalidOperationException(
                result.ErrorMessage ?? $"No se pudo consultar el hardware de {target.Hostname}.");
        }

        progress?.Report($"Hardware recibido de {target.DisplayName}.");
        return result.Value;
    }
}
