using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Audit;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.Updates;
using PCHealth.ViewModels.Formatting;

namespace PCHealth.ViewModels;

public sealed partial class WindowsUpdateItemViewModel : ObservableObject
{
    public WindowsUpdateItemViewModel(WindowsUpdateItem item, bool isSelected = true)
    {
        Item = item ?? throw new ArgumentNullException(nameof(item));
        _isSelected = isSelected;
    }

    public WindowsUpdateItem Item { get; }

    [ObservableProperty]
    private bool _isSelected;

    public string UpdateId => Item.UpdateId;
    public string Title => Item.Title;
    public string KbDisplay => Item.KbArticleIds.Count > 0 ? string.Join(", ", Item.KbArticleIds) : "Sin KB";
    public string SizeFormatted => Item.MaxDownloadSizeBytes > 0
        ? ByteSizeFormatter.FormatBytes(Item.MaxDownloadSizeBytes)
        : "Tamaño variable";

    public string SeverityText => Item.Severity switch
    {
        UpdateSeverity.Critical => "Crítica",
        UpdateSeverity.Important => "Importante",
        UpdateSeverity.Moderate => "Moderada",
        UpdateSeverity.Low => "Baja",
        _ => "Recomendada"
    };

    public string SeverityGlyph => Item.Severity switch
    {
        UpdateSeverity.Critical => "\uEA39",
        UpdateSeverity.Important => "\uE7BA",
        UpdateSeverity.Moderate => "\uE946",
        _ => "\uE895"
    };

    public string DownloadStateText => Item.IsDownloaded ? "Ya descargada" : "Pendiente de descarga";
    public string RebootHintText => Item.RebootMayBeRequired ? "Puede requerir reinicio" : "Sin reinicio previsto";

    public string AutomationSummary =>
        $"{Title}, {KbDisplay}, severidad {SeverityText}, tamaño {SizeFormatted}, {DownloadStateText}, {RebootHintText}.";
}

public sealed partial class WindowsUpdateViewModel : ObservableObject, IDisposable
{
    private readonly IWindowsUpdateService _updateService;
    private readonly IMaintenanceAuditLogger _auditLogger;
    private readonly IDialogService _dialogService;
    private readonly MainShellViewModel _shellViewModel;
    private CancellationTokenSource? _opCts;

    public WindowsUpdateViewModel(
        IWindowsUpdateService updateService,
        IMaintenanceAuditLogger auditLogger,
        IDialogService dialogService,
        MainShellViewModel shellViewModel)
    {
        _updateService = updateService ?? throw new ArgumentNullException(nameof(updateService));
        _auditLogger = auditLogger ?? throw new ArgumentNullException(nameof(auditLogger));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _shellViewModel = shellViewModel ?? throw new ArgumentNullException(nameof(shellViewModel));

        _shellViewModel.ActiveMachineChanged += OnActiveMachineChanged;
        UpdateHeader(_shellViewModel.ActiveMachine);
    }

