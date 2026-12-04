using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Audit;
using PCHealth.Core.Models.Cleanup;
using PCHealth.Core.Models.Fleet;
using PCHealth.ViewModels.Formatting;

namespace PCHealth.ViewModels;

public sealed partial class InactiveProfileItemViewModel : ObservableObject
{
    public InactiveProfileItemViewModel(InactiveProfileInfo info)
    {
        Info = info ?? throw new ArgumentNullException(nameof(info));
    }

    public InactiveProfileInfo Info { get; }

    [ObservableProperty]
    private bool _isSelected;

    public string Sid => Info.Sid;
    public string AccountName => Info.AccountName;
    public string LocalPath => Info.LocalPath;
    public int InactiveDays => Info.InactiveDays;
    public string InactiveDaysText => $"{Info.InactiveDays} días sin uso";
    public string LastUseText => Info.LastUseTimeUtc.HasValue
        ? $"Último uso: {Info.LastUseTimeUtc.Value.ToLocalTime():dd/MM/yyyy}"
        : "Sin fecha";
    public string EstimatedSizeFormatted => ByteSizeFormatter.FormatBytes(Info.EstimatedSizeBytes);

    public string AutomationSummary =>
        $"Perfil {AccountName}, ruta {LocalPath}, SID {Sid}, {InactiveDaysText}, tamaño estimado {EstimatedSizeFormatted}.";
}

public sealed partial class CleanupViewModel : ObservableObject, IDisposable
{
    private readonly ICleanupService _cleanupService;
    private readonly IMaintenanceAuditLogger _auditLogger;
    private readonly IDialogService _dialogService;
    private readonly MainShellViewModel _shellViewModel;
    private CancellationTokenSource? _opCts;

    public CleanupViewModel(
        ICleanupService cleanupService,
        IMaintenanceAuditLogger auditLogger,
        IDialogService dialogService,
        MainShellViewModel shellViewModel)
    {
        _cleanupService = cleanupService ?? throw new ArgumentNullException(nameof(cleanupService));
        _auditLogger = auditLogger ?? throw new ArgumentNullException(nameof(auditLogger));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _shellViewModel = shellViewModel ?? throw new ArgumentNullException(nameof(shellViewModel));

        _shellViewModel.ActiveMachineChanged += OnActiveMachineChanged;
        UpdateHeader(_shellViewModel.ActiveMachine);
    }

