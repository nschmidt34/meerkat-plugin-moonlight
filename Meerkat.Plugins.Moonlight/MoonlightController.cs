using System.ComponentModel;
using Meerkat.Plugins.Moonlight.Client;
using Meerkat.Plugins.Moonlight.Embedding;
using Meerkat.Plugins.Moonlight.Hosts;
using Meerkat.Plugins.Moonlight.Settings;

namespace Meerkat.Plugins.Moonlight;

/// <summary>Something to say about a host until the user has read it.</summary>
public sealed record HostNotice(string Text, bool IsError = false);

/// <summary>A stream this widget started and that still runs.</summary>
/// <param name="HostKey">The host it comes from.</param>
/// <param name="HostName">What that host is called.</param>
/// <param name="App">The app that is streamed.</param>
/// <param name="QuitsApp">Whether the app ends on the host together with the stream, as set for it.</param>
public sealed record ActiveStream(string HostKey, string HostName, string App, bool QuitsApp = false);

/// <summary>A pairing that waits for the PIN to be entered in Sunshine.</summary>
public sealed record Pairing(string HostKey, string HostName, string Pin, Uri PinPage);

/// <summary>What the widget does with hosts through Moonlight. To be used on the UI thread.</summary>
public sealed class MoonlightController(
    HostMonitor monitor,
    MoonlightClient client,
    MoonlightSettingsSource settings,
    StreamEmbedding embedding,
    TimeProvider timeProvider)
{
    /// <summary>What error 503 of a host means; Moonlight says it in a window of its own.</summary>
    internal const string OneStreamOnly = "A host allows one stream at a time: if Moonlight reported error 503, end the other stream first.";

    internal const string NotAllowed = "Moonlight was not asked about this host yet. Allow that on the Moonlight tab first.";

    private readonly Dictionary<string, HostNotice> _notices = [];
    private readonly HashSet<string> _checked = [];
    private readonly SemaphoreSlim _listing = new(1);
    private IRunningProgram? _pairingProgram;
    private IRunningProgram? _streamProgram;

    // One for as long as Meerkat runs: the view may still hold it when its stream has ended.
    private uint _holder;
    private bool _checking;

    /// <summary>How long Moonlight is given to end a stream before it is asked more firmly.</summary>
    public TimeSpan CloseGrace { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>How often a host is asked whether its app has ended, and for how long.</summary>
    public TimeSpan QuitPoll { get; set; } = TimeSpan.FromSeconds(2);

    public TimeSpan QuitPatience { get; set; } = TimeSpan.FromSeconds(60);

    public event EventHandler? Changed;

    public bool IsAvailable => client.IsAvailable;

    public ActiveStream? Stream { get; private set; }

    /// <summary>The picture of <see cref="Stream"/> where it was started for the tab; null otherwise.</summary>
    public StreamPicture? Picture { get; private set; }

    /// <summary>Whether the stream was told to end.</summary>
    public bool IsDisconnecting { get; private set; }

    public Pairing? Pairing { get; private set; }

    /// <summary>The host whose app is being ended.</summary>
    public string? Quitting { get; private set; }

    public HostNotice? NoticeFor(string hostKey) => _notices.GetValueOrDefault(hostKey);

    public void Dismiss(string hostKey)
    {
        if (_notices.Remove(hostKey))
        {
            OnChanged();
        }
    }

    /// <summary>Asks Moonlight for the apps of a host, which also tells whether it is paired.</summary>
    public async Task<AppList> LoadAppsAsync(string hostKey, CancellationToken cancellationToken)
    {
        await _listing.WaitAsync(cancellationToken);
        try
        {
            if (monitor.Find(hostKey) is not { Address: { } address, ServerId: { } server } host)
            {
                return AppList.Because(AppListOutcome.Unreachable, "The host does not answer.");
            }

            // Looked at only now: while waiting, the key may have come to stand for another address.
            if (host.NeedsConsent)
            {
                return AppList.Because(AppListOutcome.Failed, NotAllowed);
            }

            _checked.Add(server);
            var apps = await client.ListAsync(address, cancellationToken);
            if (apps.Outcome == AppListOutcome.Listed)
            {
                monitor.Record(server, paired: true, apps.Apps);
            }
            else if (apps.Outcome == AppListOutcome.NotPaired)
            {
                monitor.Record(server, paired: false, apps: null);
            }

            return apps;
        }
        finally
        {
            _listing.Release();
        }
    }

    /// <summary>The user allows Moonlight to be asked about the host as it was shown, which is then done.</summary>
    public async Task AllowAsync(HostEntry shown, CancellationToken cancellationToken)
    {
        if (shown.ServerId is not { } server)
        {
            return;
        }

        // Marked first, so that the automatic check does not ask a second time.
        var added = _checked.Add(server);
        if (!monitor.Allow(shown))
        {
            if (added)
            {
                _checked.Remove(server);
            }

            return;
        }

        var apps = await LoadAppsAsync(shown.Key, cancellationToken);
        if (apps.Outcome is AppListOutcome.Unreachable or AppListOutcome.Failed)
        {
            Say(shown.Key, new HostNotice($"Whether {shown.Name} is paired could not be checked. {apps.Problem}", true));
        }
    }

    /// <summary>
    /// Asks about each host that answers, was never asked about and needs no consent, one after the other. Left
    /// out while a stream or a pairing runs, so that no second Moonlight gets in its way.
    /// </summary>
    public async Task CheckPairingAsync(CancellationToken cancellationToken)
    {
        if (_checking || !client.IsAvailable)
        {
            return;
        }

        _checking = true;
        try
        {
            while (Stream is null && Pairing is null
                && monitor.Entries.FirstOrDefault(entry => entry is { IsOnline: true, Paired: null, NeedsConsent: false, ServerId: { } id } && !_checked.Contains(id)) is { } host)
            {
                await LoadAppsAsync(host.Key, cancellationToken);
            }
        }
        finally
        {
            _checking = false;
        }
    }

    /// <summary>Lets the next check ask again, such as after the user paired in Moonlight itself.</summary>
    public void ForgetChecks()
    {
        _checked.Clear();
        foreach (var entry in monitor.Entries.Where(entry => entry is { Paired: false, ServerId: not null }))
        {
            monitor.Recheck(entry.ServerId!);
        }
    }

    /// <summary>Whether a stream of the host started now would end its app together with itself.</summary>
    public bool QuitsApp(string hostKey) => EffectiveSettings(hostKey).QuitAfter == true;

    /// <summary>Starts a stream with the settings of the host. Null if Moonlight was started, else why not.</summary>
    /// <param name="inOwnWindow">
    /// Whether the picture stays out of the tab, whatever the settings say. It is a window then, not the whole
    /// screen, and on an X server one that can be moved into another.
    /// </param>
    public string? StartStream(string hostKey, string app, bool inOwnWindow = false)
    {
        if (Stream is { } running)
        {
            return $"A stream of {running.App} from {running.HostName} is running; end it first.";
        }

        if (monitor.Find(hostKey) is not { Address: { } address } host)
        {
            return "The host does not answer.";
        }

        if (host.NeedsConsent)
        {
            return NotAllowed;
        }

        if (!Names.IsAppName(app))
        {
            return "Moonlight cannot be given an app of this name.";
        }

        var effective = EffectiveSettings(hostKey);

        // In the tab where that is wanted and Meerkat runs on an X server; else in a window of Moonlight.
        var windows = !inOwnWindow && effective.ShowInTab != false ? embedding.Windows.Value : null;
        uint holder = 0;
        string? notInTab = null;
        List<uint> before = [];
        if (windows is not null)
        {
            try
            {
                holder = _holder != 0 && windows.Locate(_holder) is not null ? _holder : _holder = windows.CreateHolder();
                before = [.. windows.Clients()];
            }
            catch (InvalidOperationException exception)
            {
                notInTab = $"The picture cannot be shown in the tab: {exception.Message} The stream is in a window of its own.";
                windows = null;
            }
        }

        IRunningProgram program;
        try
        {
            program = client.Stream(
                address,
                app,
                effective,
                inTab: windows is not null || (inOwnWindow && embedding.Windows.Value is not null),
                windowed: inOwnWindow);
        }
        catch (Exception exception) when (exception is Win32Exception or IOException)
        {
            return $"Moonlight could not be started: {exception.Message}";
        }

        _notices.Remove(hostKey);
        if (notInTab is not null)
        {
            _notices[hostKey] = new HostNotice(notInTab, true);
        }

        IsDisconnecting = false;
        _streamProgram = program;
        Stream = new ActiveStream(hostKey, host.Name, app, effective.QuitAfter == true);
        if (windows is not null)
        {
            var finder = new StreamWindowFinder(windows, embedding.Processes, program.Id, before);
            Picture = new StreamPicture(windows, finder, holder, timeProvider, effective.AspectRatio());
            Picture.Changed += (_, _) => OnChanged();
        }

        OnChanged();
        _ = FollowStreamAsync(program, Stream);
        return null;
    }

    private StreamSettings EffectiveSettings(string hostKey)
    {
        var current = settings.Current;
        return current.Defaults.OverriddenBy(current.HostStreams.GetValueOrDefault(hostKey));
    }

    /// <summary>Looks after the picture; to be called several times a second while there is one.</summary>
    public void Tick() => Picture?.Tick();

    /// <summary>
    /// Ends the stream: Moonlight is asked to close its window, as its user would, and made to end if it does
    /// not. The app goes on on the host unless the stream was set to quit it.
    /// </summary>
    public void Disconnect()
    {
        if (Stream is null || _streamProgram is not { } program || IsDisconnecting)
        {
            return;
        }

        IsDisconnecting = true;
        var asked = Picture?.Close() == true;
        if (!asked)
        {
            program.Terminate();
        }

        OnChanged();
        _ = InsistAsync(program, asked);
    }

    private async Task InsistAsync(IRunningProgram program, bool onlyAsked)
    {
        if (onlyAsked)
        {
            await Task.WhenAny(program.Exited, Task.Delay(CloseGrace, timeProvider));
            if (program.Exited.IsCompleted)
            {
                return;
            }

            program.Terminate();
        }

        await Task.WhenAny(program.Exited, Task.Delay(CloseGrace, timeProvider));
        if (!program.Exited.IsCompleted)
        {
            program.Kill();
        }
    }

    public async Task PairAsync(string hostKey, CancellationToken cancellationToken)
    {
        if (Pairing is not null || monitor.Find(hostKey) is not { Address: { } address, ServerId: { } server, NeedsConsent: false } host)
        {
            return;
        }

        var pin = MoonlightClient.NewPin();
        IRunningProgram program;
        try
        {
            program = client.Pair(address, pin);
        }
        catch (Exception exception) when (exception is Win32Exception or IOException)
        {
            Say(hostKey, new HostNotice($"Moonlight could not be started: {exception.Message}", true));
            return;
        }

        var pairing = new Pairing(hostKey, host.Name, pin, address.PinPage);
        _notices.Remove(hostKey);
        Pairing = pairing;
        _pairingProgram = program;
        OnChanged();
        await program.Exited;
        if (Pairing != pairing)
        {
            return;
        }

        // Moonlight ends the same way however the pairing went, so it is asked what came of it.
        AppList apps;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            apps = await LoadAppsAsync(hostKey, cancellationToken);
        }
        finally
        {
            // Also when the widget was switched off meanwhile: nothing is waited for any more.
            Pairing = null;
            _pairingProgram = null;
        }

        Say(hostKey, apps.Outcome switch
        {
            AppListOutcome.Listed => new HostNotice($"Paired with {host.Name}."),
            AppListOutcome.NotPaired => new HostNotice($"{host.Name} is not paired. Try again and enter the new PIN in Sunshine.", true),
            _ => new HostNotice($"Whether {host.Name} is paired could not be checked. {apps.Problem}", true),
        });
    }

    public void CancelPairing()
    {
        if (Pairing is not { } pairing)
        {
            return;
        }

        Pairing = null;
        _pairingProgram?.Kill();
        _pairingProgram = null;
        Say(pairing.HostKey, new HostNotice("Pairing cancelled."));
    }

    /// <summary>Ends the app that runs on the host. The caller has asked the user.</summary>
    public async Task QuitAsync(string hostKey, CancellationToken cancellationToken)
    {
        if (Quitting is not null || monitor.Find(hostKey) is not { Address: { } address, IsBusy: true } host)
        {
            return;
        }

        var app = host.RunningApp ?? "The app";

        IRunningProgram program;
        try
        {
            program = client.Quit(address);
        }
        catch (Exception exception) when (exception is Win32Exception or IOException)
        {
            Say(hostKey, new HostNotice($"Moonlight could not be started: {exception.Message}", true));
            return;
        }

        _notices.Remove(hostKey);
        Quitting = hostKey;
        OnChanged();
        try
        {
            // The host tells whether the app has ended; Moonlight shows what went wrong in a window of its own.
            var deadline = timeProvider.GetUtcNow() + QuitPatience;
            var askedAfterExit = 0;
            var ended = false;
            while (!ended && askedAfterExit < 3 && timeProvider.GetUtcNow() < deadline)
            {
                await Task.WhenAny(program.Exited, Task.Delay(QuitPoll, timeProvider, cancellationToken));
                cancellationToken.ThrowIfCancellationRequested();
                if (program.Exited.IsCompleted)
                {
                    askedAfterExit++;
                    await Task.Delay(QuitPoll / 2, timeProvider, cancellationToken);
                }

                ended = await monitor.AskAsync(address, cancellationToken) is { RunningAppId: 0 };
            }

            await monitor.RefreshAsync(discover: false, cancellationToken);
            Say(hostKey, ended
                ? new HostNotice($"{app} on {host.Name} was ended.")
                : new HostNotice($"{app} still runs on {host.Name}. If Moonlight shows a window, it says why.", true));
        }
        finally
        {
            Quitting = null;
            OnChanged();
        }
    }

    private async Task FollowStreamAsync(IRunningProgram program, ActiveStream stream)
    {
        var code = await program.Exited;
        if (Stream != stream)
        {
            return;
        }

        var picture = Picture;
        var wasAskedTo = IsDisconnecting;
        Stream = null;
        Picture = null;
        IsDisconnecting = false;
        _streamProgram = null;

        // Should something of Moonlight's outlive the process that was started, it does so in its own window.
        var neverShown = picture is { HasAppeared: false, State: not PictureState.Outside };
        picture?.Release();
        if (!wasAskedTo && neverShown)
        {
            _notices[stream.HostKey] = new HostNotice(
                $"Moonlight ended with code {code} without showing a picture of {stream.App}. {OneStreamOnly}", true);
        }
        else if (!wasAskedTo && code != 0)
        {
            _notices[stream.HostKey] = new HostNotice($"Moonlight ended with code {code} while streaming {stream.App}. {OneStreamOnly}", true);
        }

        OnChanged();
    }

    /// <summary>Puts something on the card of a host until the user has read it.</summary>
    public void Say(string hostKey, HostNotice notice)
    {
        _notices[hostKey] = notice;
        OnChanged();
    }

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
