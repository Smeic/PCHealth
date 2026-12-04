using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Audit;
using PCHealth.Core.Models.Fleet;

namespace PCHealth.ViewModels;

public sealed partial class BatchTargetItemViewModel : ObservableObject
{
    public BatchTargetItemViewModel(MachineTarget target)
    {
        Target = target ?? throw new ArgumentNullException(nameof(target));
    }

    public MachineTarget Target { get; }
    public Guid MachineId => Target.Id;
    public string DisplayName => Target.DisplayName;
    public string Hostname => Target.Hostname;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    [NotifyPropertyChangedFor(nameof(StateGlyph))]
    [NotifyPropertyChangedFor(nameof(AutomationSummary))]
    private BatchTargetState _state = BatchTargetState.Queued;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutomationSummary))]
    private int _percentComplete;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutomationSummary))]
    private string _statusMessage = "Pendiente";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutomationSummary))]
    private string? _errorMessage;

    public string StateText => State switch
    {
        BatchTargetState.Queued => "En cola",
        BatchTargetState.Running => "En ejecución",
        BatchTargetState.Succeeded => "Completado",
        BatchTargetState.Failed => "Error",
        BatchTargetState.Cancelled => "Cancelado",
        _ => "Pendiente"
    };

    public string StateGlyph => State switch
    {
        BatchTargetState.Succeeded => "\uE73E",
        BatchTargetState.Failed => "\uEA39",
        BatchTargetState.Cancelled => "\uE711",
        BatchTargetState.Running => "\uE895",
        _ => "\uE823"
    };

    public string AutomationSummary =>
        $"{DisplayName} ({Hostname}), estado {StateText}, {PercentComplete} por ciento: {StatusMessage}" +
        (string.IsNullOrWhiteSpace(ErrorMessage) ? string.Empty : $". Error: {ErrorMessage}");

    public void ApplyProgress(BatchTargetProgress progress)
    {
        State = progress.State;
        PercentComplete = Math.Clamp(progress.PercentComplete, 0, 100);
        StatusMessage = progress.StatusMessage;
        ErrorMessage = progress.ErrorMessage;
    }
}

public sealed partial class BatchOperationsViewModel : ObservableObject, IDisposable
{
    public const string ActionCheckUpdates = "Comprobar Windows Update";
    public const string ActionInstallUpdates = "Descargar e instalar Windows Update";
    public const string ActionCleanTemp = "Limpiar carpetas temporales";
    public const string ActionDeleteProfiles = "Eliminar perfiles inactivos";

    private readonly IBatchMaintenanceCoordinator _coordinator;
    private readonly IDialogService _dialogService;
    private readonly FleetViewModel _fleetViewModel;
    private readonly MainShellViewModel _shellViewModel;
    private CancellationTokenSource? _batchCts;

    public BatchOperationsViewModel(
        IBatchMaintenanceCoordinator coordinator,
        IDialogService dialogService,
        FleetViewModel fleetViewModel,
        MainShellViewModel shellViewModel)
    {
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _fleetViewModel = fleetViewModel ?? throw new ArgumentNullException(nameof(fleetViewModel));
        _shellViewModel = shellViewModel ?? throw new ArgumentNullException(nameof(shellViewModel));
    }

    public ObservableCollection<BatchTargetItemViewModel> TargetItems { get; } = new();

