using Avalonia.Controls;
using Meerkat.Abstractions;
using Meerkat.Plugins.Moonlight.Hosts;
using Meerkat.Plugins.Moonlight.Settings;

namespace Meerkat.Plugins.Moonlight.Tests;

/// <summary>When Moonlight is asked about a host without the user having said so, and when not.</summary>
public class ConsentTests
{
    private const string Address = "192.168.1.20";
    private const string Other = "192.168.1.87";
    private const string Hardware = "AA:BB:CC:00:11:22";

    private static HostEntry Only(MoonlightWidget widget) => Assert.Single(widget.Monitor.Entries);

    // What happens by itself while the tab is looked at, and after "Refresh".
    private static async Task LookAsync(MoonlightWidget widget)
    {
        await widget.ViewModel.RefreshAsync(discover: true);
        await widget.Controller.CheckPairingAsync(CancellationToken.None);
        await widget.ViewModel.RefreshCommand.ExecuteAsync(null);
        await widget.Controller.CheckPairingAsync(CancellationToken.None);
    }

    [Fact]
    public Task AnAnnouncedHost_IsNotAskedAboutUntilTheUserAllowsIt() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Network.Up(Address, "uid-1", "TOWER", Hardware);
        var widget = await setup.StartAsync();
        widget.ViewModel.SetAttached(true);

        await LookAsync(widget);

        Assert.Empty(setup.Moonlight.Listed);
        var card = widget.ViewModel.Hosts.Single();
        Assert.Equal((true, true, false, false), (card.NeedsConsent, card.CanAllow, card.CanPair, card.CanShowApps));
        Assert.Equal("Online · Moonlight not asked yet", card.StateText);

        // Nothing else runs Moonlight for it either.
        var key = Only(widget).Key;
        Assert.Equal(MoonlightController.NotAllowed, (await widget.Controller.LoadAppsAsync(key, CancellationToken.None)).Problem);
        Assert.Equal(MoonlightController.NotAllowed, widget.Controller.StartStream(key, "Desktop"));
        await widget.Controller.PairAsync(key, CancellationToken.None);
        Assert.Empty(setup.Moonlight.Listed);
        Assert.Empty(setup.Moonlight.Started);
        Assert.Empty(setup.Store.Saved.Allowed);

        await widget.Controller.AllowAsync(Only(widget), CancellationToken.None);

        Assert.Equal(["list", Address, "--csv"], setup.Moonlight.Listed.Single());
        var allowed = setup.Store.Saved.Allowed.Single();
        Assert.Equal(("uid-1", Address, Hardware), (allowed.ServerId, allowed.Address, allowed.HardwareAddress));
        Assert.False(Only(widget).NeedsConsent);
        Assert.False(Only(widget).Paired);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task TheConsentIsRemembered_ButNotInheritedByAnythingThatAnswersDifferently() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Allowed("uid-1", Address, Hardware);
        setup.Network.Up(Address, "uid-1", "TOWER", Hardware);
        var widget = await setup.StartAsync();
        widget.ViewModel.SetAttached(true);

        // Not paired, so "Refresh" asks anew: without a click, as it was allowed.
        await LookAsync(widget);
        Assert.NotEmpty(setup.Moonlight.Listed);
        Assert.All(setup.Moonlight.Listed, arguments => Assert.Equal(Address, arguments[1]));

        // The same id at another address, as anybody can copy it.
        setup.Network.Down(Address);
        setup.Network.Up(Other, "uid-1", "TOWER", Hardware);
        setup.Moonlight.Listed.Clear();
        await LookAsync(widget);
        Assert.True(Only(widget).NeedsConsent);
        Assert.Empty(setup.Moonlight.Listed);

        // Another installation at the allowed address.
        setup.Network.Down(Other);
        setup.Network.Up(Address, "uid-2", "TOWER");
        await LookAsync(widget);
        Assert.True(Only(widget).NeedsConsent);
        Assert.Empty(setup.Moonlight.Listed);

        // The allowed id at the allowed address, but another device behind it.
        setup.Network.Down(Address);
        setup.Network.Up(Address, "uid-1", "TOWER", "11:22:33:44:55:66");
        await LookAsync(widget);
        Assert.True(Only(widget).NeedsConsent);
        Assert.Empty(setup.Moonlight.Listed);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task AmongTwoThatClaimOneId_TheAllowedAddressCounts() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Allowed("uid-1", Address);
        setup.Network.Up(Other, "uid-1", "TOWER");
        setup.Network.Up(Address, "uid-1", "TOWER");
        var widget = await setup.StartAsync();

