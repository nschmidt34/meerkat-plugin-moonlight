using Meerkat.Abstractions;

namespace Meerkat.Plugins.Moonlight.Settings;

/// <summary>The settings of the widget, shared by what runs and what is set up.</summary>
public sealed class MoonlightSettingsSource
{
    private readonly IWidgetSettingsStore _store;
    private MoonlightSettings? _current;

    public MoonlightSettingsSource(IWidgetSettingsStore store)
    {
        _store = store;
        store.Reloaded += (_, _) =>
        {
            _current = null;
            Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>Raised when the user changed something.</summary>
    public event EventHandler? Changed;

    public MoonlightSettings Current => _current ??= Complete(_store.Load<MoonlightSettings>(MoonlightWidget.WidgetId));

    /// <summary>Saves what the user changed.</summary>
    public void Edit(Action<MoonlightSettings> change)
    {
        Remember(change);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Saves what the widget learned by itself, which nobody needs to be told about.</summary>
    public void Remember(Action<MoonlightSettings> change)
    {
        var settings = Current;
        change(settings);
        _store.Save(MoonlightWidget.WidgetId, settings);
    }

    // A settings file written by hand may say null.
    private static MoonlightSettings Complete(MoonlightSettings settings)
    {
        settings.Defaults ??= new();
        settings.Machines ??= [];
        settings.Hosts ??= [];
        settings.Servers ??= [];
        settings.HostStreams ??= [];
        settings.Allowed ??= [];
        settings.Allowed.RemoveAll(allowed => allowed?.ServerId is null || allowed.Address is null);
        settings.Machines.RemoveAll(machine => string.IsNullOrEmpty(machine?.MachineId));
        settings.Hosts.RemoveAll(host => host?.Id is null || host.Addresses is null);
        settings.Servers.RemoveAll(server => server?.Id is null);
        foreach (var server in settings.Servers)
        {
            server.Apps ??= [];
            server.Apps.RemoveAll(app => app?.Name is null);
        }

        return settings;
    }
}
