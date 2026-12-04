using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using PCHealth.App.Services;
using PCHealth.Core.Interfaces;
using PCHealth.Infrastructure.Local;
using PCHealth.Infrastructure.Remote;
using PCHealth.ViewModels;

namespace PCHealth.App;

public partial class App : Application
{
    private Window? _mainWindow;

    public App()
    {
        InitializeComponent();
        Services = ConfigureServices();
    }

    public static new App Current => (App)Application.Current;

    public IServiceProvider Services { get; }

    public Window? MainWindow => _mainWindow;

    private static ServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();

        services.AddPCHealthAuditLogger();
        services.AddPCHealthRemoteServices();

        services.AddSingleton<WinUiDispatcherService>();
        services.AddSingleton<IDispatcherService>(sp => sp.GetRequiredService<WinUiDispatcherService>());
        services.AddSingleton<WinUiDialogService>();
        services.AddSingleton<IDialogService>(sp => sp.GetRequiredService<WinUiDialogService>());

        services.AddSingleton<MainShellViewModel>();
        services.AddSingleton<FleetViewModel>();
        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<HardwareViewModel>();
        services.AddSingleton<SoftwareViewModel>();
        services.AddSingleton<WindowsUpdateViewModel>();
        services.AddSingleton<CleanupViewModel>();
        services.AddSingleton<BatchOperationsViewModel>();
        services.AddSingleton<AuditLogViewModel>();

        return services.BuildServiceProvider();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var window = new MainWindow(
            Services.GetRequiredService<MainShellViewModel>(),
            Services.GetRequiredService<FleetViewModel>(),
            Services.GetRequiredService<DashboardViewModel>(),
            Services.GetRequiredService<HardwareViewModel>(),
            Services.GetRequiredService<SoftwareViewModel>(),
            Services.GetRequiredService<WindowsUpdateViewModel>(),
            Services.GetRequiredService<CleanupViewModel>(),
            Services.GetRequiredService<AuditLogViewModel>());

        _mainWindow = window;

        Services.GetRequiredService<WinUiDispatcherService>().Attach(window.DispatcherQueue);
        Services.GetRequiredService<WinUiDialogService>().Attach(window);

        window.Activate();
    }
}
