using System.Globalization;
using PCHealth.Core.Models.SystemInfo;
using PCHealth.ViewModels.Formatting;

namespace PCHealth.ViewModels;

public sealed class DiskDriveItemViewModel
{
    public DiskDriveItemViewModel(DiskDriveInfo info)
    {
        Info = info ?? throw new ArgumentNullException(nameof(info));
    }

    public DiskDriveInfo Info { get; }

    public string Header => $"{Info.Name} ({Info.VolumeLabel})";
    public string FormatSummary => $"{Info.DriveFormat} · {Info.DriveType}";
    public double UsedPercentage => Info.UsedPercentage;
    public DiskAlertLevel AlertLevel => Info.AlertLevel;

    public string SpaceSummary =>
        $"{ByteSizeFormatter.FormatBytes(Info.FreeBytes)} libres de {ByteSizeFormatter.FormatBytes(Info.TotalBytes)} ({Info.UsedPercentage.ToString("N1", CultureInfo.CurrentCulture)} % usado)";

    public string AlertText => Info.AlertLevel switch
    {
        DiskAlertLevel.Critical => "Crítico: espacio casi agotado",
        DiskAlertLevel.Warning => "Advertencia: poco espacio libre",
        _ => "Estado normal"
    };

    public string AlertGlyph => Info.AlertLevel switch
    {
        DiskAlertLevel.Critical => "\uEA39", // ErrorBadge / Critical
        DiskAlertLevel.Warning => "\uE7BA",  // Warning
        _ => "\uE73E"                        // CheckMark
    };

    public bool IsWarningOrCritical => Info.AlertLevel != DiskAlertLevel.Normal;
    public bool IsWarningOnly => Info.AlertLevel == DiskAlertLevel.Warning;
    public bool IsCritical => Info.AlertLevel == DiskAlertLevel.Critical;

    public string AutomationDescription =>
        $"Disco {Header}, formato {Info.DriveFormat}: {Info.UsedPercentage.ToString("N1", CultureInfo.CurrentCulture)} por ciento usado, " +
        $"{ByteSizeFormatter.FormatBytes(Info.FreeBytes)} libres de {ByteSizeFormatter.FormatBytes(Info.TotalBytes)}. {AlertText}.";
}

public sealed class MemoryModuleItemViewModel
{
    public MemoryModuleItemViewModel(MemoryModuleInfo info)
    {
        Info = info ?? throw new ArgumentNullException(nameof(info));
    }

    public MemoryModuleInfo Info { get; }
    public string BankLabel => Info.BankLabel;
    public string Manufacturer => Info.Manufacturer;
    public string CapacityFormatted => ByteSizeFormatter.FormatBytes(Info.CapacityBytes);
    public string SpeedFormatted => Info.SpeedMhz > 0 ? $"{Info.SpeedMhz} MHz" : "Velocidad desconocida";
    public string MemoryType => Info.MemoryType;
    public string AutomationSummary => $"{BankLabel}: {CapacityFormatted} {MemoryType} a {SpeedFormatted}, fabricante {Manufacturer}.";
}

public sealed class GpuItemViewModel
{
    public GpuItemViewModel(GpuInfo info)
    {
        Info = info ?? throw new ArgumentNullException(nameof(info));
    }

    public GpuInfo Info { get; }
    public string Name => Info.Name;
    public string DriverVersion => Info.DriverVersion;
    public string VideoProcessor => Info.VideoProcessor;
    public string VramFormatted => Info.AdapterRamBytes > 0 ? ByteSizeFormatter.FormatBytes(Info.AdapterRamBytes) : "Memoria compartida / no reportada";
    public string AutomationSummary => $"GPU {Name}, VRAM {VramFormatted}, controlador versión {DriverVersion}.";
}