    public ObservableCollection<InactiveProfileItemViewModel> InactiveProfiles { get; } = new();
    public ObservableCollection<string> ReportDetails { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExecuteTempCleanup))]
    [NotifyPropertyChangedFor(nameof(CanExecuteProfileDeletion))]
    private bool _isBusy;

    [ObservableProperty]
    private string _machineDisplayHeader = "Ningún equipo seleccionado";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExecuteTempCleanup))]
    private bool _includeUserTemp = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExecuteTempCleanup))]
    private bool _includeSystemTemp = true;

    /// <summary>
    /// Modo simulación (DryRun) activado por defecto por seguridad (regla win-maintenance-csharp).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TempActionButtonText))]
    [NotifyPropertyChangedFor(nameof(ProfileActionButtonText))]
    [NotifyPropertyChangedFor(nameof(DryRunStatusText))]
    private bool _isDryRunMode = true;

    [ObservableProperty]
    private int _minInactiveDays = 90;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExecuteProfileDeletion))]
    [NotifyPropertyChangedFor(nameof(SelectedProfilesSummary))]
    private int _selectedProfilesCount;

    [ObservableProperty]
    private int _progressPercent;

    [ObservableProperty]
    private string _progressStage = string.Empty;

    [ObservableProperty]
    private string _progressMessage = string.Empty;

    [ObservableProperty]
    private string _progressAutomationName = "Progreso de limpieza";

    [ObservableProperty]
    private string _lastReportHeadline = "Ejecuta una simulación (Dry Run) para previsualizar el espacio recuperable.";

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

    public bool CanExecuteTempCleanup => HasActiveMachine && !IsBusy && (IncludeUserTemp || IncludeSystemTemp);

    public bool CanExecuteProfileDeletion => HasActiveMachine && !IsBusy && SelectedProfilesCount > 0;

    public string TempActionButtonText => IsDryRunMode ? "Simular limpieza (Dry Run)" : "Ejecutar limpieza real";

    public string ProfileActionButtonText => IsDryRunMode
        ? "Simular eliminación de perfiles"
        : "Eliminar perfiles seleccionados";

    public string DryRunStatusText => IsDryRunMode
        ? "Modo Simulación activo (no se borrará ningún archivo ni perfil)"
        : "Modo Real activo (se solicitará confirmación antes de borrar)";

    public string SelectedProfilesSummary => SelectedProfilesCount == 0
        ? "Ningún perfil marcado"
        : $"{SelectedProfilesCount} perfil(es) marcado(s)";

    [RelayCommand]
    public async Task RunTempCleanupAsync()
    {
        var target = _shellViewModel.ActiveMachine;
        if (target is null)
        {
            ShowBanner("Sin equipo activo", "Selecciona un equipo en 'Equipos y Flota' para ejecutar limpieza.", AuditSeverity.Information);
            return;
        }

        var scope = TempCleanupScope.None;
        if (IncludeUserTemp) scope |= TempCleanupScope.UserTemp;
        if (IncludeSystemTemp) scope |= TempCleanupScope.SystemTemp;

        if (scope == TempCleanupScope.None)
        {
            ShowBanner("Sin ubicaciones", "Marca al menos Temporales de usuario o Temporales del sistema.", AuditSeverity.Warning);
            return;
        }

        if (!IsDryRunMode)
        {
            var confirmed = await _dialogService.ShowConfirmationAsync(
                "Confirmar limpieza real de archivos temporales",
                $"Vas a eliminar archivos temporales ({scope}) en '{target.DisplayName}' ({target.Hostname}).\n\nLos archivos bloqueados o en uso se omitirán automáticamente. Esta acción no se puede deshacer.",
                "Limpiar ahora");

            if (!confirmed)
            {
                LiveStatusAnnouncement = "Limpieza real cancelada antes de iniciarse.";
                return;
            }
        }

        CancelInFlight();
        _opCts = new CancellationTokenSource();
        var ct = _opCts.Token;

        IsBusy = true;
        IsInfoBarOpen = false;
        ReportDetails.Clear();
        ProgressPercent = 5;
        ProgressStage = IsDryRunMode ? "Simulación" : "Limpieza";
        ProgressMessage = $"Analizando temporales en {target.DisplayName}...";

        try
        {
            var progress = new Progress<CleanupProgress>(ApplyProgress);
            var report = await _cleanupService.CleanTemporaryFilesAsync(target, scope, IsDryRunMode, progress, ct);

            if (ct.IsCancellationRequested)
            {
                return;
            }

            var reclaimedText = ByteSizeFormatter.FormatBytes(report.ReclaimedBytes);
            LastReportHeadline = report.DryRun
                ? $"[Simulación] {report.FilesDeleted} archivo(s) elegibles ({reclaimedText} recuperables) en {target.DisplayName}."
                : $"Limpieza completada en {target.DisplayName}: {report.FilesDeleted} eliminados, {report.FilesSkipped} omitidos ({reclaimedText} liberados).";

            foreach (var root in report.ScannedRoots)
            {
                ReportDetails.Add($"Ruta escaneada: {root}");
            }

            foreach (var skipped in report.SkippedSamples)
            {
                ReportDetails.Add($"Omitido: {skipped.Path} — {skipped.Reason}");
            }

            var severity = report.FilesSkipped > 0 ? AuditSeverity.Warning : AuditSeverity.Information;
            ShowBanner(report.DryRun ? "Simulación completada" : "Limpieza de temporales completada", LastReportHeadline, severity);

            await _auditLogger.LogAsync(new MaintenanceAuditEntry(
                Id: Guid.NewGuid(),
                TimestampUtc: DateTimeOffset.UtcNow,
                OperatorIdentity: Environment.UserName,
                TargetHostname: target.Hostname,
                ActionType: MaintenanceActionType.TempCleanup,
                DryRun: report.DryRun,
                Succeeded: true,
                Severity: severity,
                Summary: LastReportHeadline), CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            ShowBanner("Operación cancelada", "Se canceló la operación sobre archivos temporales.", AuditSeverity.Warning);
            AssertiveAnnouncement = "Limpieza de archivos temporales cancelada.";
        }
        catch (Exception ex)
        {
            ShowBanner($"Error en limpieza ({target.DisplayName})", ex.Message, AuditSeverity.Error);
            AssertiveAnnouncement = $"Error al limpiar temporales en {target.DisplayName}: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task LoadInactiveProfilesAsync()
    {
        var target = _shellViewModel.ActiveMachine;
        if (target is null)
        {
            ShowBanner("Sin equipo activo", "Selecciona un equipo en 'Equipos y Flota' para consultar perfiles inactivos.", AuditSeverity.Information);
            return;
        }

        CancelInFlight();
        _opCts = new CancellationTokenSource();
        var ct = _opCts.Token;

        IsBusy = true;
        IsInfoBarOpen = false;
        ProgressPercent = 20;
        ProgressStage = "Analizando perfiles";
        ProgressMessage = $"Consultando Win32_UserProfile (Special=False, Loaded=False, >= {MinInactiveDays} días) en {target.DisplayName}...";

        try
        {
            var profiles = await _cleanupService.GetInactiveUserProfilesAsync(target, Math.Max(0, MinInactiveDays), ct);
            if (ct.IsCancellationRequested || _shellViewModel.ActiveMachine?.Id != target.Id)
            {
                return;
            }

            InactiveProfiles.Clear();
            foreach (var p in profiles)
            {
                var vm = new InactiveProfileItemViewModel(p);
                vm.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(InactiveProfileItemViewModel.IsSelected))
                    {
                        UpdateSelectedProfilesCount();
                    }
                };
                InactiveProfiles.Add(vm);
            }

            UpdateSelectedProfilesCount();
            ProgressPercent = 100;
            ShowBanner(
                "Perfiles inactivos analizados",
                profiles.Count == 0
                    ? $"No se encontraron perfiles elegibles con al menos {MinInactiveDays} días de inactividad en {target.DisplayName}."
                    : $"Se encontraron {profiles.Count} perfil(es) elegible(s) (Special=False, Loaded=False) en {target.DisplayName}.",
                AuditSeverity.Information);
        }
        catch (OperationCanceledException)
        {
            ShowBanner("Consulta cancelada", "Se canceló la búsqueda de perfiles inactivos.", AuditSeverity.Warning);
        }
        catch (Exception ex)
        {
            ShowBanner($"Error al consultar perfiles ({target.DisplayName})", ex.Message, AuditSeverity.Error);
            AssertiveAnnouncement = $"Error al consultar perfiles en {target.DisplayName}: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task DeleteSelectedProfilesAsync()
    {
        var target = _shellViewModel.ActiveMachine;
        var selected = InactiveProfiles.Where(p => p.IsSelected).ToArray();
        if (target is null || selected.Length == 0)
        {
            return;
        }

        if (!IsDryRunMode)
        {
            var profileList = string.Join("\n", selected.Select(p => $"• {p.AccountName} ({p.Sid}) — {p.LocalPath} ({p.InactiveDaysText})"));
            var confirmed = await _dialogService.ShowConfirmationAsync(
                "Confirmación reforzada: eliminar perfiles de usuario",
                $"Vas a eliminar de forma PERMANENTE {selected.Length} perfil(es) inactivo(s) en '{target.DisplayName}' ({target.Hostname}) mediante Win32_UserProfile:\n\n{profileList}\n\nTodos los documentos locales de esos perfiles se perderán definitivamente.",
                "Eliminar perfiles permanentemente");

            if (!confirmed)
            {
                LiveStatusAnnouncement = "Eliminación de perfiles cancelada antes de iniciarse.";
                return;
            }
        }

        CancelInFlight();
        _opCts = new CancellationTokenSource();
        var ct = _opCts.Token;

        IsBusy = true;
        IsInfoBarOpen = false;
        ReportDetails.Clear();
        ProgressPercent = 10;
        ProgressStage = IsDryRunMode ? "Simulación de perfiles" : "Eliminación de perfiles";
        ProgressMessage = $"Procesando {selected.Length} perfil(es) en {target.DisplayName}...";

        try
        {
            var sids = selected.Select(p => p.Sid).ToArray();
            var progress = new Progress<CleanupProgress>(ApplyProgress);
            var report = await _cleanupService.DeleteInactiveProfilesAsync(
                target, sids, Math.Max(0, MinInactiveDays), IsDryRunMode, progress, ct);

            if (ct.IsCancellationRequested)
            {
                return;
            }

            foreach (var r in report.Results)
            {
                var status = r.DryRun ? "[SIMULACIÓN OK]" : r.Deleted ? "[ELIMINADO]" : $"[ERROR] {r.ErrorMessage}";
                ReportDetails.Add($"{r.Sid} ({r.LocalPath}) -> {status}");
            }

            var hasErrors = report.Results.Any(r => !string.IsNullOrWhiteSpace(r.ErrorMessage));
            var severity = hasErrors ? AuditSeverity.Warning : AuditSeverity.Information;

            LastReportHeadline = report.DryRun
                ? $"[Simulación] {report.ProfilesDeleted} de {report.ProfilesEvaluated} perfil(es) elegibles en {target.DisplayName}."
                : $"Eliminación completada en {target.DisplayName}: {report.ProfilesDeleted} de {report.ProfilesEvaluated} perfil(es) eliminados.";

            ShowBanner(
                report.DryRun ? "Simulación de perfiles completada" : "Eliminación de perfiles finalizada",
                LastReportHeadline,
                severity);

            if (hasErrors)
            {
                AssertiveAnnouncement = $"Alguno de los perfiles seleccionados en {target.DisplayName} no pudo procesarse. Revisa el detalle.";
            }

            if (!report.DryRun)
            {
                var deletedSids = report.Results
                    .Where(r => r.Deleted)
                    .Select(r => r.Sid)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                for (var i = InactiveProfiles.Count - 1; i >= 0; i--)
                {
                    if (deletedSids.Contains(InactiveProfiles[i].Sid))
                    {
                        InactiveProfiles.RemoveAt(i);
                    }
                }

                UpdateSelectedProfilesCount();
            }

            await _auditLogger.LogAsync(new MaintenanceAuditEntry(
                Id: Guid.NewGuid(),
                TimestampUtc: DateTimeOffset.UtcNow,
                OperatorIdentity: Environment.UserName,
                TargetHostname: target.Hostname,
                ActionType: MaintenanceActionType.ProfileDeletion,
                DryRun: report.DryRun,
                Succeeded: !hasErrors,
                Severity: severity,
                Summary: LastReportHeadline), CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            ShowBanner("Operación cancelada", "Se canceló el procesamiento de perfiles inactivos.", AuditSeverity.Warning);
            AssertiveAnnouncement = "Eliminación de perfiles cancelada.";
        }
        catch (Exception ex)
        {
            ShowBanner($"Error al procesar perfiles ({target.DisplayName})", ex.Message, AuditSeverity.Error);
            AssertiveAnnouncement = $"Error al procesar perfiles en {target.DisplayName}: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public void CancelOperation() => CancelInFlight();

    private void ApplyProgress(CleanupProgress progress)
    {
        ProgressPercent = Math.Clamp(progress.PercentComplete, 0, 100);
        ProgressStage = progress.Stage;
        ProgressMessage = progress.Message;
        ProgressAutomationName = $"{progress.Stage}: {ProgressPercent} por ciento. {progress.Message}";
        LiveStatusAnnouncement = $"{progress.Stage}: {progress.Message}";
    }

    private void UpdateSelectedProfilesCount()
    {
        SelectedProfilesCount = InactiveProfiles.Count(p => p.IsSelected);
    }

    private void OnActiveMachineChanged(object? sender, MachineTarget? target)
    {
        CancelInFlight();
        UpdateHeader(target);
        InactiveProfiles.Clear();
        ReportDetails.Clear();
        UpdateSelectedProfilesCount();
        OnPropertyChanged(nameof(HasActiveMachine));
        OnPropertyChanged(nameof(CanExecuteTempCleanup));
        OnPropertyChanged(nameof(CanExecuteProfileDeletion));
    }

    private void UpdateHeader(MachineTarget? target)
    {
        MachineDisplayHeader = target is null
            ? "Ningún equipo seleccionado"
            : $"{target.DisplayName} ({target.Hostname})";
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
