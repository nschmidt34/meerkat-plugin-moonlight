using System.Net;
using System.Text.Json;
using Meerkat.Abstractions;
using Meerkat.Plugins.Moonlight.Client;
using Meerkat.Plugins.Moonlight.Embedding;
using Meerkat.Plugins.Moonlight.Hosts;
using Meerkat.Plugins.Moonlight.Network;
using Meerkat.Plugins.Moonlight.Settings;
using Meerkat.Ssh;

namespace Meerkat.Plugins.Moonlight.Tests;

internal sealed class FakeOverlay : IOverlayState, IOverlayCommands
{
    public bool IsVisible { get; private set; } = true;

    public bool IsPanelOpen { get; private set; } = true;

    public string PanelHotkeyText => "Ctrl+Alt+M";

    public int SettingsOpened { get; private set; }

    public int MachinesOpened { get; private set; }

    public List<Uri> Urls { get; } = [];

    public List<string> Shown { get; } = [];

    public void ShowWidget(string widgetId) => Shown.Add(widgetId);

    public event EventHandler? Changed;

    public void Set(bool isVisible, bool isPanelOpen)
    {
        IsVisible = isVisible;
        IsPanelOpen = isPanelOpen;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void OpenSettings() => SettingsOpened++;

    public void OpenUrl(Uri url) => Urls.Add(url);

    public void OpenMachines() => MachinesOpened++;
}

/// <summary>Keeps settings as text, as Meerkat does, so that only what survives that comes back.</summary>
internal sealed class FakeStore : IWidgetSettingsStore, IWidgetSecretStore
{
    private readonly Dictionary<string, string> _settings = [];

    public event EventHandler? Reloaded;

    public int Saves { get; private set; }

    public List<string> SecretsUsed { get; } = [];

    public T Load<T>(string widgetId)
        where T : class, new() => _settings.TryGetValue(widgetId, out var json) ? JsonSerializer.Deserialize<T>(json)! : new T();

    public void Save<T>(string widgetId, T settings)
        where T : class
    {
        Saves++;
        _settings[widgetId] = JsonSerializer.Serialize(settings);
    }

    public MoonlightSettings Saved => Load<MoonlightSettings>(MoonlightWidget.WidgetId);

    public void EditFile(string widgetId, string json)
    {
        _settings[widgetId] = json;
        Reloaded?.Invoke(this, EventArgs.Empty);
    }

    public string? Read(string key)
    {
        SecretsUsed.Add(key);
        return null;
    }

    public void Write(string key, string secret) => SecretsUsed.Add(key);

    public void Delete(string key)
    {
    }
}

internal sealed class FakeProgram : IRunningProgram
{
    private readonly TaskCompletionSource<int> _exited = new();

    public required IReadOnlyList<string> Arguments { get; init; }

    public IReadOnlyDictionary<string, string?>? Environment { get; init; }

    public int Id { get; init; } = 4000;

    /// <summary>Whether it ends when asked to, as a program that is well does.</summary>
    public bool IgnoresTerminate { get; set; }

    public bool WasTerminated { get; private set; }

    public void Terminate()
    {
        WasTerminated = true;
        if (!IgnoresTerminate)
        {
            End(143);
        }
    }

    public Task<int> Exited => _exited.Task;

    public bool WasKilled { get; private set; }

    public void End(int code = 0) => _exited.TrySetResult(code);

    public void Kill()
    {
        WasKilled = true;
        End(137);
    }
}

/// <summary>Answers as Moonlight would. Nothing is ever run: what would be is written down.</summary>
internal sealed class FakeMoonlight : IProgramRunner
{
    public const string Header = "Name, ID, HDR Support, App Collection Game, Hidden, Direct Launch, Boxart URL\n";

    /// <summary>The apps of a paired host, as <c>list --csv</c> prints them.</summary>
    public const string Apps = Header
        + "\"Desktop\",881448767,false,false,false,false,\"file:/tmp/a.png\"\n"
        + "\"Steam Big Picture\",1093255277,true,false,false,false,\"file:/tmp/b.png\"\n";

    public const int SteamId = 1093255277;

    /// <summary>The hosts Moonlight is paired with, by the address it is given.</summary>
    public HashSet<string> Paired { get; } = [];

    public List<IReadOnlyList<string>> Listed { get; } = [];

    public List<FakeProgram> Started { get; } = [];

    public Task<ProgramResult> RunAsync(string program, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken, TimeSpan? quietAfterOutput = null, System.Text.Encoding? encoding = null)
    {
        Listed.Add(arguments);
        return Task.FromResult(Paired.Contains(arguments[1])
            ? new ProgramResult(0, Apps, string.Empty)
            : new ProgramResult(255, string.Empty, $"Computer {arguments[1]} has not been paired. Please open Moonlight to pair before retrieving games list.\n"));
    }

    public IRunningProgram Start(string program, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string?>? environment = null)
    {
        var started = new FakeProgram { Arguments = arguments, Environment = environment, Id = 4000 + Started.Count };
        Started.Add(started);
        return started;
    }
}

/// <summary>The local network: which address answers as which installation of Sunshine.</summary>
internal sealed class FakeNetwork : ISunshineProbe, IHostDiscovery, INeighborTable, IAddressResolver
{
    public Dictionary<string, ServerInfo> Answers { get; } = [];

