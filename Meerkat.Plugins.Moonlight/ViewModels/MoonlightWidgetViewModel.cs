using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Meerkat.Abstractions;
using Meerkat.Plugins.Moonlight.Client;
using Meerkat.Plugins.Moonlight.Hosts;
using Meerkat.Plugins.Moonlight.Settings;
using Meerkat.Ssh;

namespace Meerkat.Plugins.Moonlight.ViewModels;

/// <summary>The tab of the widget, and the pace at which hosts are asked.</summary>
public sealed partial class MoonlightWidgetViewModel : ObservableObject
{
    // While the tab is looked at, what it shows should be right; otherwise it only matters now and then.
    private static readonly (TimeSpan Ask, TimeSpan Discover) Watched = (TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(30));
    private static readonly (TimeSpan Ask, TimeSpan Discover) Unwatched = (TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(150));

    private readonly MoonlightSettingsSource _settings;
    private readonly MachineRegistry _machines;
    private readonly HostMonitor _monitor;
    private readonly MoonlightController _controller;
    private readonly IOverlayState _overlayState;
    private readonly IOverlayCommands _commands;
    private readonly TimeProvider _timeProvider;
    private DispatcherTimer? _timer;
    private DispatcherTimer? _pictureTimer;
    private CancellationTokenSource? _cancellation;
    private DateTimeOffset _asked;
    private DateTimeOffset _discovered;
    private bool _isRefreshing;
    private bool _refreshAgain;
    private bool _discoverAgain;
    private bool _isAttached;
    private bool _wasWatched;
    private int _changes;
    private string _announced = string.Empty;

    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    private bool _isEmpty;

    [ObservableProperty]
    private bool _isSearching = true;

    [ObservableProperty]
    private bool _isMoonlightMissing;

    public MoonlightWidgetViewModel(
        MoonlightSettingsSource settings,
        MachineRegistry machines,
        HostMonitor monitor,
        MoonlightController controller,
        IOverlayState overlayState,
        IOverlayCommands commands,
        TimeProvider timeProvider)
    {
        _settings = settings;
        _machines = machines;
        _monitor = monitor;
        _controller = controller;
        _overlayState = overlayState;
        _commands = commands;
        _timeProvider = timeProvider;
        Picture = new PictureViewModel(controller);
    }

    /// <summary>The running stream, where its picture is shown in the tab.</summary>
    public PictureViewModel Picture { get; }

    /// <summary>Raised when the status or what is offered for machines changed.</summary>
    public event EventHandler? StatusChanged;

    public ObservableCollection<HostViewModel> Hosts { get; } = [];

    public WidgetStatus? Status => _controller.Stream is { } stream
        ? new WidgetStatus("Stream", Names.Shown(stream.App, 24), WidgetSeverity.Ok)
        : null;

    private bool IsWatched => _isAttached && _overlayState.IsVisible && _overlayState.IsPanelOpen;

    public void Start()
    {
        if (_cancellation is not null)
        {
            return;
        }

        _cancellation = new CancellationTokenSource();
        _settings.Changed += OnSettingsChanged;
        _machines.Changed += OnSettingsChanged;
        _monitor.Changed += OnChanged;
        _controller.Changed += OnChanged;
        _overlayState.Changed += OnOverlayChanged;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        _pictureTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _pictureTimer.Tick += (_, _) => _controller.Tick();
        Show();
        _ = RefreshAsync(discover: true);
    }

    public Task StopAsync()
    {
        if (_cancellation is null)
        {
            return Task.CompletedTask;
        }

        _settings.Changed -= OnSettingsChanged;
        _machines.Changed -= OnSettingsChanged;
        _monitor.Changed -= OnChanged;
        _controller.Changed -= OnChanged;
        _overlayState.Changed -= OnOverlayChanged;
        _timer?.Stop();
        _timer = null;
        _pictureTimer?.Stop();
        _pictureTimer = null;

        // A stream and a pairing window have a life of their own and are left alone.
        _cancellation.Cancel();
        _cancellation = null;
        return Task.CompletedTask;
    }

    /// <summary>Told by the view whether it is on the screen.</summary>
    public void SetAttached(bool isAttached)
    {
        _isAttached = isAttached;
        OnOverlayChanged(this, EventArgs.Empty);
    }

    /// <summary>Asks the hosts if it is time to.</summary>
    public void Tick()
    {
        var pace = IsWatched ? Watched : Unwatched;
        var now = _timeProvider.GetUtcNow();
        if (now - _asked >= pace.Ask)
        {
            _ = RefreshAsync(now - _discovered >= pace.Discover);
        }
    }

