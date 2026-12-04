using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using PCHealth.ViewModels;

namespace PCHealth.App.Views;

public sealed partial class CleanupPage : Page
{
    public CleanupPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<CleanupViewModel>();
        InitializeComponent();
    }

    public CleanupViewModel ViewModel { get; }
}
