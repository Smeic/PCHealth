using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PCHealth.ViewModels;

namespace PCHealth.App.Views;

public sealed partial class WindowsUpdatePage : Page
{
    public WindowsUpdatePage()
    {
        ViewModel = App.Current.Services.GetRequiredService<WindowsUpdateViewModel>();
        InitializeComponent();
    }

    public WindowsUpdateViewModel ViewModel { get; }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (ViewModel.HasActiveMachine && !ViewModel.HasChecked && !ViewModel.IsBusy)
        {
            await ViewModel.CheckUpdatesCommand.ExecuteAsync(null);
        }
    }
}