    public async Task RefreshAsync(bool discover)
    {
        if (_cancellation is not { } cancellation)
        {
            return;
        }

        if (_isRefreshing)
        {
            _refreshAgain = true;
            _discoverAgain |= discover;
            return;
        }

        _isRefreshing = true;
        try
        {
            do
            {
                _refreshAgain = false;
                discover |= _discoverAgain;
                _discoverAgain = false;
                _asked = _timeProvider.GetUtcNow();
                if (discover)
                {
                    _discovered = _asked;
                }

                await _monitor.RefreshAsync(discover, cancellation.Token);
                discover = false;
                Show();
                if (IsWatched)
                {
                    // Moonlight takes its time; the hosts are asked on while it does.
                    _ = CheckPairingAsync(cancellation.Token);
                }
            }
            while (_refreshAgain);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // The widget was stopped.
        }
        catch (Exception exception)
        {
            // Nothing that runs by itself may take Meerkat down; the header says that looking failed.
            Summary = $"Looking for hosts failed: {exception.Message}";
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private async Task CheckPairingAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _controller.CheckPairingAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Summary = $"Checking the pairing failed: {exception.Message}";
        }
    }

    // Settings change with every letter typed; the hosts are asked once the typing has stopped.
    private async Task RefreshSoonAsync()
    {
        var change = ++_changes;
        await Task.Delay(TimeSpan.FromMilliseconds(800), _timeProvider);
        if (change == _changes)
        {
            await RefreshAsync(discover: false);
        }
    }

    [RelayCommand]
    private Task Refresh()
    {
        _monitor.ForgetNames();
        _controller.ForgetChecks();
        return RefreshAsync(discover: true);
    }

