using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Audit;
using PCHealth.Core.Models.Fleet;
using PCHealth.Core.Models.SystemInfo;
using PCHealth.ViewModels.Formatting;

namespace PCHealth.ViewModels;

public sealed partial class HardwareViewModel : ObservableObject, IDisposable
{
    private readonly ISystemInfoService _systemInfoService;
    private readonly MainShellViewModel _shellViewModel;
    private CancellationTokenSource? _loadCts;

    public HardwareViewModel(
        ISystemInfoService systemInfoService,
        MainShellViewModel shellViewModel)
    {
        _systemInfoService = systemInfoService ?? throw new ArgumentNullException(nameof(systemInfoService));
        _shellViewModel = shellViewModel ?? throw new ArgumentNullException(nameof(shellViewModel));

        _shellViewModel.ActiveMachineChanged += OnActiveMachineChanged;
        UpdateTargetHeader(_shellViewModel.ActiveMachine);
    }

    public ObservableCollection<DiskDriveItemViewModel> Disks { get; } = new();
    public ObservableCollection<MemoryModuleItemViewModel> MemoryModules { get; } = new();
    public ObservableCollection<GpuItemViewModel> Gpus { get; } = new();

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _hasData;

    [ObservableProperty]
    private string _machineDisplayHeader = "Ningún equipo seleccionado";

    [ObservableProperty]
    private string _progressMessage = string.Empty;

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
    private string _collectedAtText = "Sin datos recopilados";

    [ObservableProperty]
    private string _osCaption = "—";

    [ObservableProperty]
    private string _osVersion = "—";

    [ObservableProperty]
    private string _uptimeText = "—";

    [ObservableProperty]
    private string _cpuName = "—";

    [ObservableProperty]
    private string _cpuDetails = "—";

    [ObservableProperty]
    private double _memoryUsedPercent;

    [ObservableProperty]
    private string _memorySummary = "—";

    [ObservableProperty]
    private string _memoryAutomationDescription = "Uso de memoria RAM sin datos.";

    [ObservableProperty]
    private string _boardSummary = "—";

    [ObservableProperty]
    private string _boardSerial = "—";

    [ObservableProperty]
    private string _biosSummary = "—";

    [ObservableProperty]
    private string _biosReleaseDateText = "—";

    [ObservableProperty]
    private int _diskAlertCount;

    public bool HasActiveMachine => _shellViewModel.ActiveMachine is not null;

    [RelayCommand]
    public async Task LoadAsync()
    {
        var target = _shellViewModel.ActiveMachine;
        UpdateTargetHeader(target);

        if (target is null)
        {
            ClearSnapshotData();
            ShowBanner("Sin equipo activo", "Selecciona un equipo en 'Equipos y Flota' para consultar su hardware y discos.", AuditSeverity.Information);
            return;
        }

        CancelInFlight();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        IsBusy = true;
        IsInfoBarOpen = false;
        ProgressMessage = $"Conectando con {target.DisplayName}...";
        LiveStatusAnnouncement = $"Cargando hardware y discos de {target.DisplayName}.";

        try
        {
            var progress = new Progress<string>(msg => ProgressMessage = msg);
            var snapshot = await _systemInfoService.GetSystemSnapshotAsync(target, progress, ct);

            if (ct.IsCancellationRequested || _shellViewModel.ActiveMachine?.Id != target.Id)
            {
                return;
            }

            ApplySnapshot(snapshot);
            var alertSuffix = DiskAlertCount > 0
                ? $" Atención: {DiskAlertCount} unidad(es) con alerta de espacio."
                : " Todas las unidades tienen espacio saludable.";
            LiveStatusAnnouncement = $"Hardware y discos de {target.DisplayName} cargados ({Disks.Count} unidades).{alertSuffix}";
        }
        catch (OperationCanceledException)
        {
            ProgressMessage = "Consulta cancelada.";
            LiveStatusAnnouncement = "Consulta de hardware cancelada.";
        }
        catch (Exception ex)
        {
            ClearSnapshotData();
            ShowBanner($"No se pudo leer {target.DisplayName}", ex.Message, AuditSeverity.Error);
        }
        finally
        {
            IsBusy = false;
            ProgressMessage = string.Empty;
        }
    }

