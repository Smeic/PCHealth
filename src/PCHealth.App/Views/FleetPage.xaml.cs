using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PCHealth.ViewModels;

namespace PCHealth.App.Views;

public sealed partial class FleetPage : Page
{
    public FleetPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<FleetViewModel>();
        InitializeComponent();
    }

    public FleetViewModel ViewModel { get; }

    private void OnInspectMachineClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: MachineListItemViewModel item })
        {
            ViewModel.InspectMachineCommand.Execute(item);
        }
    }

    private async void OnPingMachineClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: MachineListItemViewModel item })
        {
            await ViewModel.CheckSingleHealthCommand.ExecuteAsync(item);
        }
    }

    private async void OnEditMachineClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: MachineListItemViewModel item })
        {
            await ViewModel.EditMachineCommand.ExecuteAsync(item);
        }
    }

    private async void OnRemoveMachineClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: MachineListItemViewModel item })
        {
            await ViewModel.RemoveMachineCommand.ExecuteAsync(item);
        }
    }
}
