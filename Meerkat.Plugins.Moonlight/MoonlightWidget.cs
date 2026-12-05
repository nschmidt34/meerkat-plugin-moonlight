using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Media;
using Meerkat.Abstractions;
using Meerkat.Plugins.Moonlight.Client;
using Meerkat.Plugins.Moonlight.Embedding;
using Meerkat.Plugins.Moonlight.Hosts;
using Meerkat.Plugins.Moonlight.Network;
using Meerkat.Plugins.Moonlight.Settings;
using Meerkat.Plugins.Moonlight.ViewModels;
using Meerkat.Plugins.Moonlight.Views;
using Meerkat.Ssh;

namespace Meerkat.Plugins.Moonlight;

/// <summary>What the widget reaches outside of Meerkat with; tests put their own in its place.</summary>
internal sealed record MoonlightEnvironment(
    IProgramRunner Programs,
    Func<string?, string?> FindMoonlight,
    ISunshineProbe Probe,
    IHostDiscovery Discovery,
    INeighborTable Neighbors,
    IAddressResolver Resolver,
    StreamEmbedding Embedding,
    TimeProvider TimeProvider)
{
    /// <summary>Whether this is the system the widget is written for.</summary>
    public bool IsLinux { get; init; } = OperatingSystem.IsLinux();

    public static MoonlightEnvironment OfThisComputer()
    {
        var programs = new ProgramRunner();
        return new MoonlightEnvironment(
            programs,
            configured => MoonlightLocator.Find(configured),
            new SunshineProbe(),
            new MdnsDiscovery(),
            new NeighborTable(),
            new AddressResolver(programs),
            StreamEmbedding.OfThisComputer(),
            TimeProvider.System);
    }
}

/// <summary>
/// Streams from Sunshine hosts in the local network with the Moonlight client of this computer: finds them,
/// pairs, lists and starts their apps. It offers "Stream" for the shared machines that are hosts.
/// </summary>
public sealed class MoonlightWidget : IOverlayWidget
{
    public const string WidgetId = "moonlight";
    private const string NeedsLinux = "Moonlight works on Linux only: it finds the client, reads neighbours and holds the picture the way Linux does. It does nothing here.";

    private readonly HostMonitor _monitor;
    private readonly MoonlightController _controller;
    private readonly MoonlightWidgetViewModel _viewModel;
    private readonly MoonlightSettingsPage _settingsPage;
    private readonly IOverlayCommands _commands;
    private readonly List<IDisposable> _endOfProcess = [];
    private readonly bool _isLinux;
    private bool _isRunning;
    private Control? _view;
    private MoonlightHeaderView? _headerView;

    /// <summary>Meerkat creates the widget of a plugin with the services it offers; the rest is built here.</summary>
    public MoonlightWidget(IWidgetSettingsStore settingsStore, IOverlayState overlayState, IOverlayCommands overlayCommands, MachineRegistry machines)
        : this(settingsStore, overlayState, overlayCommands, machines, MoonlightEnvironment.OfThisComputer())
    {
    }

    internal MoonlightWidget(
        IWidgetSettingsStore settingsStore,
        IOverlayState overlayState,
        IOverlayCommands overlayCommands,
        MachineRegistry machines,
        MoonlightEnvironment environment)
    {
        _isLinux = environment.IsLinux;
        var settings = new MoonlightSettingsSource(settingsStore);
        var client = new MoonlightClient(environment.Programs, () => environment.FindMoonlight(settings.Current.ProgramPath));
        _monitor = new HostMonitor(settings, machines, environment.Probe, environment.Discovery, environment.Neighbors, environment.Resolver);
        _controller = new MoonlightController(_monitor, client, settings, environment.Embedding, environment.TimeProvider);
        _commands = overlayCommands;
        _viewModel = new MoonlightWidgetViewModel(settings, machines, _monitor, _controller, overlayState, overlayCommands, environment.TimeProvider);
        _settingsPage = new MoonlightSettingsPage(
            settings,
            machines,
            _monitor,
            overlayCommands,
            () => environment.FindMoonlight(settings.Current.ProgramPath),
            () => environment.Embedding.Windows.Value is not null);
    }

    public event EventHandler? StatusChanged
    {
        add => _viewModel.StatusChanged += value;
        remove => _viewModel.StatusChanged -= value;
    }

    public string Id => WidgetId;

    public string Title => "Moonlight";

    public string Icon => "";

    public Control View => _view ??= _isLinux
        ? new MoonlightWidgetView { DataContext = _viewModel }
        : new TextBlock { Text = NeedsLinux, TextWrapping = TextWrapping.Wrap };

    public Control HeaderView => _headerView ??= new MoonlightHeaderView { DataContext = _viewModel };

    Control? IOverlayWidget.HeaderView => _isLinux ? HeaderView : null;

    public IWidgetSettingsPage SettingsPage => _settingsPage;

    IWidgetSettingsPage? IOverlayWidget.SettingsPage => _isLinux ? SettingsPage : null;

    /// <summary>Only a running stream is worth a place in the status bar; hosts that are off are nothing to report.</summary>
    public WidgetStatus? Status => _isLinux ? _viewModel.Status : new WidgetStatus("Moonlight", "needs Linux", WidgetSeverity.Warning);

    internal MoonlightWidgetViewModel ViewModel => _viewModel;

    internal MoonlightController Controller => _controller;

    internal HostMonitor Monitor => _monitor;

    public IReadOnlyList<WidgetMachineAction> GetMachineActions(WidgetMachine machine) =>
        _isRunning ? MoonlightMachineActions.For(machine, _monitor, _controller, _commands) : [];

    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Elsewhere the widget stays off: no host is looked for and nothing is offered for a machine.
        if (!_isLinux)
        {
            return Task.CompletedTask;
        }

        _isRunning = true;
        _viewModel.Start();
        WatchForTheEnd();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _isRunning = false;

        // First of all, and before this returns: Meerkat closes the panel next, and with it all it holds.
        _controller.Picture?.PopOut();
        _endOfProcess.ForEach(registration => registration.Dispose());
        _endOfProcess.Clear();
        return _viewModel.StopAsync();
    }

    // Meerkat that is told to end by a signal does not stop its widgets; the picture is let go all the same.
    private void WatchForTheEnd()
    {
        if (_endOfProcess.Count > 0 || !OperatingSystem.IsLinux())
        {
            return;
        }

        foreach (var signal in new[] { PosixSignal.SIGTERM, PosixSignal.SIGINT, PosixSignal.SIGHUP, PosixSignal.SIGQUIT })
        {
            _endOfProcess.Add(PosixSignalRegistration.Create(signal, _ => _controller.Picture?.Release()));
        }
    }
}
