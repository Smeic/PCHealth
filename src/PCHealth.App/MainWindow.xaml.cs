using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using PCHealth.App.Views;
using PCHealth.ViewModels;
using Windows.System;

namespace PCHealth.App;

public sealed partial class MainWindow : Window
{
    private readonly FleetViewModel _fleetViewModel;
    private readonly DashboardViewModel _dashboardViewModel;
    private readonly HardwareViewModel _hardwareViewModel;
    private readonly SoftwareViewModel _softwareViewModel;
    private readonly WindowsUpdateViewModel _windowsUpdateViewModel;
    private readonly CleanupViewModel _cleanupViewModel;
    private readonly AuditLogViewModel _auditLogViewModel;
    private bool _isSyncingNavSelection;

    public MainWindow(
        MainShellViewModel viewModel,
        FleetViewModel fleetViewModel,
        DashboardViewModel dashboardViewModel,
        HardwareViewModel hardwareViewModel,
        SoftwareViewModel softwareViewModel,
        WindowsUpdateViewModel windowsUpdateViewModel,
        CleanupViewModel cleanupViewModel,
        AuditLogViewModel auditLogViewModel)
    {
        ViewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _fleetViewModel = fleetViewModel ?? throw new ArgumentNullException(nameof(fleetViewModel));
        _dashboardViewModel = dashboardViewModel ?? throw new ArgumentNullException(nameof(dashboardViewModel));
        _hardwareViewModel = hardwareViewModel ?? throw new ArgumentNullException(nameof(hardwareViewModel));
        _softwareViewModel = softwareViewModel ?? throw new ArgumentNullException(nameof(softwareViewModel));
        _windowsUpdateViewModel = windowsUpdateViewModel ?? throw new ArgumentNullException(nameof(windowsUpdateViewModel));
        _cleanupViewModel = cleanupViewModel ?? throw new ArgumentNullException(nameof(cleanupViewModel));
        _auditLogViewModel = auditLogViewModel ?? throw new ArgumentNullException(nameof(auditLogViewModel));

        InitializeComponent();

        ViewModel.NavigationRequested += OnViewModelNavigationRequested;

        Activated += OnWindowFirstActivated;
    }

    public MainShellViewModel ViewModel { get; }

    private async void OnWindowFirstActivated(object sender, WindowActivatedEventArgs args)
    {
        Activated -= OnWindowFirstActivated;
        SelectNavSection(NavigationSection.Fleet);
        await _fleetViewModel.LoadCommand.ExecuteAsync(null);
    }

    private void OnViewModelNavigationRequested(object? sender, NavigationSection section)
    {
        SelectNavSection(section);
    }

    private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_isSyncingNavSelection)
        {
            return;
        }

        if (args.SelectedItemContainer?.Tag is string tag &&
            Enum.TryParse<NavigationSection>(tag, out var section))
        {
            NavigateContent(section);
        }
    }

    private void SelectNavSection(NavigationSection section)
    {
        var item = section switch
        {
            NavigationSection.Fleet => NavFleet,
            NavigationSection.Dashboard => NavDashboard,
            NavigationSection.Hardware => NavHardware,
            NavigationSection.Software => NavSoftware,
            NavigationSection.WindowsUpdate => NavUpdates,
            NavigationSection.Cleanup => NavCleanup,
            NavigationSection.BatchOperations => NavBatch,
            NavigationSection.AuditLog => NavAudit,
            _ => NavFleet
        };

        _isSyncingNavSelection = true;
        try
        {
            RootNavView.SelectedItem = item;
        }
        finally
        {
            _isSyncingNavSelection = false;
        }

        NavigateContent(section);
    }

    private void NavigateContent(NavigationSection section)
    {
        ViewModel.SelectedSection = section;

        var pageType = section switch
        {
            NavigationSection.Fleet => typeof(FleetPage),
            NavigationSection.Dashboard => typeof(DashboardPage),
            NavigationSection.Hardware => typeof(HardwarePage),
            NavigationSection.Software => typeof(SoftwarePage),
            NavigationSection.WindowsUpdate => typeof(WindowsUpdatePage),
            NavigationSection.Cleanup => typeof(CleanupPage),
            NavigationSection.BatchOperations => typeof(BatchOperationsPage),
            NavigationSection.AuditLog => typeof(AuditLogPage),
            _ => typeof(FleetPage)
        };

        ContentFrame.Navigate(pageType);
    }

    private void OnShortcutInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        var section = sender.Key switch
        {
            VirtualKey.Number1 => NavigationSection.Fleet,
            VirtualKey.Number2 => NavigationSection.Dashboard,
            VirtualKey.Number3 => NavigationSection.Hardware,
            VirtualKey.Number4 => NavigationSection.Software,
            VirtualKey.Number5 => NavigationSection.WindowsUpdate,
            VirtualKey.Number6 => NavigationSection.Cleanup,
            VirtualKey.Number7 => NavigationSection.BatchOperations,
            VirtualKey.Number8 => NavigationSection.AuditLog,
            _ => (NavigationSection?)null
        };

        if (section.HasValue)
        {
            SelectNavSection(section.Value);
            args.Handled = true;
        }
    }

    private async void OnRefreshShortcutInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        switch (ViewModel.SelectedSection)
        {
            case NavigationSection.Fleet:
                await _fleetViewModel.CheckAllHealthCommand.ExecuteAsync(null);
                break;
            case NavigationSection.Dashboard:
                await _dashboardViewModel.RefreshCommand.ExecuteAsync(null);
                break;
            case NavigationSection.Hardware:
                await _hardwareViewModel.LoadCommand.ExecuteAsync(null);
                break;
            case NavigationSection.Software:
                await _softwareViewModel.LoadCommand.ExecuteAsync(null);
                break;
            case NavigationSection.WindowsUpdate:
                await _windowsUpdateViewModel.CheckUpdatesCommand.ExecuteAsync(null);
                break;
            case NavigationSection.Cleanup:
                await _cleanupViewModel.LoadInactiveProfilesCommand.ExecuteAsync(null);
                break;
            case NavigationSection.AuditLog:
                await _auditLogViewModel.LoadCommand.ExecuteAsync(null);
                break;
            default:
                if (ViewModel.HasActiveMachine)
                {
                    await ViewModel.CheckActiveMachineHealthCommand.ExecuteAsync(null);
                }
                break;
        }
    }
}
