using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Audit;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.Software;
using PCHealth.ViewModels.Formatting;

namespace PCHealth.ViewModels;

public sealed class SoftwareItemViewModel
{
    public SoftwareItemViewModel(InstalledSoftwareItem item)
    {
        Item = item ?? throw new ArgumentNullException(nameof(item));
    }

    public InstalledSoftwareItem Item { get; }

    public string DisplayName => Item.DisplayName;
    public string VersionDisplay => string.IsNullOrWhiteSpace(Item.DisplayVersion) ? "—" : Item.DisplayVersion!;
    public string PublisherDisplay => string.IsNullOrWhiteSpace(Item.Publisher) ? "Desconocido" : Item.Publisher!;
    public string InstallDateDisplay => string.IsNullOrWhiteSpace(Item.InstallDate) ? "—" : Item.InstallDate!;
    public string SizeDisplay => Item.EstimatedSizeKb.HasValue
        ? ByteSizeFormatter.FormatBytes(Item.EstimatedSizeKb.Value * 1024L)
        : "—";

    public string SourceDisplay => Item.Source switch
    {
        SoftwareRegistrySource.LocalMachine64 => "Sistema (64-bit)",
        SoftwareRegistrySource.LocalMachine32 => "Sistema (32-bit)",
        SoftwareRegistrySource.CurrentUser => "Usuario actual",
        SoftwareRegistrySource.LoadedUserHive => string.IsNullOrWhiteSpace(Item.UserSid) ? "Usuario (perfil)" : $"Usuario ({Item.UserSid})",
        _ => "Registro"
    };

    public string AutomationSummary =>
        $"{DisplayName}, versión {VersionDisplay}, fabricante {PublisherDisplay}, origen {SourceDisplay}, fecha {InstallDateDisplay}, tamaño {SizeDisplay}.";
}

public sealed partial class SoftwareViewModel : ObservableObject, IDisposable
{
    public const string SourceAll = "Todos los orígenes";
    public const string SourceMachine64 = "Sistema (64-bit)";
    public const string SourceMachine32 = "Sistema (32-bit)";
    public const string SourceUser = "Usuario";

    public const string SortNameAsc = "Nombre (A-Z)";
    public const string SortNameDesc = "Nombre (Z-A)";
    public const string SortPublisher = "Fabricante";
    public const string SortInstallDateDesc = "Fecha más reciente";
    public const string SortSizeDesc = "Mayor tamaño";

    private readonly ISoftwareInventoryService _softwareService;
    private readonly MainShellViewModel _shellViewModel;
    private readonly List<SoftwareItemViewModel> _allItems = new();
    private CancellationTokenSource? _loadCts;

    public SoftwareViewModel(
        ISoftwareInventoryService softwareService,
        MainShellViewModel shellViewModel)
    {
        _softwareService = softwareService ?? throw new ArgumentNullException(nameof(softwareService));
        _shellViewModel = shellViewModel ?? throw new ArgumentNullException(nameof(shellViewModel));

        _shellViewModel.ActiveMachineChanged += OnActiveMachineChanged;
        UpdateHeader(_shellViewModel.ActiveMachine);
    }

    public ObservableCollection<SoftwareItemViewModel> VisibleItems { get; } = new();

    public IReadOnlyList<string> SourceFilterOptions { get; } =
    [
        SourceAll,
        SourceMachine64,
        SourceMachine32,
        SourceUser
    ];

    public IReadOnlyList<string> SortOptions { get; } =
    [
        SortNameAsc,
        SortNameDesc,
        SortPublisher,
        SortInstallDateDesc,
        SortSizeDesc
    ];

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _hasLoaded;

    [ObservableProperty]
    private string _machineDisplayHeader = "Ningún equipo seleccionado";

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private string _selectedSourceFilter = SourceAll;

    [ObservableProperty]
    private string _selectedSort = SortNameAsc;

    [ObservableProperty]
    private bool _includeSystemComponents;

    [ObservableProperty]
    private int _totalCount;

    [ObservableProperty]
    private int _visibleCount;

    [ObservableProperty]
    private string _resultsCountSummary = "Sin datos cargados.";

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

    public bool HasActiveMachine => _shellViewModel.ActiveMachine is not null;

