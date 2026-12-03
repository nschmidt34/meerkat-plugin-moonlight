using Meerkat.Plugins.Moonlight.Client;

namespace Meerkat.Plugins.Moonlight.Hosts;

public enum HostKind
{
    /// <summary>A machine of the shared list.</summary>
    Machine,

    /// <summary>Entered on the settings page of this widget.</summary>
    Added,

    /// <summary>Found in the local network.</summary>
    Discovered,
}

/// <summary>One computer to stream from, as the widget sees it right now.</summary>
public sealed record HostEntry
{
    /// <summary>Stays the same whatever address the computer has: "machine:…", "host:…" or "server:…".</summary>
    public required string Key { get; init; }

    public required HostKind Kind { get; init; }

    public required string Name { get; init; }

    public string? MachineId { get; init; }

    /// <summary>Where it answered; null while it does not.</summary>
    public HostAddress? Address { get; init; }

    /// <summary>What is shown as its address, also while it does not answer.</summary>
    public required string AddressText { get; init; }

    /// <summary>Tells the installation of Sunshine that answered, or that answered last.</summary>
    public string? ServerId { get; init; }

    /// <summary>Null while Moonlight was not asked.</summary>
    public bool? Paired { get; init; }

    public IReadOnlyList<StreamApp> Apps { get; init; } = [];

    /// <summary>
    /// The host answers, Moonlight was not asked about it, and the user neither named the address it answers at
    /// nor allowed it there. Nothing of Moonlight is run for it until the user does.
    /// </summary>
    public bool NeedsConsent { get; init; }

    public int RunningAppId { get; init; }

    /// <summary>Whether the host is only listed for what was learned about it, which can be dropped.</summary>
    public bool CanForget { get; init; }

    public bool IsOnline => Address is not null;

    /// <summary>Whether an app runs on the host.</summary>
    public bool IsBusy => RunningAppId != 0;

    /// <summary>The name of the app that runs; null if none does or its name is not known, as before pairing.</summary>
    public string? RunningApp => IsBusy ? Apps.FirstOrDefault(app => app.Id == RunningAppId)?.Name : null;
}
