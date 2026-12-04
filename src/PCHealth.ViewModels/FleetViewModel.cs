using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Audit;
using PCHealth.Core.Models.Fleet;

namespace PCHealth.ViewModels;

public sealed partial class FleetViewModel : ObservableObject
{
    public const string AllGroupsOption = "Todos los grupos";

    private readonly IMachineInventoryStore _inventoryStore;
    private readonly IAgentConnectionService _connectionService;
    private readonly IMaintenanceAuditLogger _auditLogger;
    private readonly IDialogService _dialogService;
    private readonly MainShellViewModel _shellViewModel;

    private readonly List<MachineListItemViewModel> _allItems = new();

    public FleetViewModel(
        IMachineInventoryStore inventoryStore,
        IAgentConnectionService connectionService,
        IMaintenanceAuditLogger auditLogger,
        IDialogService dialogService,
        MainShellViewModel shellViewModel)
    {
        _inventoryStore = inventoryStore ?? throw new ArgumentNullException(nameof(inventoryStore));
        _connectionService = connectionService ?? throw new ArgumentNullException(nameof(connectionService));
        _auditLogger = auditLogger ?? throw new ArgumentNullException(nameof(auditLogger));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _shellViewModel = shellViewModel ?? throw new ArgumentNullException(nameof(shellViewModel));

        Groups.Add(AllGroupsOption);
    }

    public ObservableCollection<MachineListItemViewModel> VisibleMachines { get; } = new();
    public ObservableCollection<string> Groups { get; } = new();

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private string _selectedGroup = AllGroupsOption;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _liveStatusAnnouncement = string.Empty;

    [ObservableProperty]
    private bool _isInfoBarOpen;

    [ObservableProperty]
    private string _infoBarTitle = string.Empty;

    [ObservableProperty]
    private string _infoBarMessage = string.Empty;