    [RelayCommand]
    public void Cancel()
    {
        CancelInFlight();
    }

    private void OnActiveMachineChanged(object? sender, MachineTarget? target)
    {
        CancelInFlight();
        UpdateTargetHeader(target);
        ClearSnapshotData();
        OnPropertyChanged(nameof(HasActiveMachine));
    }

    private void UpdateTargetHeader(MachineTarget? target)
    {
        MachineDisplayHeader = target is null
            ? "Ningún equipo seleccionado"
            : $"{target.DisplayName} ({target.Hostname})";
    }

    private void ApplySnapshot(SystemSnapshot snapshot)
    {
        Disks.Clear();
        foreach (var disk in snapshot.Disks)
        {
            Disks.Add(new DiskDriveItemViewModel(disk));
        }

        DiskAlertCount = snapshot.Disks.Count(d => d.AlertLevel != DiskAlertLevel.Normal);

        MemoryModules.Clear();
        foreach (var module in snapshot.Hardware.Memory.Modules)
        {
            MemoryModules.Add(new MemoryModuleItemViewModel(module));
        }

        Gpus.Clear();
        foreach (var gpu in snapshot.Hardware.Gpus)
        {
            Gpus.Add(new GpuItemViewModel(gpu));
        }

        CollectedAtText = $"Actualizado: {snapshot.CollectedAtUtc.ToLocalTime():dd/MM/yyyy HH:mm:ss}";
        OsCaption = snapshot.Hardware.OsCaption;
        OsVersion = snapshot.Hardware.OsVersion;
        UptimeText = ByteSizeFormatter.FormatUptime(snapshot.Hardware.Uptime);

        var cpu = snapshot.Hardware.Cpu;
        CpuName = cpu.Name;
        CpuDetails = $"{cpu.Manufacturer} · {cpu.PhysicalCores} núcleos físicos / {cpu.LogicalProcessors} lógicos · {cpu.MaxClockSpeedMhz} MHz · {cpu.Architecture}";

        var mem = snapshot.Hardware.Memory;
        MemoryUsedPercent = mem.UsedPercentage;
        MemorySummary = $"{ByteSizeFormatter.FormatBytes(mem.UsedBytes)} en uso de {ByteSizeFormatter.FormatBytes(mem.TotalBytes)} ({ByteSizeFormatter.FormatBytes(mem.AvailableBytes)} disponibles · {mem.UsedPercentage.ToString("N1", CultureInfo.CurrentCulture)} %)";
        MemoryAutomationDescription = $"Memoria RAM: {mem.UsedPercentage.ToString("N1", CultureInfo.CurrentCulture)} por ciento en uso, {ByteSizeFormatter.FormatBytes(mem.AvailableBytes)} disponibles de {ByteSizeFormatter.FormatBytes(mem.TotalBytes)}.";

        var mb = snapshot.Hardware.MotherboardBios;
        BoardSummary = $"{mb.BoardManufacturer} — {mb.BoardProduct}";
        BoardSerial = mb.BoardSerialNumber;
        BiosSummary = $"{mb.BiosManufacturer} · Versión {mb.BiosVersion}";
        BiosReleaseDateText = mb.BiosReleaseDate.HasValue
            ? mb.BiosReleaseDate.Value.ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.CurrentCulture)
            : "Fecha no disponible";

        HasData = true;

        if (DiskAlertCount > 0)
        {
            var hasCritical = snapshot.Disks.Any(d => d.AlertLevel == DiskAlertLevel.Critical);
            ShowBanner(
                hasCritical ? "Alerta crítica de almacenamiento" : "Advertencia de espacio en disco",
                $"Se detectaron {DiskAlertCount} unidad(es) con poco espacio libre en {snapshot.MachineName}.",
                hasCritical ? AuditSeverity.Error : AuditSeverity.Warning);
        }
    }

    private void ClearSnapshotData()
    {
        Disks.Clear();
        MemoryModules.Clear();
        Gpus.Clear();
        DiskAlertCount = 0;
        HasData = false;
        CollectedAtText = "Sin datos recopilados";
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