    [RelayCommand]
    public async Task LoadAsync()
    {
        var target = _shellViewModel.ActiveMachine;
        UpdateHeader(target);

        if (target is null)
        {
            ClearItems();
            ShowBanner("Sin equipo activo", "Selecciona un equipo en 'Equipos y Flota' para consultar el software instalado.", AuditSeverity.Information);
            return;
        }

        CancelInFlight();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        IsBusy = true;
        IsInfoBarOpen = false;
        LiveStatusAnnouncement = $"Consultando software instalado en {target.DisplayName}...";

        try
        {
            var options = new SoftwareQueryOptions(IncludeSystemComponents: IncludeSystemComponents);
            var items = await _softwareService.GetInstalledSoftwareAsync(target, options, cancellationToken: ct);

            if (ct.IsCancellationRequested || _shellViewModel.ActiveMachine?.Id != target.Id)
            {
                return;
            }

            _allItems.Clear();
            foreach (var item in items)
            {
                _allItems.Add(new SoftwareItemViewModel(item));
            }

            HasLoaded = true;
            ApplyFiltersAndSort(announce: true);
        }
        catch (OperationCanceledException)
        {
            LiveStatusAnnouncement = "Consulta de software cancelada.";
        }
        catch (Exception ex)
        {
            ClearItems();
            ShowBanner($"Error al consultar software de {target.DisplayName}", ex.Message, AuditSeverity.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public void Cancel() => CancelInFlight();

    partial void OnSearchTextChanged(string value)
    {
        if (HasLoaded)
        {
            ApplyFiltersAndSort(announce: true);
        }
    }

    partial void OnSelectedSourceFilterChanged(string value)
    {
        if (HasLoaded)
        {
            ApplyFiltersAndSort(announce: true);
        }
    }

    partial void OnSelectedSortChanged(string value)
    {
        if (HasLoaded)
        {
            ApplyFiltersAndSort(announce: false);
        }
    }

    partial void OnIncludeSystemComponentsChanged(bool value)
    {
        if (HasActiveMachine && HasLoaded && !IsBusy)
        {
            _ = LoadAsync();
        }
    }

    private void OnActiveMachineChanged(object? sender, MachineTarget? target)
    {
        CancelInFlight();
        UpdateHeader(target);
        ClearItems();
        OnPropertyChanged(nameof(HasActiveMachine));
    }

    private void UpdateHeader(MachineTarget? target)
    {
        MachineDisplayHeader = target is null
            ? "Ningún equipo seleccionado"
            : $"{target.DisplayName} ({target.Hostname})";
    }

    private void ApplyFiltersAndSort(bool announce)
    {
        var query = SearchText?.Trim() ?? string.Empty;
        IEnumerable<SoftwareItemViewModel> filtered = _allItems;

        filtered = SelectedSourceFilter switch
        {
            SourceMachine64 => filtered.Where(i => i.Item.Source == SoftwareRegistrySource.LocalMachine64),
            SourceMachine32 => filtered.Where(i => i.Item.Source == SoftwareRegistrySource.LocalMachine32),
            SourceUser => filtered.Where(i => i.Item.Source is SoftwareRegistrySource.CurrentUser or SoftwareRegistrySource.LoadedUserHive),
            _ => filtered
        };

        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(i =>
                i.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                i.PublisherDisplay.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                i.VersionDisplay.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (i.Item.InstallLocation?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        filtered = SelectedSort switch
        {
            SortNameDesc => filtered.OrderByDescending(i => i.DisplayName, StringComparer.OrdinalIgnoreCase),
            SortPublisher => filtered.OrderBy(i => i.PublisherDisplay, StringComparer.OrdinalIgnoreCase)
                .ThenBy(i => i.DisplayName, StringComparer.OrdinalIgnoreCase),
            SortInstallDateDesc => filtered.OrderByDescending(i => i.Item.InstallDate ?? string.Empty, StringComparer.Ordinal)
                .ThenBy(i => i.DisplayName, StringComparer.OrdinalIgnoreCase),
            SortSizeDesc => filtered.OrderByDescending(i => i.Item.EstimatedSizeKb ?? -1L)
                .ThenBy(i => i.DisplayName, StringComparer.OrdinalIgnoreCase),
            _ => filtered.OrderBy(i => i.DisplayName, StringComparer.OrdinalIgnoreCase)
        };

        VisibleItems.Clear();
        foreach (var item in filtered)
        {
            VisibleItems.Add(item);
        }

        TotalCount = _allItems.Count;
        VisibleCount = VisibleItems.Count;
        ResultsCountSummary = VisibleCount == TotalCount
            ? $"{TotalCount} aplicaciones instaladas"
            : $"Mostrando {VisibleCount} de {TotalCount} aplicaciones";

        if (announce)
        {
            LiveStatusAnnouncement = ResultsCountSummary + ".";
        }
    }

    private void ClearItems()
    {
        _allItems.Clear();
        VisibleItems.Clear();
        TotalCount = 0;
        VisibleCount = 0;
        HasLoaded = false;
        ResultsCountSummary = "Sin datos cargados.";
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
        if (_loadCts is not null)
        {
            _loadCts.Cancel();
            _loadCts.Dispose();
            _loadCts = null;
        }
    }

    public void Dispose()
    {
        _shellViewModel.ActiveMachineChanged -= OnActiveMachineChanged;
        CancelInFlight();
    }
}