    public ObservableCollection<WindowsUpdateItemViewModel> PendingUpdates { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInstallSelected))]
    private bool _isBusy;

    [ObservableProperty]
    private bool _hasChecked;

    [ObservableProperty]
    private string _machineDisplayHeader = "Ningún equipo seleccionado";

    [ObservableProperty]
    private string _serviceStatusText = "Sin comprobar";

    [ObservableProperty]
    private string _lastCheckedText = "Sin comprobación reciente";

    [ObservableProperty]
    private bool _isRebootPending;

    [ObservableProperty]
    private int _progressPercent;

    [ObservableProperty]
    private string _progressPhaseText = string.Empty;

    [ObservableProperty]
    private string _progressMessage = string.Empty;

    [ObservableProperty]
    private string _progressAutomationName = "Progreso de Windows Update";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInstallSelected))]
    [NotifyPropertyChangedFor(nameof(SelectionSummary))]
    private int _selectedUpdatesCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectionSummary))]
    private string _selectedTotalSizeText = "0 B";

    [ObservableProperty]
    private bool _isInfoBarOpen;

    [ObservableProperty]
    private string _infoBarTitle = string.Empty;

    [ObservableProperty]
    private string _infoBarMessage = string.Empty;

    [ObservableProperty]
    private AuditSeverity _infoBarSeverity = AuditSeverity.Information;

    [ObservableProperty]
    private string _liveStatusAnnouncement = string.Empty;

    [ObservableProperty]
    private string _assertiveAnnouncement = string.Empty;

    public bool HasActiveMachine => _shellViewModel.ActiveMachine is not null;

    public bool CanInstallSelected => HasActiveMachine && !IsBusy && SelectedUpdatesCount > 0;

    public string SelectionSummary => SelectedUpdatesCount == 0
        ? "Ninguna actualización seleccionada"
        : $"{SelectedUpdatesCount} seleccionada(s) · Descarga estimada: {SelectedTotalSizeText}";

    [RelayCommand]
    public async Task CheckUpdatesAsync()
    {
        var target = _shellViewModel.ActiveMachine;
        UpdateHeader(target);

        if (target is null)
        {
            ClearState();
            ShowBanner("Sin equipo activo", "Selecciona un equipo en 'Equipos y Flota' para comprobar Windows Update.", AuditSeverity.Information);
            return;
        }

        CancelInFlight();
        _opCts = new CancellationTokenSource();
        var ct = _opCts.Token;

        IsBusy = true;
        IsInfoBarOpen = false;
        ProgressPercent = 5;
        ProgressPhaseText = "Buscando";
        ProgressMessage = $"Comprobando actualizaciones en {target.DisplayName}...";
        LiveStatusAnnouncement = ProgressMessage;

        try
        {
            var progress = new Progress<UpdateOperationProgress>(ApplyProgress);
            var summary = await _updateService.CheckForUpdatesAsync(target, progress, ct);

            if (ct.IsCancellationRequested || _shellViewModel.ActiveMachine?.Id != target.Id)
            {
                return;
            }

            ApplySummary(summary);

            var msg = summary.PendingUpdates.Count == 0
                ? $"El equipo {target.DisplayName} no tiene actualizaciones pendientes."
                : $"Se encontraron {summary.PendingUpdates.Count} actualización(es) pendiente(s) en {target.DisplayName}.";

            ShowBanner("Comprobación completada", msg, summary.RebootPending ? AuditSeverity.Warning : AuditSeverity.Information);

            if (summary.RebootPending)
            {
                AssertiveAnnouncement = $"Atención: el equipo {target.DisplayName} tiene un reinicio pendiente.";
            }
        }
        catch (OperationCanceledException)
        {
            ShowBanner("Búsqueda cancelada", "Se canceló la comprobación de Windows Update.", AuditSeverity.Warning);
        }
        catch (Exception ex)
        {
            ShowBanner($"Error en Windows Update ({target.DisplayName})", ex.Message, AuditSeverity.Error);
            AssertiveAnnouncement = $"Error al comprobar actualizaciones en {target.DisplayName}: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task InstallSelectedAsync()
    {
        var target = _shellViewModel.ActiveMachine;
        var selected = PendingUpdates.Where(u => u.IsSelected).ToArray();
        if (target is null || selected.Length == 0)
        {
            return;
        }

        var mayReboot = selected.Any(u => u.Item.RebootMayBeRequired);
        var rebootNote = mayReboot
            ? "\n\nNota: Una o más actualizaciones pueden requerir reiniciar el equipo al finalizar."
            : string.Empty;

        var confirmed = await _dialogService.ShowConfirmationAsync(
            "Confirmar descarga e instalación",
            $"¿Quieres descargar e instalar {selected.Length} actualización(es) ({SelectedTotalSizeText}) en '{target.DisplayName}' ({target.Hostname})?{rebootNote}",
            "Descargar e instalar");

        if (!confirmed)
        {
            LiveStatusAnnouncement = "Instalación de actualizaciones cancelada antes de iniciarse.";
            return;
        }

        CancelInFlight();
        _opCts = new CancellationTokenSource();
        var ct = _opCts.Token;

        IsBusy = true;
        IsInfoBarOpen = false;
        ProgressPercent = 5;
        ProgressPhaseText = "Iniciando";
        ProgressMessage = $"Iniciando instalación en {target.DisplayName}...";
        LiveStatusAnnouncement = ProgressMessage;

        try
        {
            var ids = selected.Select(u => u.UpdateId).ToArray();
            var progress = new Progress<UpdateOperationProgress>(ApplyProgress);
            var result = await _updateService.DownloadAndInstallAsync(target, ids, progress, ct);

            if (ct.IsCancellationRequested)
            {
                return;
            }

            IsRebootPending = IsRebootPending || result.RebootRequired;

            var okCount = result.ItemResults.Count(r => r.Succeeded);
            var failCount = result.ItemResults.Count - okCount;
            var severity = !result.Succeeded
                ? AuditSeverity.Error
                : result.RebootRequired
                    ? AuditSeverity.Warning
                    : AuditSeverity.Information;

            var summaryText = result.Succeeded
                ? (result.RebootRequired
                    ? $"Se instalaron {okCount} actualización(es) en {target.DisplayName}. Es necesario reiniciar el equipo."
                    : $"Se instalaron correctamente {okCount} actualización(es) en {target.DisplayName}.")
                : $"Resultado mixto en {target.DisplayName}: {okCount} instaladas, {failCount} con error. {result.ErrorMessage}";

            ShowBanner(
                result.Succeeded ? "Instalación finalizada" : "Instalación con errores",
                summaryText,
                severity);

            if (result.RebootRequired || !result.Succeeded)
            {
                AssertiveAnnouncement = summaryText;
            }

            // Retirar de la lista las que sí se instalaron correctamente.
            var installedIds = result.ItemResults
                .Where(r => r.Succeeded)
                .Select(r => r.UpdateId)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            for (var i = PendingUpdates.Count - 1; i >= 0; i--)
            {
                if (installedIds.Contains(PendingUpdates[i].UpdateId))
                {
                    PendingUpdates.RemoveAt(i);
                }
            }

            RecalculateSelection();

            await _auditLogger.LogAsync(new MaintenanceAuditEntry(
                Id: Guid.NewGuid(),
                TimestampUtc: DateTimeOffset.UtcNow,
                OperatorIdentity: Environment.UserName,
                TargetHostname: target.Hostname,
                ActionType: MaintenanceActionType.WindowsUpdateInstall,
                DryRun: false,
                Succeeded: result.Succeeded,
                Severity: severity,
                Summary: summaryText,
                Details: string.Join(Environment.NewLine, result.ItemResults.Select(r =>
                    $"{(r.Succeeded ? "[OK]" : "[ERROR]")} {r.Title} (0x{r.HResult:X8})"))),
                CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            ShowBanner("Instalación cancelada", "Se canceló la operación de Windows Update.", AuditSeverity.Warning);
            AssertiveAnnouncement = "Instalación de Windows Update cancelada.";
        }
        catch (Exception ex)
        {
            ShowBanner($"Error al instalar en {target.DisplayName}", ex.Message, AuditSeverity.Error);
            AssertiveAnnouncement = $"Error durante la instalación en {target.DisplayName}: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public void CancelOperation() => CancelInFlight();

    [RelayCommand]
    public void SelectAll()
    {
        foreach (var item in PendingUpdates)
        {
            item.IsSelected = true;
        }

        RecalculateSelection();
        LiveStatusAnnouncement = $"Todas las actualizaciones seleccionadas ({SelectedUpdatesCount}).";
    }

    [RelayCommand]
    public void ClearSelection()
    {
        foreach (var item in PendingUpdates)
        {
            item.IsSelected = false;
        }

        RecalculateSelection();
        LiveStatusAnnouncement = "Selección de actualizaciones limpiada.";
    }

    private void ApplySummary(UpdateStatusSummary summary)
    {
        PendingUpdates.Clear();
        foreach (var item in summary.PendingUpdates)
        {
            var vm = new WindowsUpdateItemViewModel(item, isSelected: true);
            vm.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(WindowsUpdateItemViewModel.IsSelected))
                {
                    RecalculateSelection();
                }
            };
            PendingUpdates.Add(vm);
        }

        IsRebootPending = summary.RebootPending;
        ServiceStatusText = summary.ServiceStatus;
        LastCheckedText = $"Última comprobación: {summary.CheckedAtUtc.ToLocalTime():dd/MM/yyyy HH:mm:ss}";
        HasChecked = true;
        RecalculateSelection();
    }

    private void ApplyProgress(UpdateOperationProgress progress)
    {
        ProgressPercent = Math.Clamp(progress.OverallPercent, 0, 100);
        ProgressPhaseText = progress.Phase switch
        {
            UpdateOperationPhase.Searching => "Buscando",
            UpdateOperationPhase.Downloading => "Descargando",
            UpdateOperationPhase.Installing => "Instalando",
            UpdateOperationPhase.Completed => "Completado",
            UpdateOperationPhase.Cancelled => "Cancelado",
            UpdateOperationPhase.Failed => "Error",
            _ => "Preparando"
        };
        ProgressMessage = progress.Message;
        ProgressAutomationName = $"Windows Update — {ProgressPhaseText}: {ProgressPercent} por ciento. {ProgressMessage}";
        LiveStatusAnnouncement = $"{ProgressPhaseText}: {ProgressMessage}";
    }

    private void RecalculateSelection()
    {
        var selected = PendingUpdates.Where(u => u.IsSelected).ToArray();
        SelectedUpdatesCount = selected.Length;
        SelectedTotalSizeText = ByteSizeFormatter.FormatBytes(selected.Sum(u => u.Item.MaxDownloadSizeBytes));
    }

    private void OnActiveMachineChanged(object? sender, MachineTarget? target)
    {
        CancelInFlight();
        UpdateHeader(target);
        ClearState();
        OnPropertyChanged(nameof(HasActiveMachine));
        OnPropertyChanged(nameof(CanInstallSelected));
    }

    private void UpdateHeader(MachineTarget? target)
    {
        MachineDisplayHeader = target is null
            ? "Ningún equipo seleccionado"
            : $"{target.DisplayName} ({target.Hostname})";
    }

    private void ClearState()
    {
        PendingUpdates.Clear();
        HasChecked = false;
        IsRebootPending = false;
        ServiceStatusText = "Sin comprobar";
        LastCheckedText = "Sin comprobación reciente";
        ProgressPercent = 0;
        ProgressPhaseText = string.Empty;
        ProgressMessage = string.Empty;
        RecalculateSelection();
    }

    private void ShowBanner(string title, string message, AuditSeverity severity)
    {
        InfoBarTitle = title;
        InfoBarMessage = message;
        InfoBarSeverity = severity;
        IsInfoBarOpen = true;
        LiveStatusAnnouncement = $"{title}. {message}";
    }

    private void CancelInFlight()
    {
        if (_opCts is not null)
        {
            _opCts.Cancel();
            _opCts.Dispose();
            _opCts = null;
        }
    }

    public void Dispose()
    {
        _shellViewModel.ActiveMachineChanged -= OnActiveMachineChanged;
        CancelInFlight();
    }
}
