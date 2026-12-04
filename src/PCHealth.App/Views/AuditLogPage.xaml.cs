using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PCHealth.ViewModels;

namespace PCHealth.App.Views;

public sealed partial class AuditLogPage : Page
{
    public AuditLogPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<AuditLogViewModel>();
        InitializeComponent();
    }

    public AuditLogViewModel ViewModel { get; }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await ViewModel.LoadCommand.ExecuteAsync(null);
    }

    private void OnOpenLogsFolderClick(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(ViewModel.LogDirectoryPath);
        Process.Start(new ProcessStartInfo
        {
            FileName = ViewModel.LogDirectoryPath,
            UseShellExecute = true
        });
    }
}
