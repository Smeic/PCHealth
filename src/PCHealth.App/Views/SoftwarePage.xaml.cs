using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PCHealth.ViewModels;

namespace PCHealth.App.Views;

public sealed partial class SoftwarePage : Page
{
    public SoftwarePage()
    {
        ViewModel = App.Current.Services.GetRequiredService<SoftwareViewModel>();
        InitializeComponent();
    }

    public SoftwareViewModel ViewModel { get; }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (ViewModel.HasActiveMachine && !ViewModel.HasLoaded && !ViewModel.IsBusy)
        {
            await ViewModel.LoadCommand.ExecuteAsync(null);
        }
    }
}
