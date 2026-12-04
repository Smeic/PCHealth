using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Fleet;
using PCHealth.Infrastructure.Remote.Services;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace PCHealth.App.Services;

public sealed class WinUiDialogService : IDialogService
{
    private Window? _window;

    public void Attach(Window window)
    {
        _window = window ?? throw new ArgumentNullException(nameof(window));
    }

    private XamlRoot RequireXamlRoot()
    {
        if (_window?.Content?.XamlRoot is null)
        {
            throw new InvalidOperationException("La ventana principal aún no tiene XamlRoot inicializado.");
        }

        return _window.Content.XamlRoot;
    }

    public async Task<bool> ShowConfirmationAsync(
        string title,
        string message,
        string primaryButtonText,
        string closeButtonText = "Cancelar")
    {
        var dialog = new ContentDialog
        {
            XamlRoot = RequireXamlRoot(),
            Title = title,
            Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap
            },
            PrimaryButtonText = primaryButtonText,
            CloseButtonText = closeButtonText,
            DefaultButton = ContentDialogButton.Close
        };
        AutomationProperties.SetName(dialog, title);

        var result = await dialog.ShowAsync();
        return result == ContentDialogResult.Primary;
    }

    public async Task ShowMessageAsync(
        string title,
        string message,
        string closeButtonText = "Aceptar")
    {
        var dialog = new ContentDialog
        {
            XamlRoot = RequireXamlRoot(),
            Title = title,
            Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap
            },
            CloseButtonText = closeButtonText,
            DefaultButton = ContentDialogButton.Close
        };
        AutomationProperties.SetName(dialog, title);

        await dialog.ShowAsync();
    }

    public async Task<MachineTarget?> ShowMachineEditorAsync(MachineTarget? existing = null)
    {
        var hostnameBox = new TextBox
        {
            Header = "Hostname o FQDN (obligatorio)",
            PlaceholderText = "Ej. PC-CONTAB-01.empresa.local",
            Text = existing?.Hostname ?? string.Empty
        };
        AutomationProperties.SetName(hostnameBox, "Hostname o FQDN del equipo");

        var displayNameBox = new TextBox
        {
            Header = "Nombre visible",
            PlaceholderText = "Ej. Contabilidad 01",
            Text = existing?.DisplayName ?? string.Empty
        };
        AutomationProperties.SetName(displayNameBox, "Nombre visible del equipo");

        var groupBox = new TextBox
        {
            Header = "Grupo / Departamento",
            PlaceholderText = "Ej. Contabilidad",
            Text = existing?.Group ?? string.Empty
        };
        AutomationProperties.SetName(groupBox, "Grupo o departamento");

        var portBox = new NumberBox
        {
            Header = "Puerto HTTPS del agente",
            Minimum = 1,
            Maximum = 65535,
            Value = existing?.AgentPort ?? 5443,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline
        };
        AutomationProperties.SetName(portBox, "Puerto HTTPS del agente");

        var notesBox = new TextBox
        {
            Header = "Notas (opcional)",
            PlaceholderText = "Ubicación, responsable u observaciones",
            Text = existing?.Notes ?? string.Empty,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 68
        };
        AutomationProperties.SetName(notesBox, "Notas del equipo");

        var errorBar = new InfoBar
        {
            IsOpen = false,
            Severity = InfoBarSeverity.Error,
            IsClosable = false
        };
        AutomationProperties.SetLiveSetting(errorBar, AutomationLiveSetting.Assertive);
        AutomationProperties.SetName(errorBar, "Error de validación del formulario de equipo");

        var panel = new StackPanel
        {
            Spacing = 12,
            MinWidth = 380
        };
        panel.Children.Add(errorBar);
        panel.Children.Add(hostnameBox);
        panel.Children.Add(displayNameBox);
        panel.Children.Add(groupBox);
        panel.Children.Add(portBox);
        panel.Children.Add(notesBox);

        var dialogTitle = existing is null ? "Añadir equipo administrado" : "Editar equipo administrado";
        var dialog = new ContentDialog
        {
            XamlRoot = RequireXamlRoot(),
            Title = dialogTitle,
            Content = panel,
            PrimaryButtonText = existing is null ? "Añadir" : "Guardar cambios",
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Primary
        };
        AutomationProperties.SetName(dialog, dialogTitle);

        MachineTarget? resultTarget = null;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            var host = hostnameBox.Text?.Trim() ?? string.Empty;
            if (!JsonMachineInventoryStore.IsValidHostname(host))
            {
                args.Cancel = true;
                errorBar.Title = "Hostname inválido";
                errorBar.Message = "Introduce un hostname o FQDN válido sin espacios ni protocolos.";
                errorBar.IsOpen = true;
                return;
            }

            var portValue = double.IsNaN(portBox.Value) ? 5443 : (int)portBox.Value;
            if (portValue is < 1 or > 65535)
            {
                args.Cancel = true;
                errorBar.Title = "Puerto inválido";
                errorBar.Message = "El puerto HTTPS debe estar entre 1 y 65535.";
                errorBar.IsOpen = true;
                return;
            }

            errorBar.IsOpen = false;
            var displayName = string.IsNullOrWhiteSpace(displayNameBox.Text) ? host : displayNameBox.Text.Trim();
            resultTarget = new MachineTarget(
                Id: existing?.Id ?? Guid.NewGuid(),
                Hostname: host,
                DisplayName: displayName,
                AgentPort: portValue,
                Group: string.IsNullOrWhiteSpace(groupBox.Text) ? null : groupBox.Text.Trim(),
                Notes: string.IsNullOrWhiteSpace(notesBox.Text) ? null : notesBox.Text.Trim());
        };

        var result = await dialog.ShowAsync();
        return result == ContentDialogResult.Primary ? resultTarget : null;
    }

    public async Task<string?> PickCsvFilePathAsync()
    {
        if (_window is null)
        {
            return null;
        }

        var picker = new FileOpenPicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            ViewMode = PickerViewMode.List
        };
        picker.FileTypeFilter.Add(".csv");
        picker.FileTypeFilter.Add(".txt");

        var hwnd = WindowNative.GetWindowHandle(_window);
        InitializeWithWindow.Initialize(picker, hwnd);

        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }
}
