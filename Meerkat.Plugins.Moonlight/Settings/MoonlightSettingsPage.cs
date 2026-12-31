using System.Collections.ObjectModel;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Meerkat.Abstractions;
using Meerkat.Plugins.Moonlight.Hosts;
using Meerkat.Plugins.Moonlight.Views;
using Meerkat.Ssh;

namespace Meerkat.Plugins.Moonlight.Settings;

#pragma warning disable CS0618 // Meerkat still shows such a page; moving to IOverlayWidget.Settings is open.
public sealed class MoonlightSettingsPage : IWidgetSettingsPage
#pragma warning restore CS0618
{
    private readonly MoonlightSettingsSource _source;
    private readonly MachineRegistry _machines;
    private readonly HostMonitor _monitor;
    private readonly IOverlayCommands _commands;
    private readonly Func<string?> _findMoonlight;
    private readonly Func<bool> _canShowInTab;
    private WeakReference<MoonlightSettingsPageViewModel>? _viewModel;

    public MoonlightSettingsPage(
        MoonlightSettingsSource source,
        MachineRegistry machines,
        HostMonitor monitor,
        IOverlayCommands commands,
        Func<string?> findMoonlight,
        Func<bool> canShowInTab)
    {
        _source = source;
        _machines = machines;
        _monitor = monitor;
        _commands = commands;
        _findMoonlight = findMoonlight;
        _canShowInTab = canShowInTab;

        // A machine entered or a host found while the settings are open is offered here right away.
        machines.Changed += (_, _) => Current?.ShowMachines();
        monitor.Changed += (_, _) => Current?.ShowHostStreams();
    }

    private MoonlightSettingsPageViewModel? Current => _viewModel?.TryGetTarget(out var viewModel) == true ? viewModel : null;

    public Control CreateView()
    {
        var viewModel = new MoonlightSettingsPageViewModel(_source, _machines, _monitor, _commands.OpenMachines, _findMoonlight, _canShowInTab());
        _viewModel = new WeakReference<MoonlightSettingsPageViewModel>(viewModel);
        return new MoonlightSettingsView { DataContext = viewModel };
    }
}

/// <summary>One of the shared machines and whether Sunshine runs there.</summary>
public sealed partial class MachineChoiceViewModel : ObservableObject
{
    [ObservableProperty]
    private bool _isHost;

    [ObservableProperty]
    private string _otherAddresses;

    [ObservableProperty]
    private bool _hasInvalidAddress;

    [ObservableProperty]
    private string? _hardwareAddress;

    public MachineChoiceViewModel(SshMachine machine, MachineHost? kept)
    {
        Id = machine.Id;
        Name = machine.DisplayName;
        Address = machine.Address.Trim();
        _isHost = kept?.IsHost == true;
        _otherAddresses = kept?.OtherAddresses ?? string.Empty;
        _hardwareAddress = kept?.HardwareAddress;
    }

    public string Id { get; }

    public string Name { get; }

    public string Address { get; }
}

public sealed partial class AddedHostViewModel(AddedHost host) : ObservableObject
{
    public string Id { get; } = host.Id;

    public string Name { get; } = string.IsNullOrWhiteSpace(host.Name) ? host.Addresses : host.Name;

    public string Addresses { get; } = host.Addresses;
}

/// <summary>The stream settings of one host, folded away until they are wanted.</summary>
public sealed partial class HostStreamViewModel(string key, string name, StreamSettingsViewModel stream) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OpenText))]
    private bool _isOpen;

    [ObservableProperty]
    private bool _hasOwn = !stream.ToSettings().IsEmpty();

    public string Key { get; } = key;

    public string Name { get; } = name;

    public StreamSettingsViewModel Stream { get; } = stream;

    public string OpenText => IsOpen ? "Close" : "Settings";

    [RelayCommand]
    private void Toggle() => IsOpen = !IsOpen;
}

public sealed partial class MoonlightSettingsPageViewModel : ObservableObject
{
    private readonly MoonlightSettingsSource _source;
    private readonly MachineRegistry _machines;
    private readonly HostMonitor _monitor;
    private readonly Action _openMachines;
    private readonly Func<string?> _findMoonlight;

    [ObservableProperty]
    private bool _hasMachines;

    [ObservableProperty]
    private bool _hasAdded;

    [ObservableProperty]
    private bool _hasHostStreams;

    [ObservableProperty]
    private string _newName = string.Empty;

    [ObservableProperty]
    private string _newAddress = string.Empty;

    [ObservableProperty]
    private string? _addProblem;

    [ObservableProperty]
    private string _programPath;

    [ObservableProperty]
    private string _programHint = string.Empty;

    public MoonlightSettingsPageViewModel(
        MoonlightSettingsSource source,
        MachineRegistry machines,
        HostMonitor monitor,
        Action openMachines,
        Func<string?> findMoonlight,
        bool canShowInTab)
    {
        PictureHint = canShowInTab
            ? "In the tab, Moonlight is started in a window on the X server and with the mouse where it points; the display mode is not used then."
            : "Meerkat does not run on an X server here, so the picture is always in a window of Moonlight.";
        _source = source;
        _machines = machines;
        _monitor = monitor;
        _openMachines = openMachines;
        _findMoonlight = findMoonlight;
        _programPath = source.Current.ProgramPath ?? string.Empty;
        Defaults = new StreamSettingsViewModel(source.Current.Defaults, "Moonlight's own", canShowInTab ? "In the tab" : "In a window of its own");
        Defaults.Changed += (_, _) => _source.Edit(settings => settings.Defaults = Defaults.ToSettings());
        ShowProgram();
        ShowMachines();
        ShowAdded();
        ShowHostStreams();
    }

