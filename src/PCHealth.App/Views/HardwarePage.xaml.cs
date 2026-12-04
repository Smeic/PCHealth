using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PCHealth.ViewModels;

namespace PCHealth.App.Views;

public sealed partial class HardwarePage : Page
{
    public HardwarePage()
    {
        ViewModel = App.Current.Services.GetRequiredService<HardwareViewModel>();
        InitializeComponent();
    }

    public HardwareViewModel ViewModel { get; }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (ViewModel.HasActiveMachine && !ViewModel.HasData && !ViewModel.IsBusy)
        {
            await ViewModel.LoadCommand.ExecuteAsync(null);
        }
    }
}
