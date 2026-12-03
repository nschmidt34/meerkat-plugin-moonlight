using Meerkat.Plugins.Moonlight.Hosts;
using Meerkat.Plugins.Moonlight.Settings;

namespace Meerkat.Plugins.Moonlight.Tests;

/// <summary>Which hosts are listed, and which of them are machines of the shared list.</summary>
public class HostTests
{
    private const string Hardware = "AA:BB:CC:00:11:22";

    private static HostEntry Only(MoonlightWidget widget) => Assert.Single(widget.Monitor.Entries);

    [Fact]
    public Task AllowedHost_IsListedAndAskedAboutThePairingOnce() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Allowed("uid-1", "192.168.1.20");
        setup.Network.Up("192.168.1.20", "uid-1", "TOWER", running: FakeMoonlight.SteamId);
        setup.Moonlight.Paired.Add("192.168.1.20");

        var widget = await setup.StartAsync();
        widget.ViewModel.SetAttached(true);
        await Headless.Until(() => widget.Monitor.Entries.Count == 1 && widget.Monitor.Entries[0].Paired == true, "the pairing check");
        await widget.ViewModel.RefreshAsync(discover: true);

        var host = Only(widget);
        Assert.Equal(("server:uid-1", HostKind.Discovered, "TOWER", true), (host.Key, host.Kind, host.Name, host.IsOnline));
        Assert.Equal("Steam Big Picture", host.RunningApp);
        Assert.Single(setup.Moonlight.Listed);
        Assert.Equal("1 of 1 online", widget.ViewModel.Summary);
        Assert.Equal("Online · paired · Steam Big Picture is running", widget.ViewModel.Hosts.Single().StateText);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Pairing_IsNotCheckedWhileNobodyLooks() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Allowed("uid-1", "192.168.1.20");
        setup.Overlay.Set(isVisible: true, isPanelOpen: false);
        setup.Network.Up("192.168.1.20", "uid-1", "TOWER");

        var widget = await setup.StartAsync();

        Assert.Null(Only(widget).Paired);
        Assert.Empty(setup.Moonlight.Listed);

        // An app whose name Moonlight was not asked about yet is only that: an app.
        setup.Network.Up("192.168.1.20", "uid-1", "TOWER", running: 7, announces: false);
        await widget.ViewModel.RefreshAsync(discover: false);
        Assert.Equal("Online · pairing not checked · an app is running", widget.ViewModel.Hosts.Single().StateText);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task PairedHost_StaysListedWhileItIsOffAndCanBeForgotten() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Allowed("uid-1", "192.168.1.20");
        setup.Network.Up("192.168.1.20", "uid-1", "TOWER");
        setup.Moonlight.Paired.Add("192.168.1.20");
        var widget = await setup.StartAsync();
        await widget.Controller.CheckPairingAsync(CancellationToken.None);
        await widget.StopAsync(CancellationToken.None);

        setup.Network.Down("192.168.1.20");
        var later = await setup.StartAsync();

