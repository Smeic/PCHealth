using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Cleanup;
using PCHealth.Core.Models.Fleet;
using PCHealth.Infrastructure.Remote.Transport;

namespace PCHealth.Infrastructure.Remote.Services;

public sealed class RemoteCleanupService : ICleanupService
{
    private readonly IAgentHttpClient _httpClient;

    public RemoteCleanupService(IAgentHttpClient httpClient)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    }

    public async Task<TempCleanupReport> CleanTemporaryFilesAsync(
        MachineTarget target,
        TempCleanupScope scope,
        bool dryRun = true,
        IProgress<CleanupProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (scope == TempCleanupScope.None)
        {
            throw new ArgumentException("Selecciona al menos una ubicación temporal.", nameof(scope));
        }

        progress?.Report(new CleanupProgress(
            dryRun ? "Simulación" : "Limpieza",
            0,
            0,
            0,
            $"Conectando con {target.DisplayName}..."));

        TempCleanupReport? report = null;

        await foreach (var evt in _httpClient.PostStreamNdjsonAsync<TempCleanupRequest, CleanupStreamEvent>(
                           target,
                           "api/v1/cleanup/temp",
                           new TempCleanupRequest(scope, dryRun),
                           cancellationToken).ConfigureAwait(false))
        {
            if (string.Equals(evt.EventType, "progress", StringComparison.OrdinalIgnoreCase) && evt.Progress is not null)
            {
                progress?.Report(evt.Progress);
            }
            else if (string.Equals(evt.EventType, "tempReport", StringComparison.OrdinalIgnoreCase) && evt.TempReport is not null)
            {
                report = evt.TempReport;
            }
            else if (string.Equals(evt.EventType, "error", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    evt.ErrorMessage ?? $"Error remoto durante la limpieza temporal en {target.Hostname}.");
            }
        }

        return report ?? throw new InvalidOperationException(
            $"El agente en {target.Hostname} cerró la conexión antes de devolver el informe de limpieza.");
    }

    public async Task<IReadOnlyList<InactiveProfileInfo>> GetInactiveUserProfilesAsync(
        MachineTarget target,
        int minInactiveDays,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        var result = await _httpClient.GetJsonAsync<InactiveProfileInfo[]>(
            target,
            $"api/v1/cleanup/profiles?minInactiveDays={minInactiveDays}",
            cancellationToken).ConfigureAwait(false);

        if (!result.IsSuccess || result.Value is null)
        {
            throw new InvalidOperationException(
                result.ErrorMessage ?? $"No se pudieron consultar los perfiles inactivos de {target.Hostname}.");
        }

        return result.Value;
    }

    public async Task<ProfileCleanupReport> DeleteInactiveProfilesAsync(
        MachineTarget target,
        IReadOnlyCollection<string> profileSids,
        int minInactiveDays,
        bool dryRun = true,
        IProgress<CleanupProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(profileSids);

        if (profileSids.Count == 0)
        {
            throw new ArgumentException("Selecciona al menos un perfil inactivo.", nameof(profileSids));
        }

        progress?.Report(new CleanupProgress(
            dryRun ? "Simulación de perfiles" : "Eliminación de perfiles",
            0,
            0,
            0,
            $"Conectando con {target.DisplayName}..."));

        ProfileCleanupReport? report = null;

        await foreach (var evt in _httpClient.PostStreamNdjsonAsync<ProfileDeletionRequest, CleanupStreamEvent>(
                           target,
                           "api/v1/cleanup/profiles/delete",
                           new ProfileDeletionRequest(profileSids, minInactiveDays, dryRun),
                           cancellationToken).ConfigureAwait(false))
        {
            if (string.Equals(evt.EventType, "progress", StringComparison.OrdinalIgnoreCase) && evt.Progress is not null)
            {
                progress?.Report(evt.Progress);
            }
            else if (string.Equals(evt.EventType, "profileReport", StringComparison.OrdinalIgnoreCase) && evt.ProfileReport is not null)
            {
                report = evt.ProfileReport;
            }
            else if (string.Equals(evt.EventType, "error", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    evt.ErrorMessage ?? $"Error remoto al procesar perfiles en {target.Hostname}.");
            }
        }

        return report ?? throw new InvalidOperationException(
            $"El agente en {target.Hostname} cerró la conexión antes de devolver el informe de perfiles.");
    }
}