    [RelayCommand]
    private void OpenSettings() => _commands.OpenSettings();

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ToggleApps(HostViewModel host)
    {
        host.IsAppsOpen = !host.IsAppsOpen;
        if (!host.IsAppsOpen || _cancellation is not { } cancellation)
        {
            return;
        }

        host.IsLoadingApps = true;
        host.AppsProblem = null;
        try
        {
            var apps = await _controller.LoadAppsAsync(host.Key, cancellation.Token);
            host.AppsProblem = apps.Outcome != AppListOutcome.Listed ? apps.Problem : apps.Apps.Count == 0 ? "The host offers no apps." : null;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        finally
        {
            host.IsLoadingApps = false;
            Show();
        }
    }

    [RelayCommand]
    private void Stream(AppViewModel app)
    {
        if (_controller.StartStream(app.Host.Key, app.Name) is { } problem)
        {
            _controller.Say(app.Host.Key, new HostNotice(problem, true));
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task Pair(HostViewModel host)
    {
        if (_cancellation is { } cancellation)
        {
            try
            {
                await _controller.PairAsync(host.Key, cancellation.Token);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
            }
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task Allow(HostViewModel host)
    {
        if (host.Entry is { } shown && _cancellation is { } cancellation)
        {
            try
            {
                await _controller.AllowAsync(shown, cancellation.Token);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
            }
        }
    }

    [RelayCommand]
    private void CancelPairing() => _controller.CancelPairing();

    [RelayCommand]
    private void OpenPinPage(HostViewModel host)
    {
        if (host.PinPage is { } page)
        {
            _commands.OpenUrl(page);
        }
    }

    [RelayCommand]
    private void AskQuit(HostViewModel host)
    {
        if (host.Entry is { IsBusy: true } entry)
        {
            host.QuitAppId = entry.RunningAppId;
            host.QuitQuestion = $"Quit {entry.RunningApp ?? "the running app"} on {entry.Name}?";
            host.IsAskingQuit = true;
        }
    }

    [RelayCommand]
    private void CancelQuit(HostViewModel host) => host.IsAskingQuit = false;

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ConfirmQuit(HostViewModel host)
    {
        // The question named one app; if another runs by now, it was not asked about.
        if (!host.IsAskingQuit || host.Entry?.RunningAppId != host.QuitAppId || _cancellation is not { } cancellation)
        {
            host.IsAskingQuit = false;
            return;
        }

        host.IsAskingQuit = false;
        try
        {
            await _controller.QuitAsync(host.Key, cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
    }

    [RelayCommand]
    private void Forget(HostViewModel host) => _monitor.Forget(host.Key);

    [RelayCommand]
    private void Dismiss(HostViewModel host) => _controller.Dismiss(host.Key);

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        _monitor.ReadSettingsAgain();
        Show();
        _ = RefreshSoonAsync();
    }

    private void OnChanged(object? sender, EventArgs e) => Show();

    private void OnOverlayChanged(object? sender, EventArgs e)
    {
        Picture.IsPanelOpen = _overlayState is { IsVisible: true, IsPanelOpen: true };
        var isWatched = IsWatched;
        if (isWatched && !_wasWatched)
        {
            _ = RefreshAsync(discover: true);
        }

        _wasWatched = isWatched;
    }

    // Brings the cards up to date, keeping those that are there, with what is open on them.
    private void Show()
    {
        IsMoonlightMissing = !_controller.IsAvailable;
        var entries = _monitor.Entries;
        foreach (var gone in Hosts.Where(host => entries.All(entry => entry.Key != host.Key)).ToList())
        {
            Hosts.Remove(gone);
        }

        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            var host = Hosts.FirstOrDefault(candidate => candidate.Key == entry.Key);
            if (host is null)
            {
                host = new HostViewModel(entry.Key);
                Hosts.Insert(Math.Min(index, Hosts.Count), host);
            }
            else if (Hosts.IndexOf(host) != index)
            {
                Hosts.Move(Hosts.IndexOf(host), Math.Min(index, Hosts.Count - 1));
            }

            Update(host, entry);
        }

        // The picture is looked after only while there is one.
        Picture.IsPanelOpen = _overlayState is { IsVisible: true, IsPanelOpen: true };
        Picture.Show();
        if (_pictureTimer is not null)
        {
            _pictureTimer.IsEnabled = _controller.Picture is not null;
        }

        IsSearching = !_monitor.HasLooked && Hosts.Count == 0;
        IsEmpty = _monitor.HasLooked && Hosts.Count == 0;
        Summary = !_monitor.HasLooked ? "looking for hosts …"
            : entries.Count == 0 ? "no host"
            : $"{entries.Count(entry => entry.IsOnline)} of {entries.Count} online";
        Announce();
    }

    private void Update(HostViewModel host, HostEntry entry)
    {
        host.Entry = entry;
        host.Name = entry.Name;
        host.AddressText = entry.AddressText;
        host.IsOnline = entry.IsOnline;
        var usable = _controller.IsAvailable && entry.IsOnline;
        var pairing = _controller.Pairing is { } current && current.HostKey == entry.Key ? current : null;
        host.IsPairing = pairing is not null;
        host.Pin = pairing?.Pin;
        host.PinPage = pairing?.PinPage;
        host.IsQuitting = _controller.Quitting == entry.Key;
        host.NeedsConsent = entry.NeedsConsent;
        host.CanAllow = usable && entry.NeedsConsent;
        host.CanShowApps = usable && entry.Paired != false && !entry.NeedsConsent;
        host.CanPair = usable && entry.Paired != true && !entry.NeedsConsent && _controller.Pairing is null;
        host.CanQuit = usable && entry is { Paired: true, IsBusy: true } && _controller.Quitting is null;
        host.QuitText = $"Quit {entry.RunningApp ?? "the running app"}";
        host.CanForget = entry.CanForget;
        host.HasButtons = host.CanAllow || host.CanPair || host.CanQuit || host.CanForget;
        host.IsAppsOpen &= host.CanShowApps;
        if (host.IsAskingQuit && (!host.CanQuit || entry.RunningAppId != host.QuitAppId))
        {
            host.IsAskingQuit = false;
        }

        host.StateText = !entry.IsOnline ? "Offline"
            : string.Join(" · ", new[]
            {
                "Online",
                entry.Paired switch { true => "paired", false => "not paired", _ => entry.NeedsConsent ? "Moonlight not asked yet" : "pairing not checked" },
                entry.IsBusy ? $"{entry.RunningApp ?? "an app"} is running" : null,
            }.OfType<string>());
        if (host.IsQuitting)
        {
            host.StateText = $"Ending {entry.RunningApp ?? "the app"} …";
        }

        host.StreamingText = _controller.Stream is { } stream && stream.HostKey == entry.Key
            ? _controller.Picture is { State: not Embedding.PictureState.Outside }
                ? $"Streaming {stream.App} in this tab."
                : $"Streaming {stream.App} to this computer. End it in Moonlight (Ctrl+Alt+Shift+Q)."
            : null;
        var notice = _controller.NoticeFor(entry.Key);
        host.Notice = notice?.Text;
        host.IsNoticeError = notice?.IsError == true;

        var canStream = usable && entry.Paired == true && _controller.Stream is null;
        var apps = entry.Apps.Select(app => new AppViewModel(host, app.Name, app.Id == entry.RunningAppId, canStream)).ToList();
        if (!host.Apps.SequenceEqual(apps))
        {
            host.Apps.Clear();
            apps.ForEach(host.Apps.Add);
        }
    }

    // The shell and the widgets that show machines ask again whenever told, so only real changes are told.
    private void Announce()
    {
        var offered = _monitor.Entries
            .Where(entry => entry is { MachineId: not null, IsOnline: true, Paired: not false, NeedsConsent: false })
            .Select(entry => entry.MachineId);
        var announced = $"{_controller.IsAvailable}|{Status?.Summary}|{string.Join(',', offered)}";
        if (announced != _announced)
        {
            _announced = announced;
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
