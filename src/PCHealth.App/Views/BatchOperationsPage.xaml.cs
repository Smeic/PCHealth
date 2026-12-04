using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PCHealth.ViewModels;

namespace PCHealth.App.Views;

public sealed partial class BatchOperationsPage : Page
{
    public BatchOperationsPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<BatchOperationsViewModel>();
        InitializeComponent();
    }

    public BatchOperationsViewModel ViewModel { get; }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (!ViewModel.IsBusy)
        {
            ViewModel.LoadFromFleetSelectionCommand.Execute(null);
        }
    }
}