    [ObservableProperty]
    private AuditSeverity _infoBarSeverity = AuditSeverity.Information;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBatchSelection))]
    [NotifyPropertyChangedFor(nameof(BatchSelectionSummary))]
    private int _selectedForBatchCount;

    [ObservableProperty]
    private int _totalMachinesCount;

    [ObservableProperty]
    private int _onlineMachinesCount;

    public bool HasBatchSelection => SelectedForBatchCount > 0;

    public string BatchSelectionSummary => SelectedForBatchCount == 1
        ? "1 equipo seleccionado para lote"
        : $"{SelectedForBatchCount} equipos seleccionados para lote";

    public IReadOnlyList<MachineTarget> GetSelectedBatchTargets() =>
        _allItems.Where(i => i.IsSelectedForBatch).Select(i => i.Target).ToArray();

    [RelayCommand]
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        IsBusy = true;
        try
        {
            var targets = await _inventoryStore.GetAllAsync(cancellationToken);
            var previousHealth = _allItems.ToDictionary(i => i.Id);

            _allItems.Clear();
            foreach (var target in targets)
            {
                var vm = new MachineListItemViewModel(target);
                if (previousHealth.TryGetValue(target.Id, out var prev))
                {
                    vm.Reachability = prev.Reachability;
                    vm.AgentVersion = prev.AgentVersion;
                    vm.OsVersion = prev.OsVersion;
                    vm.LatencyMs = prev.LatencyMs;
                    vm.LastError = prev.LastError;
                    vm.LastCheckedUtc = prev.LastCheckedUtc;
                    vm.IsSelectedForBatch = prev.IsSelectedForBatch;
                }

                vm.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(MachineListItemViewModel.IsSelectedForBatch))
                    {
                        UpdateCounters();
                    }
                };

                _allItems.Add(vm);
            }

            RebuildGroups();
            ApplyFilters();
            UpdateCounters();
            _shellViewModel.SyncMachines(targets);

            LiveStatusAnnouncement = $"Inventario cargado: {TotalMachinesCount} equipos registrados.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ShowBanner("Error al cargar el inventario", ex.Message, AuditSeverity.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task AddMachineAsync(CancellationToken cancellationToken = default)
    {
        var created = await _dialogService.ShowMachineEditorAsync(null);
        if (created is null)
        {
            return;
        }

        try
        {
            await _inventoryStore.UpsertAsync(created, cancellationToken);
            await LoadAsync(cancellationToken);
            ShowBanner("Equipo añadido", $"Se ha añadido {created.DisplayName} ({created.Hostname}).", AuditSeverity.Information);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ShowBanner("No se pudo guardar el equipo", ex.Message, AuditSeverity.Error);
        }
    }

    [RelayCommand]
    public async Task EditMachineAsync(MachineListItemViewModel? item, CancellationToken cancellationToken = default)
    {
        if (item is null)
        {
            return;
        }

        var updated = await _dialogService.ShowMachineEditorAsync(item.Target);
        if (updated is null)
        {
            return;
        }

        try
        {
            await _inventoryStore.UpsertAsync(updated, cancellationToken);
            await LoadAsync(cancellationToken);
            ShowBanner("Equipo actualizado", $"Cambios guardados para {updated.DisplayName}.", AuditSeverity.Information);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ShowBanner("No se pudo actualizar el equipo", ex.Message, AuditSeverity.Error);
        }
    }

    [RelayCommand]
    public async Task RemoveMachineAsync(MachineListItemViewModel? item, CancellationToken cancellationToken = default)
    {
        if (item is null)
        {
            return;
        }

        var confirmed = await _dialogService.ShowConfirmationAsync(
            "Eliminar equipo del inventario",
            $"¿Quieres eliminar '{item.DisplayName}' ({item.Hostname}) de tu lista local de equipos? El agente instalado en el equipo remoto no se desinstalará.",
            "Eliminar");

        if (!confirmed)
        {
            return;
        }

        try
        {
            await _inventoryStore.RemoveAsync(item.Id, cancellationToken);
            await LoadAsync(cancellationToken);
            ShowBanner("Equipo eliminado", $"Se eliminó {item.DisplayName} de la lista local.", AuditSeverity.Information);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ShowBanner("Error al eliminar equipo", ex.Message, AuditSeverity.Error);
        }
    }

    [RelayCommand]
    public async Task ImportCsvAsync(CancellationToken cancellationToken = default)
    {
        var path = await _dialogService.PickCsvFilePathAsync();
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        await using var stream = File.OpenRead(path);
        await ImportCsvFromStreamAsync(stream, Path.GetFileName(path), cancellationToken);
    }

    public async Task<CsvImportResult?> ImportCsvFromStreamAsync(
        Stream csvStream,
        string sourceLabel = "archivo CSV",
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(csvStream);

        IsBusy = true;
        try
        {
            var result = await _inventoryStore.ImportFromCsvAsync(csvStream, cancellationToken);
            await LoadAsync(cancellationToken);

            var summary = $"Importación desde {sourceLabel}: {result.AddedCount} añadidos, {result.UpdatedCount} actualizados, {result.SkippedDuplicateCount} duplicados omitidos y {result.Errors.Count} errores.";
            var severity = result.Errors.Count > 0 ? AuditSeverity.Warning : AuditSeverity.Information;
            ShowBanner("Importación CSV completada", summary, severity);

            await _auditLogger.LogAsync(new MaintenanceAuditEntry(
                Id: Guid.NewGuid(),
                TimestampUtc: DateTimeOffset.UtcNow,
                OperatorIdentity: Environment.UserName,
                TargetHostname: "FLEET",
                ActionType: MaintenanceActionType.CsvImport,
                DryRun: false,
                Succeeded: result.Errors.Count == 0,
                Severity: severity,
                Summary: summary,
                Details: result.Errors.Count == 0
                    ? null
                    : string.Join(Environment.NewLine, result.Errors.Select(e => $"Línea {e.LineNumber}: {e.Reason}"))),
                cancellationToken);

            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ShowBanner("Error al importar CSV", ex.Message, AuditSeverity.Error);
            return null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task CheckAllHealthAsync(CancellationToken cancellationToken = default)
    {
        var targets = VisibleMachines.Select(m => m.Target).ToArray();
        if (targets.Length == 0)
        {
            ShowBanner("Sin equipos", "No hay equipos visibles para comprobar.", AuditSeverity.Information);
            return;
        }

        IsBusy = true;
        LiveStatusAnnouncement = $"Comprobando conexión con {targets.Length} equipos...";
        try
        {
            var progress = new Progress<MachineHealthStatus>(ApplySingleHealthStatus);
            var statuses = await _connectionService.CheckFleetHealthAsync(
                targets,
                maxConcurrency: 8,
                progress: progress,
                cancellationToken: cancellationToken);

            foreach (var status in statuses)
            {
                ApplySingleHealthStatus(status);
            }

            UpdateCounters();

            var online = statuses.Count(s => s.Reachability == AgentReachability.Online);
            var unauthorized = statuses.Count(s => s.Reachability == AgentReachability.Unauthorized);
            var offline = statuses.Count - online - unauthorized;

            var summary = $"Comprobación finalizada: {online} en línea, {offline} sin conexión y {unauthorized} sin autorización.";
            var severity = offline > 0 || unauthorized > 0 ? AuditSeverity.Warning : AuditSeverity.Information;
            ShowBanner("Estado de la flota actualizado", summary, severity);

            await _auditLogger.LogAsync(new MaintenanceAuditEntry(
                Id: Guid.NewGuid(),
                TimestampUtc: DateTimeOffset.UtcNow,
                OperatorIdentity: Environment.UserName,
                TargetHostname: "FLEET",
                ActionType: MaintenanceActionType.HealthCheck,
                DryRun: false,
                Succeeded: true,
                Severity: severity,
                Summary: summary), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            ShowBanner("Comprobación cancelada", "Se canceló la comprobación de conectividad de la flota.", AuditSeverity.Warning);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task CheckSingleHealthAsync(MachineListItemViewModel? item, CancellationToken cancellationToken = default)
    {
        if (item is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var status = await _connectionService.CheckHealthAsync(item.Target, cancellationToken);
            item.ApplyHealthStatus(status);
            UpdateCounters();
            LiveStatusAnnouncement = $"{item.DisplayName}: {item.StatusText}.";
        }
        catch (OperationCanceledException)
        {
            LiveStatusAnnouncement = "Comprobación cancelada.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public void InspectMachine(MachineListItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        _shellViewModel.InspectMachine(item.Target, NavigationSection.Dashboard);
    }

    [RelayCommand]
    public void OpenBatchForSelected()
    {
        if (!HasBatchSelection)
        {
            ShowBanner("Selección vacía", "Marca al menos un equipo para abrir operaciones por lote.", AuditSeverity.Information);
            return;
        }

        _shellViewModel.NavigateTo(NavigationSection.BatchOperations);
    }

    [RelayCommand]
    public void SelectAllVisible()
    {
        foreach (var item in VisibleMachines)
        {
            item.IsSelectedForBatch = true;
        }

        UpdateCounters();
        LiveStatusAnnouncement = $"{SelectedForBatchCount} equipos seleccionados para lote.";
    }

    [RelayCommand]
    public void ClearSelection()
    {
        foreach (var item in _allItems)
        {
            item.IsSelectedForBatch = false;
        }

        UpdateCounters();
        LiveStatusAnnouncement = "Selección de lote limpiada.";
    }

    partial void OnSearchTextChanged(string value) => ApplyFilters();

    partial void OnSelectedGroupChanged(string value) => ApplyFilters();

    private void ApplySingleHealthStatus(MachineHealthStatus status)
    {
        var item = _allItems.FirstOrDefault(i => i.Id == status.MachineId);
        item?.ApplyHealthStatus(status);
    }

    private void RebuildGroups()
    {
        var current = SelectedGroup;
        var distinctGroups = _allItems
            .Select(i => i.GroupLabel)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g, StringComparer.OrdinalIgnoreCase)
            .ToList();

        Groups.Clear();
        Groups.Add(AllGroupsOption);
        foreach (var group in distinctGroups)
        {
            Groups.Add(group);
        }

        SelectedGroup = Groups.Contains(current) ? current : AllGroupsOption;
    }

    private void ApplyFilters()
    {
        var query = SearchText?.Trim() ?? string.Empty;
        var filterGroup = SelectedGroup;

        var filtered = _allItems.Where(item =>
        {
            if (!string.IsNullOrEmpty(filterGroup) &&
                !string.Equals(filterGroup, AllGroupsOption, StringComparison.Ordinal) &&
                !string.Equals(item.GroupLabel, filterGroup, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (string.IsNullOrEmpty(query))
            {
                return true;
            }

            return item.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.Hostname.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.GroupLabel.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (item.Notes?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);
        });

        VisibleMachines.Clear();
        foreach (var item in filtered)
        {
            VisibleMachines.Add(item);
        }
    }

    private void UpdateCounters()
    {
        TotalMachinesCount = _allItems.Count;
        OnlineMachinesCount = _allItems.Count(i => i.Reachability == AgentReachability.Online);
        SelectedForBatchCount = _allItems.Count(i => i.IsSelectedForBatch);
    }

    private void ShowBanner(string title, string message, AuditSeverity severity)
    {
        InfoBarTitle = title;
        InfoBarMessage = message;
        InfoBarSeverity = severity;
        IsInfoBarOpen = true;
        LiveStatusAnnouncement = $"{title}. {message}";
    }
}
