using System.Net;
using System.Text.Json;
using Meerkat.Plugins.Moonlight.Client;
using Meerkat.Plugins.Moonlight.Network;
using Meerkat.Plugins.Moonlight.Settings;
using Meerkat.Ssh;

namespace Meerkat.Plugins.Moonlight.Hosts;

/// <summary>
/// Keeps the list of hosts: those of the shared machines, those the user added and those that announce
/// themselves. A computer that runs another system for a while answers from another address as another
/// installation of Sunshine; the hardware address tells that it is still the same machine. To be used on
/// the UI thread.
/// </summary>
public sealed class HostMonitor(
    MoonlightSettingsSource settings,
    MachineRegistry machines,
    ISunshineProbe probe,
    IHostDiscovery discovery,
    INeighborTable neighbors,
    IAddressResolver resolver)
{
    private const int MaxAsked = 64;

    private readonly Dictionary<string, KnownServer> _seen = [];
    private IReadOnlyList<DiscoveredHost> _discovered = [];
    private IReadOnlyList<(HostAddress Address, ServerInfo Info)> _answers = [];
    private Dictionary<string, IReadOnlyList<IPAddress>> _resolved = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _sshNames = [];
    private readonly Dictionary<string, string?> _aliases = [];
    private IReadOnlyDictionary<IPAddress, string> _hardware = new Dictionary<IPAddress, string>();

    /// <summary>Raised when <see cref="Entries"/> changed.</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<HostEntry> Entries { get; private set; } = [];

    /// <summary>Whether the network was asked at least once.</summary>
    public bool HasLooked { get; private set; }

    public HostEntry? Find(string key) => Entries.FirstOrDefault(entry => entry.Key == key);

    public Task<ServerInfo?> AskAsync(HostAddress address, CancellationToken cancellationToken) => probe.AskAsync(address, cancellationToken);

    /// <summary>Asks every address that is known whether a host answers there.</summary>
    /// <param name="discover">Whether to ask the local network for hosts first.</param>
    public async Task RefreshAsync(bool discover, CancellationToken cancellationToken)
    {
        if (discover)
        {
            var found = await discovery.DiscoverAsync(cancellationToken);

            // An answer to the question can get lost, above all over Wi-Fi: a host that still answers stays.
            _discovered = [.. found.Concat(_discovered.Where(host => _answers.Any(answer => answer.Address == host.Address))).DistinctBy(host => host.Address)];
        }

        var resolved = new Dictionary<string, IReadOnlyList<IPAddress>>(StringComparer.OrdinalIgnoreCase);
        var sshNames = new Dictionary<string, string>();
        async Task<IReadOnlyList<IPAddress>> ResolveAsync(string host)
        {
            if (!resolved.TryGetValue(host, out var found))
            {
                found = resolved[host] = await resolver.ResolveAsync(host, cancellationToken);
            }

            return found;
        }

        // Where the shared machines are, also those nobody called a host: that is how one that announces
        // itself is recognised.
        // A copy: the user may change the list while a name is looked up.
        foreach (var machine in machines.Machines.ToList())
        {
            if (HostAddress.TryParse(machine.Address) is not { } address || (await ResolveAsync(address.Host)).Count > 0)
            {
                continue;
            }

            // Asking ssh starts a program, so each alias is asked about once.
            var alias = machine.Address.Trim();
            if (!_aliases.TryGetValue(alias, out var name))
            {
                name = _aliases[alias] = await resolver.SshHostNameAsync(alias, cancellationToken);
            }

            if (HostAddress.TryParse(name) is { } real && real.Host != address.Host)
            {
                sshNames[machine.Id] = real.Host;
                await ResolveAsync(real.Host);
            }
        }

        _sshNames = sshNames;
        _hardware = neighbors.Read();
        var candidates = Candidates();
        foreach (var candidate in candidates)
        {
            await ResolveAsync(candidate.Host);
        }

        var answers = await Task.WhenAll(candidates.Select(async candidate => (Address: candidate, Info: await probe.AskAsync(candidate, cancellationToken))));
        cancellationToken.ThrowIfCancellationRequested();

        _resolved = resolved;
        _answers = [.. answers.Where(answer => answer.Info is not null).Select(answer => (answer.Address, answer.Info!))];

        // Read again: talking to an address is what puts it into the table.
        _hardware = neighbors.Read();
        LearnHardwareAddresses();
        HasLooked = true;
        Recompose();
    }

    /// <summary>Takes over what Moonlight said about an installation of Sunshine.</summary>
    public void Record(string serverId, bool paired, IReadOnlyList<StreamApp>? apps)
    {
        if (!_seen.TryGetValue(serverId, out var server)
            && (server = settings.Current.Servers.FirstOrDefault(known => known.Id == serverId)) is null)
        {
            return;
        }

        server.Paired = paired;
        if (apps is not null)
        {
            server.Apps = [.. apps];
        }

        Keep(server);
        Recompose();
    }

    /// <summary>Forgets that an installation was not paired, so that Moonlight is asked again.</summary>
    public void Recheck(string serverId)
    {
        if (_seen.TryGetValue(serverId, out var server) && server.Paired == false)
        {
            server.Paired = null;
            settings.Remember(current => current.Servers.RemoveAll(known => known.Id == serverId));
            Recompose();
        }
    }

    /// <summary>
    /// Keeps that the user allows Moonlight to be asked about a host. It counts for what <paramref name="shown"/>
    /// showed: false, and nothing is kept, if the host answers differently by now.
    /// </summary>
    public bool Allow(HostEntry shown)
    {
        if (Find(shown.Key) is not { NeedsConsent: true, Address: { } address, ServerId: { } id }
            || address != shown.Address || id != shown.ServerId)
        {
            return false;
        }

        settings.Remember(current =>
        {
            current.Allowed.RemoveAll(allowed => allowed.ServerId == id);
            current.Allowed.Add(new AllowedHost { ServerId = id, Address = address.Text, HardwareAddress = HardwareAt(address) });
        });
        Recompose();
        return true;
    }

    /// <summary>Drops what was learned about a host that does not answer, so that it leaves the list.</summary>
    public void Forget(string key)
    {
        var ids = _seen.Values.Concat(settings.Current.Servers).Where(server => server.Host == key).Select(server => server.Id).ToHashSet();
        foreach (var id in ids)
        {
            _seen.Remove(id);
        }

        settings.Remember(current =>
        {
            current.Allowed.RemoveAll(allowed => ids.Contains(allowed.ServerId));
            current.Servers.RemoveAll(server => server.Host == key);
            current.HostStreams.Remove(key);
        });
        Recompose();
    }

    /// <summary>Lets the next look ask ssh anew what its aliases stand for.</summary>
    public void ForgetNames() => _aliases.Clear();

    /// <summary>Starts over from what the settings say now.</summary>
    public void ReadSettingsAgain()
    {
        _seen.Clear();
        Recompose();
    }

    /// <summary>Builds the list anew from what is known.</summary>
    public void Recompose()
    {
        var answered = Group();
        foreach (var group in answered)
        {
            Note(group);
        }

        var entries = new List<HostEntry>();
        var current = settings.Current;
        foreach (var machine in machines.Machines)
        {
            var key = "machine:" + machine.Id;
            var isChosen = current.Machines.Any(chosen => chosen.MachineId == machine.Id && chosen.IsHost);
            var group = answered.FirstOrDefault(candidate => candidate.Key == key);
            var last = LastServer(key);
            if (isChosen || group is not null || last is { Paired: true })
            {
                entries.Add(Entry(key, HostKind.Machine, machine.DisplayName, group, last, _sshNames.GetValueOrDefault(machine.Id, machine.Address.Trim()), machine.Id));
            }
        }

        foreach (var host in current.Hosts)
        {
            var addresses = Parse(host.Addresses);

            // One that is also a machine in the list is that machine, which has the name all widgets use.
            if (addresses.Count == 0 || entries.Any(entry => entry.MachineId is { } id && addresses.Any(address => Matches(id, address))))
            {
                continue;
            }

            var key = "host:" + host.Id;
            var name = string.IsNullOrWhiteSpace(host.Name) ? addresses[0].Text : host.Name.Trim();
            entries.Add(Entry(key, HostKind.Added, name, answered.FirstOrDefault(candidate => candidate.Key == key), LastServer(key), addresses[0].Text, null));
        }

        var discovered = new List<HostEntry>();
        foreach (var group in answered.Where(group => group.Key.StartsWith("server:", StringComparison.Ordinal)))
        {
            var name = group.Info.Name.Length > 0 ? group.Info.Name : group.Address.Text;
            discovered.Add(Entry(group.Key, HostKind.Discovered, name, group, null, group.Address.Text, null));
        }

        // A host this computer is paired with stays in the list while it is off.
        foreach (var server in current.Servers.Where(server => server is { Paired: true } && server.Host == "server:" + server.Id))
        {
            if (answered.All(group => group.Info.UniqueId != server.Id))
            {
                discovered.Add(Entry(server.Host, HostKind.Discovered, server.Name.Length > 0 ? server.Name : server.Address, null, server, server.Address, null));
            }
        }

        entries.AddRange(discovered.OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase));
        if (!Same(entries, Entries))
        {
            Entries = entries;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The addresses of a list separated by commas or spaces; what is no address is left out.</summary>
    public static IReadOnlyList<HostAddress> Parse(string? addresses) =>
    [
        .. (addresses ?? string.Empty)
            .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(HostAddress.TryParse)
            .OfType<HostAddress>(),
    ];

    private static bool Same(IReadOnlyList<HostEntry> first, IReadOnlyList<HostEntry> second) =>
        first.Count == second.Count && JsonSerializer.Serialize(first.Select(Compared)) == JsonSerializer.Serialize(second.Select(Compared));

    private static object Compared(HostEntry entry) => new
    {
        entry.Key,
        entry.Name,
        entry.AddressText,
        Address = entry.Address?.Text,
        entry.ServerId,
        entry.Paired,
        entry.RunningAppId,
        entry.Apps,
        entry.NeedsConsent,
        entry.CanForget,
    };

    private HostEntry Entry(string key, HostKind kind, string name, Answered? group, KnownServer? last, string addressText, string? machineId)
    {
        var server = group is null ? last : _seen.GetValueOrDefault(group.Info.UniqueId);
        return new HostEntry
        {
            Key = key,
            Kind = kind,
            Name = name,
            MachineId = machineId,
            Address = group?.Address,
            AddressText = group?.Address.Text ?? addressText,
            ServerId = server?.Id,
            Paired = server?.Paired,
            Apps = server is null ? [] : [.. server.Apps],
            NeedsConsent = group is not null && server?.Paired is null
                && !IsNamed(group.Address) && !IsAllowed(group.Info.UniqueId, group.Address),
            RunningAppId = group?.Info.RunningAppId ?? 0,
            CanForget = group is null && kind != HostKind.Added
                && !settings.Current.Machines.Any(chosen => chosen.MachineId == machineId && chosen.IsHost),
        };
    }

    // The one that was last seen for this host, preferring one it can be streamed from.
    private KnownServer? LastServer(string key) => settings.Current.Servers
        .Where(server => server.Host == key)
        .OrderByDescending(server => server.Paired == true)
        .FirstOrDefault();

    // What to ask, the addresses the user knows of first: where one installation answers twice, the first counts.
    private IReadOnlyList<HostAddress> Candidates()
    {
        var candidates = new List<HostAddress>();
        var current = settings.Current;
        foreach (var machine in machines.Machines)
        {
            var kept = current.Machines.FirstOrDefault(entry => entry.MachineId == machine.Id);
            if (kept?.IsHost != true && !current.Servers.Any(server => server.Host == "machine:" + machine.Id && server.Paired == true))
            {
                continue;
            }

            if (HostAddress.TryParse(_sshNames.GetValueOrDefault(machine.Id, machine.Address)) is { } address)
            {
                candidates.Add(address);
            }

            candidates.AddRange(Parse(kept?.OtherAddresses));
            if (kept?.HardwareAddress is { } hardware)
            {
                candidates.AddRange(_hardware.Where(neighbor => neighbor.Value == hardware).Select(neighbor => HostAddress.From(neighbor.Key)).OfType<HostAddress>());
            }
        }

        candidates.AddRange(current.Hosts.SelectMany(host => Parse(host.Addresses)));
        candidates.AddRange(_discovered.Select(host => host.Address));
        candidates.AddRange(current.Servers.Where(server => server.Paired == true).Select(server => HostAddress.TryParse(server.Address)).OfType<HostAddress>());
        return [.. candidates.Distinct().Take(MaxAsked)];
    }

    private IReadOnlyList<IPAddress> AddressesOf(string host) =>
        IPAddress.TryParse(host, out var address) ? [address] : _resolved.GetValueOrDefault(host, []);

    private bool Leads(string host, string other) =>
        string.Equals(host, other, StringComparison.OrdinalIgnoreCase) || AddressesOf(host).Intersect(AddressesOf(other)).Any();

    // Whether the address is one the user knows the machine by.
    private bool Matches(string machineId, HostAddress address)
    {
        if (machines.Find(machineId) is not { } machine)
        {
            return false;
        }

        var own = _sshNames.GetValueOrDefault(machine.Id, machine.Address.Trim());
        var others = Parse(settings.Current.Machines.FirstOrDefault(entry => entry.MachineId == machineId)?.OtherAddresses);
        return Leads(own, address.Host) || others.Any(other => Leads(other.Host, address.Host));
    }

    private bool HasHardwareOf(string machineId, HostAddress address) =>
        settings.Current.Machines.FirstOrDefault(entry => entry.MachineId == machineId)?.HardwareAddress is { } hardware
        && AddressesOf(address.Host).Any(ip => _hardware.GetValueOrDefault(ip) == hardware);

    // Whether the user gave this very address as that of a host: one added in the settings, or one of a machine
    // ticked there. Being found by an announcement or by a hardware address does not count.
    private bool IsNamed(HostAddress address)
    {
        var current = settings.Current;
        var named = current.Hosts.SelectMany(host => Parse(host.Addresses)).ToList();
        foreach (var machine in machines.Machines)
        {
            if (current.Machines.FirstOrDefault(entry => entry.MachineId == machine.Id) is not { IsHost: true } kept)
            {
                continue;
            }

            if (HostAddress.TryParse(_sshNames.GetValueOrDefault(machine.Id, machine.Address)) is { } own)
            {
                named.Add(own);
            }

            named.AddRange(Parse(kept.OtherAddresses));
        }

        return named.Any(other => other.Port == address.Port && Leads(other.Host, address.Host));
    }

    // The id alone is told to anybody who asks, so it counts only where it was when the user allowed it.
    private bool IsAllowed(string serverId, HostAddress address) => settings.Current.Allowed.Any(allowed =>
        allowed.ServerId == serverId
        && HostAddress.TryParse(allowed.Address) == address
        && (allowed.HardwareAddress is null || allowed.HardwareAddress == HardwareAt(address)));

    private string? HardwareAt(HostAddress address) =>
        AddressesOf(address.Host).Select(ip => _hardware.GetValueOrDefault(ip)).FirstOrDefault(hardware => hardware is not null);

    private string? MachineAt(HostAddress address) =>
        (machines.Machines.FirstOrDefault(machine => Matches(machine.Id, address))
            ?? machines.Machines.FirstOrDefault(machine => HasHardwareOf(machine.Id, address)))?.Id;

    // One host per installation, however many addresses it answered at, and one installation per host.
    private IReadOnlyList<Answered> Group()
    {
        var groups = new List<Answered>();
        foreach (var installation in _answers.GroupBy(answer => answer.Info.UniqueId))
        {
            // Where one id answers at several addresses nobody knows of, the one the user allowed counts.
            var first = installation.OrderByDescending(answer => IsAllowed(answer.Info.UniqueId, answer.Address)).First();
            var answered = installation
                .Select(answer => (answer.Address, answer.Info, Key: KeyAt(answer.Address)))
                .Where(answer => answer.Key is not null)
                .OrderBy(answer => answer.Key!.StartsWith("machine:", StringComparison.Ordinal) ? 0 : 1)
                .Select(answer => new Answered(answer.Key!, answer.Address, answer.Info))
                .FirstOrDefault() ?? new Answered("server:" + first.Info.UniqueId, first.Address, first.Info);
            // A second installation that seems to belong to the same host is shown by itself rather than hidden.
            groups.Add(groups.All(group => group.Key != answered.Key) ? answered : answered with { Key = "server:" + answered.Info.UniqueId });
        }

        return groups;
    }

    private string? KeyAt(HostAddress address)
    {
        if (MachineAt(address) is { } machine)
        {
            return "machine:" + machine;
        }

        var added = settings.Current.Hosts.FirstOrDefault(host => Parse(host.Addresses).Any(other => other.Port == address.Port && Leads(other.Host, address.Host)));
        return added is null ? null : "host:" + added.Id;
    }

    private void Note(Answered group)
    {
        var id = group.Info.UniqueId;
        if (!_seen.TryGetValue(id, out var server))
        {
            server = _seen[id] = settings.Current.Servers.FirstOrDefault(known => known.Id == id) ?? new KnownServer { Id = id };
        }

        if (server.Name == group.Info.Name && server.Address == group.Address.Text && server.Host == group.Key)
        {
            return;
        }

        (server.Name, server.Address, server.Host) = (group.Info.Name, group.Address.Text, group.Key);
        if (server.Paired is not null)
        {
            Keep(server);
        }
    }

    // Only what Moonlight was asked about is worth keeping.
    private void Keep(KnownServer server) => settings.Remember(current =>
    {
        current.Servers.RemoveAll(known => known.Id == server.Id);
        current.Servers.Add(server);
    });

    private void LearnHardwareAddresses()
    {
        foreach (var machine in machines.Machines)
        {
            if (HostAddress.TryParse(_sshNames.GetValueOrDefault(machine.Id, machine.Address)) is not { } address)
            {
                continue;
            }

            var seen = AddressesOf(address.Host).Select(ip => _hardware.GetValueOrDefault(ip)).FirstOrDefault(hardware => hardware is not null);
            var kept = settings.Current.Machines.FirstOrDefault(entry => entry.MachineId == machine.Id);
            if (seen is null || kept?.HardwareAddress == seen)
            {
                continue;
            }

            // An address can pass to another device. What was learned once only gives way to a host that answers there.
            if (kept?.HardwareAddress is not null && !_answers.Any(answer => Leads(answer.Address.Host, address.Host)))
            {
                continue;
            }

            settings.Remember(current =>
            {
                var entry = current.Machines.FirstOrDefault(candidate => candidate.MachineId == machine.Id);
                if (entry is null)
                {
                    current.Machines.Add(entry = new MachineHost { MachineId = machine.Id });
                }

                entry.HardwareAddress = seen;
            });
        }
    }

    private sealed record Answered(string Key, HostAddress Address, ServerInfo Info);
}