    public StreamSettingsViewModel Defaults { get; }

    /// <summary>What there is to know about showing the picture in the tab here.</summary>
    public string PictureHint { get; }

    public ObservableCollection<MachineChoiceViewModel> Machines { get; } = [];

    public ObservableCollection<AddedHostViewModel> Added { get; } = [];

    public ObservableCollection<HostStreamViewModel> HostStreams { get; } = [];

    public void ShowMachines()
    {
        Machines.Clear();
        foreach (var machine in _machines.Machines)
        {
            var choice = new MachineChoiceViewModel(machine, _source.Current.Machines.FirstOrDefault(kept => kept.MachineId == machine.Id));
            choice.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(MachineChoiceViewModel.IsHost) or nameof(MachineChoiceViewModel.OtherAddresses))
                {
                    Keep(choice);
                }
            };
            Machines.Add(choice);
        }

        HasMachines = Machines.Count > 0;
    }

    // Keeps the entries that are there, so that one being edited is not closed when a host is found.
    public void ShowHostStreams()
    {
        var hosts = _monitor.Entries.Select(entry => (entry.Key, entry.Name)).ToList();
        foreach (var gone in HostStreams.Where(shown => hosts.All(host => host.Key != shown.Key)).ToList())
        {
            HostStreams.Remove(gone);
        }

        foreach (var (key, name) in hosts.Where(host => HostStreams.All(shown => shown.Key != host.Key)))
        {
            var stream = new StreamSettingsViewModel(_source.Current.HostStreams.GetValueOrDefault(key) ?? new(), "As above", "As above");
            var host = new HostStreamViewModel(key, name, stream);
            stream.Changed += (_, _) => Keep(host);
            HostStreams.Add(host);
        }

        HasHostStreams = HostStreams.Count > 0;
    }

    private void Keep(HostStreamViewModel host)
    {
        var own = host.Stream.ToSettings();
        host.HasOwn = !own.IsEmpty();
        _source.Edit(settings =>
        {
            if (own.IsEmpty())
            {
                settings.HostStreams.Remove(host.Key);
            }
            else
            {
                settings.HostStreams[host.Key] = own;
            }
        });
    }

    private void Keep(MachineChoiceViewModel choice)
    {
        var addresses = choice.OtherAddresses.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries);
        choice.HasInvalidAddress = addresses.Any(address => HostAddress.TryParse(address) is null);
        _source.Edit(settings =>
        {
            var kept = settings.Machines.FirstOrDefault(machine => machine.MachineId == choice.Id);
            if (kept is null)
            {
                settings.Machines.Add(kept = new MachineHost { MachineId = choice.Id });
            }

            kept.IsHost = choice.IsHost;
            kept.OtherAddresses = string.IsNullOrWhiteSpace(choice.OtherAddresses) ? null : choice.OtherAddresses.Trim();
        });
    }

    private void ShowAdded()
    {
        Added.Clear();
        foreach (var host in _source.Current.Hosts)
        {
            Added.Add(new AddedHostViewModel(host));
        }

        HasAdded = Added.Count > 0;
    }

    private void ShowProgram() => ProgramHint = _findMoonlight() is { } found
        ? $"Found: {found}"
        : string.IsNullOrWhiteSpace(ProgramPath) ? "Moonlight was not found." : "There is no program at this path. A full path is needed.";

    partial void OnProgramPathChanged(string value)
    {
        _source.Edit(settings => settings.ProgramPath = string.IsNullOrWhiteSpace(value) ? null : value.Trim());
        ShowProgram();
    }

    [RelayCommand]
    private void Add()
    {
        var addresses = NewAddress.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (addresses.Length == 0 || addresses.Any(address => HostAddress.TryParse(address) is null))
        {
            AddProblem = "Enter a host name or IP address, such as tower, 192.168.1.20 or 192.168.1.20:48089.";
            return;
        }

        AddProblem = null;
        _source.Edit(settings => settings.Hosts.Add(new AddedHost { Name = NewName.Trim(), Addresses = string.Join(", ", addresses) }));
        NewName = string.Empty;
        NewAddress = string.Empty;
        ShowAdded();
    }

    [RelayCommand]
    private void Remove(AddedHostViewModel host)
    {
        var key = "host:" + host.Id;
        _source.Edit(settings =>
        {
            settings.Hosts.RemoveAll(added => added.Id == host.Id);
            settings.Servers.RemoveAll(server => server.Host == key);
            settings.HostStreams.Remove(key);
        });
        ShowAdded();
    }

    [RelayCommand]
    private void ForgetHardwareAddress(MachineChoiceViewModel choice)
    {
        _source.Edit(settings =>
        {
            foreach (var kept in settings.Machines.Where(machine => machine.MachineId == choice.Id))
            {
                kept.HardwareAddress = null;
            }
        });
        choice.HardwareAddress = null;
    }

    [RelayCommand]
    private void OpenMachinesPage() => _openMachines();
}
