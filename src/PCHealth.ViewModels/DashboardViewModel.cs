using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Audit;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.SystemInfo;
using PCHealth.ViewModels.Formatting;

namespace PCHealth.ViewModels;

public sealed partial class DashboardViewModel : ObservableObject, IDisposable
{
    private readonly ISystemInfoService _systemInfoService;
    private readonly MainShellViewModel _shellViewModel;
    private CancellationTokenSource? _loadCts;

    public DashboardViewModel(
        ISystemInfoService systemInfoService,
        MainShellViewModel shellViewModel)
    {
        _systemInfoService = systemInfoService ?? throw new ArgumentNullException(nameof(systemInfoService));
        _shellViewModel = shellViewModel ?? throw new ArgumentNullException(nameof(shellViewModel));

        _shellViewModel.ActiveMachineChanged += OnActiveMachineChanged;
        UpdateTargetHeader(_shellViewModel.ActiveMachine);
    }

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _hasSnapshot;

    [ObservableProperty]
    private string _machineTitle = "Ningún equipo seleccionado";

    [ObservableProperty]
    private string _machineSubtitle = "Selecciona un equipo en Equipos y Flota para ver su estado general.";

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

    // Tarjeta 1: Almacenamiento
    [ObservableProperty]
    private string _storageHeadline = "Sin datos";

    [ObservableProperty]
    private string _storageDetail = "Pulsa Actualizar para consultar las unidades de disco.";

    [ObservableProperty]
    private string _storageStatusText = "Sin comprobar";

    [ObservableProperty]
    private string _storageStatusGlyph = "\uE9CE";

    // Tarjeta 2: Procesador y Memoria
    [ObservableProperty]
    private string _hardwareHeadline = "Sin datos";

    [ObservableProperty]
    private string _hardwareDetail = "CPU, memoria RAM y tiempo encendido.";

    [ObservableProperty]
    private double _memoryUsedPercentage;

    [ObservableProperty]
    private string _memoryProgressAutomationName = "Uso de memoria RAM sin datos";

    // Tarjeta 3: Sistema Operativo y BIOS
    [ObservableProperty]
    private string _osHeadline = "Sin datos";

    [ObservableProperty]
    private string _osDetail = "Sistema operativo, placa base y versión de BIOS.";

    // Tarjeta 4: Mantenimiento y Diagnóstico (preparada para Hitos 3-5)
    [ObservableProperty]
    private string _maintenanceSummary = "Accede a Software, Windows Update o Limpieza para gestionar este equipo.";

    public bool HasActiveMachine => _shellViewModel.ActiveMachine is not null;

