using Microsoft.Extensions.DependencyInjection;
using PCHealth.Core.Interfaces;
using PCHealth.Infrastructure.Local.Adapters;
using PCHealth.Infrastructure.Local.Services;

namespace PCHealth.Infrastructure.Local;

public static class DependencyInjection
{
    public static IServiceCollection AddPCHealthAuditLogger(
        this IServiceCollection services,
        string? auditLogDirectory = null)
    {
        services.AddSingleton<IMaintenanceAuditLogger>(_ => new JsonMaintenanceAuditLogger(auditLogDirectory));
        return services;
    }

    public static IServiceCollection AddPCHealthLocalServices(
        this IServiceCollection services,
        string? auditLogDirectory = null)
    {
        services.AddPCHealthAuditLogger(auditLogDirectory);
        services.AddSingleton<IWmiQueryExecutor, SystemManagementWmiQueryExecutor>();
        services.AddSingleton<IDriveInfoProvider, SystemDriveInfoProvider>();
        services.AddSingleton<IRegistryReader, WindowsRegistryReader>();
        services.AddSingleton<IWindowsUpdateClient, ComWindowsUpdateClient>();
        services.AddSingleton<IFileSystemAdapter, SafeFileSystemAdapter>();
        services.AddSingleton<IUserProfileDeleter, WmiUserProfileDeleter>();
        services.AddSingleton<ISystemInfoService, LocalSystemInfoService>();
        services.AddSingleton<ISoftwareInventoryService, LocalSoftwareInventoryService>();
        services.AddSingleton<IWindowsUpdateService, LocalWindowsUpdateService>();
        services.AddSingleton<ICleanupService>(sp => new LocalCleanupService(
            sp.GetRequiredService<IFileSystemAdapter>(),
            sp.GetRequiredService<IWmiQueryExecutor>(),
            sp.GetRequiredService<IUserProfileDeleter>(),
            sp.GetRequiredService<IMaintenanceAuditLogger>()));
        return services;
    }
}