    public IReadOnlyList<string> AvailableActions { get; } =
    [
        ActionCheckUpdates,
        ActionInstallUpdates,
        ActionCleanTemp,
        ActionDeleteProfiles
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExecuteBatch))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExecuteButtonText))]
    private string _selectedAction = ActionCheckUpdates;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExecuteButtonText))]
    private bool _isDryRunMode = true;

    [ObservableProperty]
    private int _maxConcurrency = 4;

    [ObservableProperty]
    private int _minInactiveDays = 90;

    [ObservableProperty]
    private bool _includeUserTemp = true;

    [ObservableProperty]
    private bool _includeSystemTemp = true;

    [ObservableProperty]
    private int _overallPercent;

    [ObservableProperty]
    private string _targetsSummary = "Carga los equipos seleccionados desde Flota para iniciar un lote.";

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

    public bool CanExecuteBatch => !IsBusy && TargetItems.Count > 0;

    public string ExecuteButtonText =>
        SelectedAction == ActionCheckUpdates
            ? "Ejecutar comprobación en lote"
            : IsDryRunMode
                ? "Simular lote (Dry Run)"
                : "Ejecutar lote real";

    [RelayCommand]
    public void LoadFromFleetSelection()
    {
        var selected = _fleetViewModel.GetSelectedBatchTargets();
        if (selected.Count == 0)
        {
            selected = _shellViewModel.Machines.ToArray();
        }

        LoadTargets(selected);
    }

    public void LoadTargets(IReadOnlyList<MachineTarget> targets)
    {
        TargetItems.Clear();
        foreach (var target in targets)
        {
            TargetItems.Add(new BatchTargetItemViewModel(target));
        }

        OverallPercent = 0;
        TargetsSummary = TargetItems.Count == 0
            ? "No hay equipos cargados en el lote. Añade equipos en 'Equipos y Flota'."
            : $"{TargetItems.Count} equipo(s) listo(s) en el lote.";
        OnPropertyChanged(nameof(CanExecuteBatch));
        LiveStatusAnnouncement = TargetsSummary;
    }

    [RelayCommand]
    public async Task ExecuteBatchAsync()
    {
        if (TargetItems.Count == 0 || IsBusy)
        {
            return;
        }

        var actionType = MapActionType(SelectedAction);
        var targets = TargetItems.Select(t => t.Target).ToArray();

        if (!IsDryRunMode && actionType != BatchActionType.CheckWindowsUpdates)
        {
            var hostList = string.Join(", ", targets.Take(8).Select(t => t.Hostname));
            if (targets.Length > 8)
            {
                hostList += $" y {targets.Length - 8} más";
            }

            var confirmed = await _dialogService.ShowConfirmationAsync(
                "Confirmar operación real por lotes",
                $"Vas a ejecutar '{SelectedAction}' en modo REAL sobre {targets.Length} equipo(s):\n\n{hostList}\n\nConcurrencia máxima: {Math.Clamp(MaxConcurrency, 1, 16)}. ¿Deseas continuar?",
                "Ejecutar en los equipos");

            if (!confirmed)
            {
                LiveStatusAnnouncement = "Ejecución por lotes cancelada antes de iniciarse.";
                return;
            }
        }

        CancelInFlight();
        _batchCts = new CancellationTokenSource();
        var ct = _batchCts.Token;

        IsBusy = true;
        IsInfoBarOpen = false;
        OverallPercent = 0;
        LiveStatusAnnouncement = $"Iniciando lote '{SelectedAction}' sobre {targets.Length} equipo(s)...";

        var request = new BatchActionRequest(
            ActionType: actionType,
            DryRun: IsDryRunMode,
            MinInactiveProfileDays: Math.Max(0, MinInactiveDays),
            IncludeUserTemp: IncludeUserTemp,
            IncludeSystemTemp: IncludeSystemTemp);

        try
        {
            var progress = new Progress<BatchTargetProgress>(ApplyTargetProgress);
            var report = await _coordinator.ExecuteBatchAsync(
                targets,
                request,
                Math.Clamp(MaxConcurrency, 1, 16),
                progress,
                ct);

            foreach (var r in report.Results)
            {
                ApplyTargetProgress(r);
            }

            OverallPercent = 100;
            var ok = report.Results.Count(r => r.State == BatchTargetState.Succeeded);
            var fail = report.Results.Count(r => r.State == BatchTargetState.Failed);
            var cancelled = report.Results.Count(r => r.State == BatchTargetState.Cancelled);

            var severity = fail > 0
                ? AuditSeverity.Error
                : cancelled > 0
                    ? AuditSeverity.Warning
                    : AuditSeverity.Information;

            var summary = $"Lote finalizado: {ok} completado(s), {fail} con error, {cancelled} cancelado(s).";
            ShowBanner("Resultado de operación por lote", summary, severity);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public void CancelBatch()
    {
        CancelInFlight();
        LiveStatusAnnouncement = "Solicitando cancelación del lote...";
    }

    private void ApplyTargetProgress(BatchTargetProgress progress)
    {
        var item = TargetItems.FirstOrDefault(t => t.MachineId == progress.MachineId);
        item?.ApplyProgress(progress);

        if (TargetItems.Count > 0)
        {
            OverallPercent = (int)Math.Round(TargetItems.Average(t => t.PercentComplete));
        }
    }

    private static BatchActionType MapActionType(string label) => label switch
    {
        ActionInstallUpdates => BatchActionType.InstallWindowsUpdates,
        ActionCleanTemp => BatchActionType.CleanTemporaryFiles,
        ActionDeleteProfiles => BatchActionType.DeleteInactiveProfiles,
        _ => BatchActionType.CheckWindowsUpdates
    };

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
        if (_batchCts is not null)
        {
            _batchCts.Cancel();
            _batchCts.Dispose();
            _batchCts = null;
        }
    }

    public void Dispose() => CancelInFlight();
}
