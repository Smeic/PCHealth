using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Audit;

namespace PCHealth.ViewModels;

public sealed class AuditLogItemViewModel
{
    public AuditLogItemViewModel(MaintenanceAuditEntry entry)
    {
        Entry = entry ?? throw new ArgumentNullException(nameof(entry));
    }

    public MaintenanceAuditEntry Entry { get; }

    public string TimestampText => Entry.TimestampUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.CurrentCulture);
    public string TargetHostname => Entry.TargetHostname;
    public string OperatorIdentity => Entry.OperatorIdentity;
    public string ActionText => Entry.ActionType switch
    {
        MaintenanceActionType.HealthCheck => "Comprobación de flota",
        MaintenanceActionType.CsvImport => "Importación CSV",
        MaintenanceActionType.WindowsUpdateCheck => "Búsqueda Windows Update",
        MaintenanceActionType.WindowsUpdateInstall => "Instalación Windows Update",
        MaintenanceActionType.TempCleanup => "Limpieza temporales",
        MaintenanceActionType.ProfileDeletion => "Perfiles inactivos",
        MaintenanceActionType.BatchOperation => "Operación por lote",
        _ => Entry.ActionType.ToString()
    };

    public string ModeBadge => Entry.DryRun ? "Simulación" : "Real";
    public string Summary => Entry.Summary;
    public string? Details => Entry.Details;

    public string SeverityText => Entry.Severity switch
    {
        AuditSeverity.Error => "Error",
        AuditSeverity.Warning => "Advertencia",
        _ => "Información"
    };

    public string SeverityGlyph => Entry.Severity switch
    {
        AuditSeverity.Error => "\uEA39",
        AuditSeverity.Warning => "\uE7BA",
        _ => "\uE946"
    };

    public string AutomationSummary =>
        $"{TimestampText}, {SeverityText}, {ActionText} ({ModeBadge}) en {TargetHostname} por {OperatorIdentity}: {Summary}";
}

public sealed partial class AuditLogViewModel : ObservableObject
{
    public const string SeverityAll = "Todas las severidades";
    public const string SeverityInfo = "Información";
    public const string SeverityWarning = "Advertencia";
    public const string SeverityError = "Error";

    private readonly IMaintenanceAuditLogger _auditLogger;
    private readonly List<AuditLogItemViewModel> _allEntries = new();

    public AuditLogViewModel(IMaintenanceAuditLogger auditLogger)
    {
        _auditLogger = auditLogger ?? throw new ArgumentNullException(nameof(auditLogger));
    }

    public ObservableCollection<AuditLogItemViewModel> VisibleEntries { get; } = new();

    public IReadOnlyList<string> SeverityFilterOptions { get; } =
    [
        SeverityAll,
        SeverityInfo,
        SeverityWarning,
        SeverityError
    ];

    public string LogDirectoryPath => _auditLogger.LogDirectoryPath;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private string _selectedSeverityFilter = SeverityAll;

    [ObservableProperty]
    private string _entriesCountSummary = "Sin eventos cargados.";

    [ObservableProperty]
    private string _liveStatusAnnouncement = string.Empty;

    [RelayCommand]
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        IsBusy = true;
        try
        {
            var entries = await _auditLogger.GetRecentEntriesAsync(maxEntries: 300, cancellationToken);
            _allEntries.Clear();
            foreach (var entry in entries)
            {
                _allEntries.Add(new AuditLogItemViewModel(entry));
            }

            ApplyFilters(announce: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    partial void OnSearchTextChanged(string value) => ApplyFilters(announce: true);
    partial void OnSelectedSeverityFilterChanged(string value) => ApplyFilters(announce: true);

    private void ApplyFilters(bool announce)
    {
        var query = SearchText?.Trim() ?? string.Empty;
        IEnumerable<AuditLogItemViewModel> filtered = _allEntries;

        filtered = SelectedSeverityFilter switch
        {
            SeverityInfo => filtered.Where(e => e.Entry.Severity == AuditSeverity.Information),
            SeverityWarning => filtered.Where(e => e.Entry.Severity == AuditSeverity.Warning),
            SeverityError => filtered.Where(e => e.Entry.Severity == AuditSeverity.Error),
            _ => filtered
        };

        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(e =>
                e.TargetHostname.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                e.Summary.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                e.ActionText.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                e.OperatorIdentity.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (e.Details?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        VisibleEntries.Clear();
        foreach (var item in filtered)
        {
            VisibleEntries.Add(item);
        }

        EntriesCountSummary = $"Mostrando {VisibleEntries.Count} de {_allEntries.Count} eventos de auditoría";
        if (announce)
        {
            LiveStatusAnnouncement = EntriesCountSummary + ".";
        }
    }
}
