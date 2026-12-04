using CommunityToolkit.Mvvm.ComponentModel;
using PCHealth.Core.Models.Fleet;

namespace PCHealth.ViewModels;

public sealed partial class MachineListItemViewModel : ObservableObject
{
    public MachineListItemViewModel(MachineTarget target)
    {
        Target = target ?? throw new ArgumentNullException(nameof(target));
    }

    public MachineTarget Target { get; private set; }

    public Guid Id => Target.Id;
    public string Hostname => Target.Hostname;
    public string DisplayName => Target.DisplayName;
    public int AgentPort => Target.AgentPort;
    public string GroupLabel => string.IsNullOrWhiteSpace(Target.Group) ? "Sin grupo" : Target.Group!;
    public string? Notes => Target.Notes;

    [ObservableProperty]
    private bool _isSelectedForBatch;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(StatusGlyph))]
    [NotifyPropertyChangedFor(nameof(AgentVersionDisplay))]
    [NotifyPropertyChangedFor(nameof(AutomationSummary))]
    private AgentReachability _reachability = AgentReachability.Unknown;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AgentVersionDisplay))]
    [NotifyPropertyChangedFor(nameof(AutomationSummary))]
    private string? _agentVersion;

    [ObservableProperty]
    private string? _osVersion;

    [ObservableProperty]
    private long? _latencyMs;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutomationSummary))]
    private string? _lastError;

    [ObservableProperty]
    private DateTimeOffset? _lastCheckedUtc;

    public string StatusText => Reachability switch
    {
        AgentReachability.Online => LatencyMs.HasValue ? $"En línea ({LatencyMs} ms)" : "En línea",
        AgentReachability.Offline => "Sin conexión",
        AgentReachability.Unauthorized => "Sin autorización",
        AgentReachability.Error => "Error de agente",
        _ => "Sin comprobar"
    };

    public string StatusGlyph => Reachability switch
    {
        AgentReachability.Online => "\uE73E",       // CheckMark
        AgentReachability.Offline => "\uE711",      // Cancel / Offline
        AgentReachability.Unauthorized => "\uE72E", // Lock
        AgentReachability.Error => "\uE783",        // ErrorBadge
        _ => "\uE9CE"                               // Unknown / Help
    };

    public string AgentVersionDisplay => string.IsNullOrWhiteSpace(AgentVersion) ? "—" : $"v{AgentVersion}";

    public string AutomationSummary =>
        $"{DisplayName} ({Hostname}), grupo {GroupLabel}, estado: {StatusText}" +
        (string.IsNullOrWhiteSpace(LastError) ? string.Empty : $". Detalle: {LastError}");

    public void UpdateTarget(MachineTarget updated)
    {
        Target = updated ?? throw new ArgumentNullException(nameof(updated));
        OnPropertyChanged(nameof(Hostname));
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(AgentPort));
        OnPropertyChanged(nameof(GroupLabel));
        OnPropertyChanged(nameof(Notes));
        OnPropertyChanged(nameof(AutomationSummary));
    }

    public void ApplyHealthStatus(MachineHealthStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        Reachability = status.Reachability;
        AgentVersion = status.AgentVersion;
        OsVersion = status.OsVersion;
        LatencyMs = status.LatencyMs;
        LastError = status.ErrorMessage;
        LastCheckedUtc = status.CheckedAtUtc;
    }
}
