using Microsoft.Extensions.DependencyInjection;
using PCHealth.Core.Interfaces;
using PCHealth.Infrastructure.Remote.Services;
using PCHealth.Infrastructure.Remote.Transport;

namespace PCHealth.Infrastructure.Remote;

public static class DependencyInjection
{
    public static IServiceCollection AddPCHealthRemoteServices(
        this IServiceCollection services,
        string? inventoryFilePath = null)
    {
        services.AddHttpClient(NegotiateAgentHttpClient.HttpClientName, client =>
            {
                client.Timeout = TimeSpan.FromSeconds(15);
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                UseDefaultCredentials = true,
                PreAuthenticate = true
            });

        services.AddHttpClient(NegotiateAgentHttpClient.StreamingHttpClientName, client =>
            {
                client.Timeout = Timeout.InfiniteTimeSpan;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                UseDefaultCredentials = true,
                PreAuthenticate = true
            });

        services.AddSingleton<IAgentHttpClient, NegotiateAgentHttpClient>();
        services.AddSingleton<IMachineInventoryStore>(_ => new JsonMachineInventoryStore(inventoryFilePath));
        services.AddSingleton<IAgentConnectionService, AgentConnectionService>();
        services.AddSingleton<ISystemInfoService, RemoteSystemInfoService>();
        services.AddSingleton<ISoftwareInventoryService, RemoteSoftwareInventoryService>();
        services.AddSingleton<IWindowsUpdateService, RemoteWindowsUpdateService>();
        services.AddSingleton<ICleanupService, RemoteCleanupService>();
        services.AddSingleton<IBatchMaintenanceCoordinator, BatchMaintenanceCoordinator>();

        return services;
    }
}