    [RelayCommand]
    public async Task RefreshAsync()
    {
        var target = _shellViewModel.ActiveMachine;
        UpdateTargetHeader(target);

        if (target is null)
        {
            HasSnapshot = false;
            ShowBanner("Sin equipo seleccionado", "Elige un equipo en 'Equipos y Flota' o en el selector superior.", AuditSeverity.Information);
            return;
        }

        CancelInFlight();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        IsBusy = true;
        IsInfoBarOpen = false;
        LiveStatusAnnouncement = $"Actualizando resumen de {target.DisplayName}...";

        try
        {
            var snapshot = await _systemInfoService.GetSystemSnapshotAsync(target, cancellationToken: ct);
            if (ct.IsCancellationRequested || _shellViewModel.ActiveMachine?.Id != target.Id)
            {
                return;
            }

            ApplySnapshot(target, snapshot);
            LiveStatusAnnouncement = $"Resumen de {target.DisplayName} actualizado. {StorageHeadline}. {HardwareHeadline}.";
        }
        catch (OperationCanceledException)
        {
            LiveStatusAnnouncement = "Actualización del resumen cancelada.";
        }
        catch (Exception ex)
        {
            HasSnapshot = false;
            ShowBanner($"Error al consultar {target.DisplayName}", ex.Message, AuditSeverity.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public void GoToHardware() => _shellViewModel.NavigateTo(NavigationSection.Hardware);

    [RelayCommand]
    public void GoToSoftware() => _shellViewModel.NavigateTo(NavigationSection.Software);

    [RelayCommand]
    public void GoToWindowsUpdate() => _shellViewModel.NavigateTo(NavigationSection.WindowsUpdate);

    [RelayCommand]
    public void GoToCleanup() => _shellViewModel.NavigateTo(NavigationSection.Cleanup);

    [RelayCommand]
    public void GoToFleet() => _shellViewModel.NavigateTo(NavigationSection.Fleet);

    private void OnActiveMachineChanged(object? sender, MachineTarget? target)
    {
        CancelInFlight();
        UpdateTargetHeader(target);
        HasSnapshot = false;
        OnPropertyChanged(nameof(HasActiveMachine));
    }

    private void UpdateTargetHeader(MachineTarget? target)
    {
        if (target is null)
        {
            MachineTitle = "Ningún equipo seleccionado";
            MachineSubtitle = "Selecciona un equipo en Equipos y Flota para ver su estado general.";
        }
        else
        {
            MachineTitle = target.DisplayName;
            var groupPart = string.IsNullOrWhiteSpace(target.Group) ? "Sin grupo" : target.Group;
            MachineSubtitle = $"{target.Hostname}:{target.AgentPort} · Grupo: {groupPart}";
        }
    }

    private void ApplySnapshot(MachineTarget target, SystemSnapshot snapshot)
    {
        var disks = snapshot.Disks;
        var criticalCount = disks.Count(d => d.AlertLevel == DiskAlertLevel.Critical);
        var warningCount = disks.Count(d => d.AlertLevel == DiskAlertLevel.Warning);
        var tightestDisk = disks.OrderByDescending(d => d.UsedPercentage).FirstOrDefault();

        if (tightestDisk is null)
        {
            StorageHeadline = "Sin unidades detectadas";
            StorageDetail = "El agente no reportó unidades de disco listas.";
            StorageStatusText = "Sin discos";
            StorageStatusGlyph = "\uE9CE";
        }
        else
        {
            StorageHeadline = $"{disks.Count} unidad(es) · Mayor uso: {tightestDisk.Name} ({tightestDisk.UsedPercentage.ToString("N1", CultureInfo.CurrentCulture)} %)";
            StorageDetail = $"{tightestDisk.Name} tiene {ByteSizeFormatter.FormatBytes(tightestDisk.FreeBytes)} libres de {ByteSizeFormatter.FormatBytes(tightestDisk.TotalBytes)}.";

            if (criticalCount > 0)
            {
                StorageStatusText = $"{criticalCount} unidad(es) en estado crítico";
                StorageStatusGlyph = "\uEA39";
                ShowBanner("Alerta de disco crítico", $"El equipo {target.DisplayName} tiene {criticalCount} unidad(es) con más del 95 % ocupado.", AuditSeverity.Error);
            }
            else if (warningCount > 0)
            {
                StorageStatusText = $"{warningCount} unidad(es) con advertencia";
                StorageStatusGlyph = "\uE7BA";
                ShowBanner("Advertencia de almacenamiento", $"El equipo {target.DisplayName} tiene {warningCount} unidad(es) con más del 85 % ocupado.", AuditSeverity.Warning);
            }
            else
            {
                StorageStatusText = "Almacenamiento saludable";
                StorageStatusGlyph = "\uE73E";
            }
        }

        var hw = snapshot.Hardware;
        HardwareHeadline = $"{hw.Cpu.Name}";
        HardwareDetail = $"RAM: {ByteSizeFormatter.FormatBytes(hw.Memory.UsedBytes)} / {ByteSizeFormatter.FormatBytes(hw.Memory.TotalBytes)} ({hw.Memory.UsedPercentage.ToString("N1", CultureInfo.CurrentCulture)} %) · {hw.Gpus.Count} GPU(s)";
        MemoryUsedPercentage = hw.Memory.UsedPercentage;
        MemoryProgressAutomationName = $"Uso de memoria RAM en {target.DisplayName}: {hw.Memory.UsedPercentage.ToString("N1", CultureInfo.CurrentCulture)} por ciento.";

        OsHeadline = hw.OsCaption;
        OsDetail = $"Versión {hw.OsVersion} · Encendido hace {ByteSizeFormatter.FormatUptime(hw.Uptime)} · BIOS {hw.MotherboardBios.BiosVersion}";

        MaintenanceSummary = $"Última lectura: {snapshot.CollectedAtUtc.ToLocalTime():dd/MM/yyyy HH:mm:ss}. Usa los accesos rápidos para inspeccionar hardware, software, actualizaciones o limpieza.";
        HasSnapshot = true;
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