        var host = Only(later);
        Assert.Equal((false, true, true, "192.168.1.20"), (host.IsOnline, host.Paired, host.CanForget, host.AddressText));
        Assert.Equal(2, host.Apps.Count);
        later.Monitor.Forget(host.Key);
        Assert.Empty(later.Monitor.Entries);
        Assert.Empty(setup.Store.Saved.Servers);
        Assert.Empty(setup.Store.Saved.Allowed);
        await later.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task AddedAndChosenHosts_AreListedAlsoWhileTheyAreOff() => Headless.Run(async () =>
    {
        var setup = new Setup(Setup.Machine("tower", "192.168.1.20"), Setup.Machine("server", "192.168.1.5"));
        setup.Settings(settings =>
        {
            settings.Machines.Add(new MachineHost { MachineId = "tower", IsHost = true });
            settings.Hosts.Add(new AddedHost { Id = "a", Name = "Attic", Addresses = "attic.lan" });
        });

        var widget = await setup.StartAsync();

        Assert.Equal(["machine:tower", "host:a"], widget.Monitor.Entries.Select(entry => entry.Key));
        Assert.All(widget.Monitor.Entries, entry => Assert.False(entry.IsOnline));
        Assert.Contains("192.168.1.20", setup.Network.Asked);
        Assert.Contains("attic.lan", setup.Network.Asked);

        // A machine nobody called a host is not asked.
        Assert.DoesNotContain("192.168.1.5", setup.Network.Asked);
        Assert.Null(widget.Status);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task AnnouncedHost_AtTheAddressOfAMachineIsThatMachine() => Headless.Run(async () =>
    {
        var setup = new Setup(Setup.Machine("tower", "tower.lan"));
        setup.Network.Names["tower.lan"] = "192.168.1.20";
        setup.Network.Up("192.168.1.20", "uid-1", "DESKTOP-9");
        setup.Settings(settings => settings.Hosts.Add(new AddedHost { Id = "a", Addresses = "192.168.1.20" }));

        var widget = await setup.StartAsync();

        var host = Only(widget);
        Assert.Equal(("machine:tower", "tower", "tower"), (host.Key, host.Name, host.MachineId));
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task AMachineThatStartsAnotherSystemIsKnownByItsHardwareAddress() => Headless.Run(async () =>
    {
        var setup = new Setup(Setup.Machine("tower", "192.168.1.20"));

        // Linux runs and no Sunshine: all that is learned is the hardware address behind the machine's address.
        setup.Network.Hardware["192.168.1.20"] = Hardware;
        var widget = await setup.StartAsync();
        Assert.Empty(widget.Monitor.Entries);
        Assert.Equal(Hardware, setup.Store.Saved.Machines.Single().HardwareAddress);

        // Windows runs now, at another address, and announces Sunshine.
        setup.Network.Hardware.Clear();
        setup.Network.Up("192.168.1.87", "uid-windows", "DESKTOP-9", Hardware);
        await widget.ViewModel.RefreshAsync(discover: true);

        var host = Only(widget);
        Assert.Equal(("machine:tower", "tower", "192.168.1.87"), (host.Key, host.Name, host.Address!.Text));
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task AChosenMachine_IsFoundAtAFurtherOrNeighbouringAddressEvenWithoutAnnouncement() => Headless.Run(async () =>
    {
        var setup = new Setup(Setup.Machine("tower", "192.168.1.20"), Setup.Machine("laptop", "192.168.1.30"));
        setup.Settings(settings =>
        {
            settings.Machines.Add(new MachineHost { MachineId = "tower", IsHost = true, HardwareAddress = Hardware });
            settings.Machines.Add(new MachineHost { MachineId = "laptop", IsHost = true, OtherAddresses = "192.168.1.31, nonsense;rm" });
        });
        setup.Network.Up("192.168.1.87", "uid-1", "DESKTOP-9", Hardware, announces: false);
        setup.Network.Up("192.168.1.31", "uid-2", "LAPTOP-WIN", announces: false);

        var widget = await setup.StartAsync();

        Assert.Equal(
            [("machine:tower", "192.168.1.87"), ("machine:laptop", "192.168.1.31")],
            widget.Monitor.Entries.Select(entry => (entry.Key, entry.AddressText)));
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task TheHardwareAddress_GivesWayOnlyToAHostThatAnswers() => Headless.Run(async () =>
    {
        var setup = new Setup(Setup.Machine("tower", "192.168.1.20"));
        setup.Network.Hardware["192.168.1.20"] = Hardware;
        var widget = await setup.StartAsync();

        // The address passes to another device.
        setup.Network.Hardware["192.168.1.20"] = "11:22:33:44:55:66";
        await widget.ViewModel.RefreshAsync(discover: true);
        Assert.Equal(Hardware, setup.Store.Saved.Machines.Single().HardwareAddress);

        // A new network card: a host answers there.
        setup.Network.Up("192.168.1.20", "uid-1", "tower");
        await widget.ViewModel.RefreshAsync(discover: true);
        Assert.Equal("11:22:33:44:55:66", setup.Store.Saved.Machines.Single().HardwareAddress);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task AnSshAlias_IsAskedUnderTheNameItStandsFor() => Headless.Run(async () =>
    {
        var setup = new Setup(Setup.Machine("tower", "gaming"));
        setup.Network.SshAliases["gaming"] = "192.168.1.20";
        setup.Settings(settings => settings.Machines.Add(new MachineHost { MachineId = "tower", IsHost = true }));
        setup.Network.Up("192.168.1.20", "uid-1", "tower", announces: false);

        var widget = await setup.StartAsync();

        Assert.Equal("192.168.1.20", Only(widget).Address?.Text);
        await widget.ViewModel.RefreshAsync(discover: false);
        Assert.Equal(1, setup.Network.AliasesAsked);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task OneInstallationAtTwoAddressesIsOneHost() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Network.Up("192.168.1.20", "uid-1", "tower");
        setup.Network.Up("192.168.1.21", "uid-1", "tower");
        setup.Network.Up("192.168.1.40", "uid-2", "attic");

        var widget = await setup.StartAsync();

        Assert.Equal(["attic", "tower"], widget.Monitor.Entries.Select(entry => entry.Name));
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task AHostThatStillAnswersStaysWhenItsAnnouncementIsMissed() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Network.Up("192.168.1.20", "uid-1", "tower");
        var widget = await setup.StartAsync();

        setup.Network.Announced.Clear();
        await widget.ViewModel.RefreshAsync(discover: true);
        await widget.ViewModel.RefreshAsync(discover: true);

        Assert.True(Only(widget).IsOnline);
        setup.Network.Down("192.168.1.20");
        await widget.ViewModel.RefreshAsync(discover: true);
        Assert.Empty(widget.Monitor.Entries);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task SettingsWrittenByHand_DoNoHarm() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Store.EditFile(
            MoonlightWidget.WidgetId,
            """{"Defaults":null,"Machines":null,"Hosts":[{"Id":"a","Addresses":"-oProxyCommand=x"},null],"Servers":[{"Id":"s","Apps":null,"Paired":true,"Host":"server:s","Address":"--help"}],"HostStreams":null}""");

        var widget = await setup.StartAsync();

        Assert.Equal("server:s", Only(widget).Key);
        Assert.Empty(setup.Network.Asked);
        await widget.StopAsync(CancellationToken.None);
    });
}