    public List<DiscoveredHost> Announced { get; } = [];

    public Dictionary<string, string> Names { get; } = [];

    public Dictionary<string, string> Hardware { get; } = [];

    public Dictionary<string, string> SshAliases { get; } = [];

    public List<string> Asked { get; } = [];

    public int Discoveries { get; private set; }

    /// <summary>A host that is on, announces itself and has a hardware address.</summary>
    public void Up(string address, string id, string name, string? hardware = null, int running = 0, bool announces = true)
    {
        Answers[address] = new ServerInfo(id, name, running);
        if (hardware is not null)
        {
            Hardware[address] = hardware;
        }

        if (announces)
        {
            Announced.Add(new DiscoveredHost(name, HostAddress.TryParse(address)!));
        }
    }

    public void Down(string address)
    {
        Answers.Remove(address);
        Announced.RemoveAll(host => host.Address.Text == address);
    }

    public Task<ServerInfo?> AskAsync(HostAddress address, CancellationToken cancellationToken)
    {
        Asked.Add(address.Text);
        return Task.FromResult(Answers.GetValueOrDefault(address.Text));
    }

    public Task<IReadOnlyList<DiscoveredHost>> DiscoverAsync(CancellationToken cancellationToken)
    {
        Discoveries++;
        return Task.FromResult<IReadOnlyList<DiscoveredHost>>([.. Announced]);
    }

    public IReadOnlyDictionary<IPAddress, string> Read() => Hardware.ToDictionary(pair => IPAddress.Parse(pair.Key), pair => pair.Value);

    public Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<IPAddress>>(
            IPAddress.TryParse(host, out var address) ? [address]
            : Names.TryGetValue(host, out var ip) ? [IPAddress.Parse(ip)]
            : []);

    public int AliasesAsked { get; private set; }

    public Task<string?> SshHostNameAsync(string alias, CancellationToken cancellationToken)
    {
        AliasesAsked++;
        return Task.FromResult(SshAliases.GetValueOrDefault(alias));
    }
}

/// <summary>The widget with everything outside of Meerkat replaced.</summary>
internal sealed class Setup
{
    public Setup(params SshMachine[] machines)
    {
        Machines = new MachineRegistry(Store, Store);
        foreach (var machine in machines)
        {
            Machines.Save(machine);
        }
    }

    public FakeStore Store { get; } = new();

    public FakeOverlay Overlay { get; } = new();

    public FakeMoonlight Moonlight { get; } = new();

    public FakeNetwork Network { get; } = new();

    public MachineRegistry Machines { get; }

    public string? Program { get; set; } = "/usr/bin/moonlight";

    /// <summary>The X server; null, as unless a test says otherwise, where there is none.</summary>
    public FakeWindows? Windows { get; set; }

    public FakeProcesses Processes { get; } = new();

    /// <summary>What puts a picture into the tab; the fake X server and processes unless a test brings the real ones.</summary>
    public StreamEmbedding? Embedding { get; set; }

    public ManualTime? Time { get; set; }

    /// <summary>Ticks a machine as a host in the settings, which names its address.</summary>
    public void Tick(string machineId) => Prepare(settings => settings.Machines.Add(new MachineHost { MachineId = machineId, IsHost = true }));

    /// <summary>The user allowed this installation at this address before.</summary>
    public void Allowed(string serverId, string address, string? hardware = null) => Prepare(settings =>
        settings.Allowed.Add(new AllowedHost { ServerId = serverId, Address = address, HardwareAddress = hardware }));

    // As the settings are before the widget starts. A file that changed would make Meerkat read its machines
    // anew, which looks into the secret store; the tests assert that nothing of the widget does.
    private void Prepare(Action<MoonlightSettings> change)
    {
        var settings = Store.Saved;
        change(settings);
        Store.Save(MoonlightWidget.WidgetId, settings);
    }

    public void Settings(Action<MoonlightSettings> change)
    {
        var settings = Store.Saved;
        change(settings);
        Store.EditFile(MoonlightWidget.WidgetId, JsonSerializer.Serialize(settings));
    }

    public MoonlightWidget Create() => new(
        Store,
        Overlay,
        Overlay,
        Machines,
        new MoonlightEnvironment(
            Moonlight,
            _ => Program,
            Network,
            Network,
            Network,
            Network,
            Embedding ?? new StreamEmbedding(new Lazy<IWindowServer?>(() => Windows), Processes),
            Time ?? TimeProvider.System));

    /// <summary>A widget that has been started and has looked at the network.</summary>
    public async Task<MoonlightWidget> StartAsync()
    {
        var widget = Create();
        await widget.StartAsync(CancellationToken.None);
        await Headless.Until(() => widget.Monitor.HasLooked, "the first look");
        return widget;
    }

    public static SshMachine Machine(string id, string address) => new() { Id = id, Name = id, Address = address };
}
