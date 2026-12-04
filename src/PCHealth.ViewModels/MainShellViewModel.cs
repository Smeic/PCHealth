using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Fleet;

namespace PCHealth.ViewModels;

public sealed partial class MainShellViewModel : ObservableObject
{
    private readonly IMachineInventoryStore _inventoryStore;
    private readonly IAgentConnectionService _connectionService;

    public MainShellViewModel(
        IMachineInventoryStore inventoryStore,
        IAgentConnectionService connectionService)
    {
        _inventoryStore = inventoryStore ?? throw new ArgumentNullException(nameof(inventoryStore));
        _connectionService = connectionService ?? throw new ArgumentNullException(nameof(connectionService));
    }

    public ObservableCollection<MachineTarget> Machines { get; } = new();

    [ObservableProperty]
    private NavigationSection _selectedSection = NavigationSection.Fleet;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveMachine))]
    [NotifyPropertyChangedFor(nameof(ActiveMachineHeader))]
    private MachineTarget? _activeMachine;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveHealthText))]
    [NotifyPropertyChangedFor(nameof(ActiveHealthGlyph))]
    private MachineHealthStatus? _activeMachineHealth;

    [ObservableProperty]
    private bool _isCheckingActiveMachine;

    [ObservableProperty]
    private string _statusAnnouncement = string.Empty;

    public bool HasActiveMachine => ActiveMachine is not null;

    public string ActiveMachineHeader => ActiveMachine is null
        ? "Ningún equipo seleccionado"
        : $"{ActiveMachine.DisplayName} ({ActiveMachine.Hostname}:{ActiveMachine.AgentPort})";

    public string ActiveHealthText => ActiveMachineHealth?.Reachability switch
    {
        AgentReachability.Online => ActiveMachineHealth.LatencyMs.HasValue
            ? $"Agente en línea ({ActiveMachineHealth.LatencyMs} ms)"
            : "Agente en línea",
        AgentReachability.Offline => "Agente sin conexión",
        AgentReachability.Unauthorized => "Sin permisos en el agente",
        AgentReachability.Error => "Error en el agente",
        _ => HasActiveMachine ? "Estado sin comprobar" : "Selecciona un equipo en Flota"
    };

    public string ActiveHealthGlyph => ActiveMachineHealth?.Reachability switch
    {
        AgentReachability.Online => "\uE73E",
        AgentReachability.Offline => "\uE711",
        AgentReachability.Unauthorized => "\uE72E",
        AgentReachability.Error => "\uE783",
        _ => "\uE9CE"
    };

    public event EventHandler<NavigationSection>? NavigationRequested;
    public event EventHandler<MachineTarget?>? ActiveMachineChanged;

    [RelayCommand]
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var all = await _inventoryStore.GetAllAsync(cancellationToken);
        SyncMachines(all);
    }

    public void SyncMachines(IReadOnlyList<MachineTarget> machines)
    {
        var currentActiveId = ActiveMachine?.Id;
        Machines.Clear();
        foreach (var machine in machines)
        {
            Machines.Add(machine);
        }

        if (currentActiveId.HasValue)
        {
            ActiveMachine = Machines.FirstOrDefault(m => m.Id == currentActiveId.Value) ?? Machines.FirstOrDefault();
        }
        else if (ActiveMachine is null && Machines.Count > 0)
        {
            ActiveMachine = Machines[0];
        }
    }

    public void NavigateTo(NavigationSection section)
    {
        if (SelectedSection != section)
        {
            SelectedSection = section;
        }

        NavigationRequested?.Invoke(this, section);
    }

    public void InspectMachine(MachineTarget target, NavigationSection destination = NavigationSection.Dashboard)
    {
        ArgumentNullException.ThrowIfNull(target);
        ActiveMachine = Machines.FirstOrDefault(m => m.Id == target.Id) ?? target;
        NavigateTo(destination);
    }

    [RelayCommand]
    public async Task CheckActiveMachineHealthAsync(CancellationToken cancellationToken = default)
    {
        if (ActiveMachine is null)
        {
            return;
        }

        IsCheckingActiveMachine = true;
        try
        {
            var status = await _connectionService.CheckHealthAsync(ActiveMachine, cancellationToken);
            ActiveMachineHealth = status;
            StatusAnnouncement = $"Equipo {ActiveMachine.DisplayName}: {ActiveHealthText}.";
        }
        catch (OperationCanceledException)
        {
            StatusAnnouncement = "Comprobación cancelada.";
        }
        finally
        {
            IsCheckingActiveMachine = false;
        }
    }

    partial void OnActiveMachineChanged(MachineTarget? value)
    {
        ActiveMachineHealth = null;
        ActiveMachineChanged?.Invoke(this, value);
        if (value is not null)
        {
            StatusAnnouncement = $"Equipo activo cambiado a {value.DisplayName} ({value.Hostname}).";
        }
    }
}