        Assert.Equal((Address, false), (Only(widget).Address!.Text, Only(widget).NeedsConsent));
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task WhatTheUserNamed_NeedsNoClick() => Headless.Run(async () =>
    {
        var setup = new Setup(Setup.Machine("tower", "tower.lan"), Setup.Machine("laptop", "192.168.1.30"), Setup.Machine("pc", "gaming"));
        setup.Network.Names["tower.lan"] = Address;
        setup.Network.SshAliases["gaming"] = "192.168.1.40";
        setup.Tick("tower");
        setup.Tick("pc");
        setup.Settings(settings =>
        {
            settings.Machines.Add(new MachineHost { MachineId = "laptop", IsHost = true, OtherAddresses = "192.168.1.31" });
            settings.Hosts.Add(new AddedHost { Id = "a", Addresses = "192.168.1.5:48089" });
        });
        setup.Network.Up(Address, "uid-1", "one");
        setup.Network.Up("192.168.1.31", "uid-2", "two", announces: false);
        setup.Network.Up("192.168.1.40", "uid-3", "three", announces: false);
        setup.Network.Up("192.168.1.5:48089", "uid-4", "four", announces: false);

        var widget = await setup.StartAsync();
        await widget.Controller.CheckPairingAsync(CancellationToken.None);

        Assert.All(widget.Monitor.Entries, entry => Assert.False(entry.NeedsConsent));
        Assert.Equal(4, setup.Moonlight.Listed.Count);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task AMachineOnlyRecognised_NeedsAClick() => Headless.Run(async () =>
    {
        // "tower" is ticked and found elsewhere by its hardware address; "server" was never called a host.
        var setup = new Setup(Setup.Machine("tower", Address), Setup.Machine("server", "192.168.1.5"), Setup.Machine("pc", "192.168.1.40"));
        setup.Settings(settings =>
        {
            settings.Machines.Add(new MachineHost { MachineId = "tower", IsHost = true, HardwareAddress = Hardware });
            settings.Machines.Add(new MachineHost { MachineId = "pc", IsHost = true });
        });
        setup.Network.Up(Other, "uid-1", "DESKTOP-9", Hardware, announces: false);
        setup.Network.Up("192.168.1.5", "uid-2", "SERVER");

        // The address of a ticked machine on another port than the one named.
        setup.Network.Up("192.168.1.40:48089", "uid-3", "PC");

        var widget = await setup.StartAsync();
        await widget.Controller.CheckPairingAsync(CancellationToken.None);

        Assert.Equal(["machine:tower", "machine:server", "machine:pc"], widget.Monitor.Entries.Select(entry => entry.Key));
        Assert.All(widget.Monitor.Entries, entry => Assert.True(entry.NeedsConsent));
        Assert.Empty(setup.Moonlight.Listed);

        // Nothing is offered on their cards before.
        Assert.Empty(widget.GetMachineActions(new WidgetMachine("tower", "tower", false)));
        Assert.Empty(widget.GetMachineActions(new WidgetMachine("server", "server", true)));

        await widget.Controller.AllowAsync(widget.Monitor.Find("machine:tower")!, CancellationToken.None);
        Assert.Equal(["list", Other, "--csv"], setup.Moonlight.Listed.Single());
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task SettingsFromBefore_KeepWorkingWithoutAClick() => Headless.Run(async () =>
    {
        // As written before there was a consent: one host paired, one asked about and not paired.
        var setup = new Setup();
        setup.Store.EditFile(
            MoonlightWidget.WidgetId,
            """
            {"Servers":[
              {"Id":"uid-1","Name":"one","Address":"192.168.1.20","Host":"server:uid-1","Paired":true,"Apps":[{"Id":1,"Name":"Desktop"}]},
              {"Id":"uid-2","Name":"two","Address":"192.168.1.40","Host":"server:uid-2","Paired":false,"Apps":[]}]}
            """);
        setup.Network.Up(Address, "uid-1", "one");
        setup.Network.Up("192.168.1.40", "uid-2", "two");

        var widget = await setup.StartAsync();
        widget.ViewModel.SetAttached(true);
        await widget.Controller.CheckPairingAsync(CancellationToken.None);

        Assert.All(widget.Monitor.Entries, entry => Assert.False(entry.NeedsConsent));
        Assert.Equal([true, false], widget.Monitor.Entries.Select(entry => entry.Paired!.Value));
        Assert.Empty(setup.Moonlight.Listed);
        Assert.Null(widget.Controller.StartStream("server:uid-1", "Desktop"));
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task AllowingWhatChangedMeanwhile_DoesNothing() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Network.Up(Address, "uid-1", "TOWER");
        var widget = await setup.StartAsync();
        var shown = Only(widget);

        setup.Network.Down(Address);
        setup.Network.Up(Other, "uid-1", "TOWER");
        await widget.ViewModel.RefreshAsync(discover: true);
        await widget.Controller.AllowAsync(shown, CancellationToken.None);

        Assert.Empty(setup.Store.Saved.Allowed);
        Assert.Empty(setup.Moonlight.Listed);
        Assert.True(Only(widget).NeedsConsent);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task TheCard_AllowsWithAClick() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Network.Up(Address, "uid-1", "TOWER");
        setup.Moonlight.Paired.Add(Address);
        var widget = await setup.StartAsync();
        var window = Headless.Show(new StackPanel { Children = { widget.HeaderView, widget.View } });
        await Headless.Until(() => window.All<Button>().Any(button => button.Classes.Contains("allow") && button.IsEffectivelyVisible), "the button");
        Assert.True(window.Classed<TextBlock>("consent").IsEffectivelyVisible);
        Assert.Empty(setup.Moonlight.Listed);

        window.Click(window.Classed<Button>("allow"));

        await Headless.Until(() => widget.Monitor.Entries is [{ Paired: true }], "the pairing check");
        Assert.Single(setup.Moonlight.Listed);
        await Headless.Until(() => window.Classed<Button>("apps").IsEffectivelyVisible, "the apps button");
        Assert.False(window.Classed<TextBlock>("consent").IsEffectivelyVisible);
        await widget.StopAsync(CancellationToken.None);
    });
}
