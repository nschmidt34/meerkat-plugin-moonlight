using Meerkat.Plugins.Moonlight.Client;

namespace Meerkat.Plugins.Moonlight.Settings;

/// <summary>What the widget keeps about a machine of the shared list.</summary>
public sealed class MachineHost
{
    public string MachineId { get; set; } = string.Empty;

    /// <summary>The user says Sunshine runs there, so it is asked even if it does not announce itself.</summary>
    public bool IsHost { get; set; }

    /// <summary>Further addresses of the same computer, such as the one it gets in its other system.</summary>
    public string? OtherAddresses { get; set; }

    /// <summary>The hardware address seen at the machine's address, by which it is known under another one.</summary>
    public string? HardwareAddress { get; set; }
}

/// <summary>A host the user entered here.</summary>
public sealed class AddedHost
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = string.Empty;

    /// <summary>A name or IP address, or several of them separated by commas.</summary>
    public string Addresses { get; set; } = string.Empty;
}

/// <summary>What was learned about one installation of Sunshine.</summary>
public sealed class KnownServer
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Address { get; set; } = string.Empty;

    /// <summary>The key of the host it belonged to when it last answered.</summary>
    public string Host { get; set; } = string.Empty;

    /// <summary>What Moonlight last said about it; null while it was not asked.</summary>
    public bool? Paired { get; set; }

    public List<StreamApp> Apps { get; set; } = [];
}

/// <summary>
/// A host the user allowed Moonlight to be asked about, as it was then: the id it gives itself, where it
/// answered and, where known, the hardware address behind that. None of them is a proof of who it is.
/// </summary>
public sealed class AllowedHost
{
    public string ServerId { get; set; } = string.Empty;

    public string Address { get; set; } = string.Empty;

    public string? HardwareAddress { get; set; }
}

public sealed class MoonlightSettings
{
    /// <summary>The full path of Moonlight; empty to find it.</summary>
    public string? ProgramPath { get; set; }

    public StreamSettings Defaults { get; set; } = new();

    public List<MachineHost> Machines { get; set; } = [];

    public List<AddedHost> Hosts { get; set; } = [];

    public List<KnownServer> Servers { get; set; } = [];

    public List<AllowedHost> Allowed { get; set; } = [];

    /// <summary>The stream settings a host has of its own, by its key.</summary>
    public Dictionary<string, StreamSettings> HostStreams { get; set; } = [];
}
