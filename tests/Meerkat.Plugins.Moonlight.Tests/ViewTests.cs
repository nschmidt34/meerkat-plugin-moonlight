using Avalonia.Controls;
using Meerkat.Abstractions;
using Meerkat.Plugins.Moonlight.Settings;
using Meerkat.Ssh;
using Microsoft.Extensions.DependencyInjection;

namespace Meerkat.Plugins.Moonlight.Tests;

/// <summary>The tab and the settings page, driven with the mouse.</summary>
public class ViewTests
{
    private const string Address = "192.168.1.20";

    private static async Task<(Setup Setup, MoonlightWidget Widget, Window Window)> ShowAsync(bool paired = true, int running = 0)
    {
        var setup = new Setup();
        setup.Allowed("uid-1", Address);
        setup.Network.Up(Address, "uid-1", "TOWER", running: running);
        if (paired)
        {
            setup.Moonlight.Paired.Add(Address);
        }

        var widget = await setup.StartAsync();
        var window = Headless.Show(new StackPanel { Children = { widget.HeaderView, widget.View } });
        await Headless.Until(() => widget.Monitor.Entries is [{ Paired: not null }], "the pairing check");
        return (setup, widget, window);
    }

    private static Button Button(Window window, string style) => window.Classed<Button>(style);

    [Fact]
    public Task Apps_AreListedAndStreamedFromTheCard() => Headless.Run(async () =>
    {
        var (setup, widget, window) = await ShowAsync(running: FakeMoonlight.SteamId);

        window.Click(window.Classed<Button>("apps"));
        await Headless.Until(() => window.All<Button>().Count(button => button.Classes.Contains("stream") && button.IsEffectivelyVisible) == 2, "the apps");
        Assert.Contains("Steam Big Picture is running", window.Classed<TextBlock>("state").Text);
        window.Click(window.All<Button>().First(button => button.Classes.Contains("stream")));

        Assert.Equal(["stream", Address, "Desktop"], setup.Moonlight.Started.Single().Arguments);
        Assert.StartsWith("Streaming Desktop", window.Classed<TextBlock>("streaming").Text);
        Assert.All(window.All<Button>().Where(button => button.Classes.Contains("stream")), button => Assert.False(button.IsEffectivelyEnabled));
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Pair_ShowsThePinWithALinkToSunshine() => Headless.Run(async () =>
    {
        var (setup, widget, window) = await ShowAsync(paired: false);
        Assert.False(window.Classed<Button>("apps").IsEffectivelyVisible);

        window.Click(Button(window, "pair"));

        var pin = setup.Moonlight.Started.Single().Arguments[3];
        Assert.Equal(pin, window.Classed<TextBlock>("pin").Text);
        Assert.True(window.Classed<Border>("pairing").IsEffectivelyVisible);
        window.Click(Button(window, "pinPage"));
        Assert.Equal("https://192.168.1.20:47990/pin", setup.Overlay.Urls.Single().AbsoluteUri);

        setup.Moonlight.Paired.Add(Address);
        setup.Moonlight.Started[0].End();
        await Headless.Until(() => !window.Classed<Border>("pairing").IsEffectivelyVisible, "the end of pairing");

        Assert.Equal("Paired with TOWER.", window.Classed<TextBlock>("noticeText").Text);
        Assert.True(window.Classed<Button>("apps").IsEffectivelyVisible);
        window.Click(Button(window, "dismiss"));
        Assert.False(window.Classed<Border>("notice").IsEffectivelyVisible);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Quit_AsksFirstAndOnlyForTheAppThatWasNamed() => Headless.Run(async () =>
    {
        var (setup, widget, window) = await ShowAsync(running: FakeMoonlight.SteamId);
        widget.Controller.QuitPoll = TimeSpan.FromMilliseconds(10);

        window.Click(Button(window, "quit"));
        Assert.Equal("Quit Steam Big Picture on TOWER?", window.Classed<TextBlock>("questionText").Text);
        Assert.Empty(setup.Moonlight.Started);
        window.Click(Button(window, "cancel"));
        Assert.False(window.Classed<Border>("question").IsEffectivelyVisible);

        // Another app runs by the time the user answers: the question goes away.
        window.Click(Button(window, "quit"));
        setup.Network.Up(Address, "uid-1", "TOWER", running: 881448767, announces: false);
        await widget.ViewModel.RefreshAsync(discover: false);
        Headless.Settle();
        Assert.False(window.Classed<Border>("question").IsEffectivelyVisible);
        Assert.Empty(setup.Moonlight.Started);

        window.Click(Button(window, "quit"));
        window.Click(Button(window, "confirm"));
        Assert.Equal(["quit", Address], setup.Moonlight.Started.Single().Arguments);
        setup.Network.Up(Address, "uid-1", "TOWER", announces: false);
        setup.Moonlight.Started[0].End();
        await Headless.Until(() => widget.Controller.Quitting is null, "the end of the app");
        Assert.False(Button(window, "quit").IsEffectivelyVisible);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Empty_PointsToTheSettings() => Headless.Run(async () =>
    {
        var setup = new Setup();
        var widget = await setup.StartAsync();
        var window = Headless.Show((Control)widget.View);

        window.Click(window.ButtonWith("Settings"));

        Assert.Equal(1, setup.Overlay.SettingsOpened);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task SettingsPage_AddsAndRemovesHosts() => Headless.Run(async () =>
    {
        var setup = new Setup();
        var widget = await setup.StartAsync();
        var window = Headless.Show(widget.SettingsPage.CreateView(), 640, 1400);

        window.Classed<TextBox>("newAddress").Text = "--help";
        window.Click(Button(window, "add"));
        Assert.True(window.Classed<TextBlock>("addProblem").IsEffectivelyVisible);
        Assert.Empty(setup.Store.Saved.Hosts);

        window.Classed<TextBox>("newName").Text = "Attic";
        window.Classed<TextBox>("newAddress").Text = "attic.lan, 192.168.1.40:48089";
        window.Click(Button(window, "add"));
        Assert.Equal(("Attic", "attic.lan, 192.168.1.40:48089"), (setup.Store.Saved.Hosts.Single().Name, setup.Store.Saved.Hosts.Single().Addresses));
        // Listed at once, and asked a moment after the typing stopped.
        Assert.Single(widget.Monitor.Entries);
        await Headless.Until(() => setup.Network.Asked.Contains("192.168.1.40:48089"), "the new host to be asked");

        window.Click(Button(window, "remove"));
        Assert.Empty(setup.Store.Saved.Hosts);
        await Headless.Until(() => widget.Monitor.Entries.Count == 0, "its removal");
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task SettingsPage_KeepsStreamSettingsAndMachines() => Headless.Run(async () =>
    {
        var setup = new Setup(Setup.Machine("tower", Address));
        setup.Network.Up(Address, "uid-1", "TOWER");
        var widget = await setup.StartAsync();
        var view = widget.SettingsPage.CreateView();
        var window = Headless.Show(view, 640, 2000);
        var page = (MoonlightSettingsPageViewModel)view.DataContext!;

        page.Defaults.Resolution.Selected = page.Defaults.Resolution.Options.Single(option => option.Value == "2560x1440");
        page.Defaults.Fps.Selected = page.Defaults.Fps.Options[^1];
        page.Defaults.Fps.Text = "75";
        page.Defaults.Bitrate = "40";
        page.Defaults.Codec.Selected = page.Defaults.Codec.Options.Single(option => option.Value == "AV1");
        page.Defaults.DisplayMode.Selected = page.Defaults.DisplayMode.Options.Single(option => option.Value == "windowed");
        page.Defaults.QuitAfter.Selected = page.Defaults.QuitAfter.Options.Single(option => option.Value == "no");

        var saved = setup.Store.Saved.Defaults;
        Assert.Equal(
            ["--resolution", "2560x1440", "--fps", "75", "--bitrate", "40000", "--video-codec", "AV1", "--display-mode", "windowed", "--no-quit-after"],
            saved.ToArguments());

        // What Moonlight does not take is shown and not saved.
        page.Defaults.Fps.Text = "1000";
        page.Defaults.Bitrate = "9999";
        Assert.True(page.Defaults.Fps.IsInvalid && page.Defaults.IsBitrateInvalid);
        Assert.Equal(40000, setup.Store.Saved.Defaults.BitrateKbps);

        window.Click(window.Classed<Button>("open"));
        var host = page.HostStreams.Single();
        host.Stream.Fps.Selected = host.Stream.Fps.Options.Single(option => option.Value == "120");
        Assert.Equal(120, setup.Store.Saved.HostStreams["machine:tower"].Fps);
        Assert.True(host.HasOwn);
        host.Stream.Fps.Selected = host.Stream.Fps.Options[0];
        Assert.Empty(setup.Store.Saved.HostStreams);

        window.Click(window.All<CheckBox>().Single());
        page.Machines.Single().OtherAddresses = "192.168.1.87";
        var kept = setup.Store.Saved.Machines.Single();
        Assert.Equal(("tower", true, "192.168.1.87"), (kept.MachineId, kept.IsHost, kept.OtherAddresses));
        window.Click(window.ButtonWith("Open Machines page"));
        Assert.Equal(1, setup.Overlay.MachinesOpened);

        // Read back, the page shows what was saved.
        var again = (MoonlightSettingsPageViewModel)widget.SettingsPage.CreateView().DataContext!;
        Assert.Equal("2560x1440", again.Defaults.Resolution.Value);
        Assert.Equal("1000", page.Defaults.Fps.Text);
        Assert.True(again.Machines.Single().IsHost);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Widget_IsCreatedFromWhatMeerkatOffers() => Headless.Run(async () =>
    {
        var setup = new Setup();
        var services = new ServiceCollection()
            .AddSingleton<IWidgetSettingsStore>(setup.Store)
            .AddSingleton<IOverlayState>(setup.Overlay)
            .AddSingleton<IOverlayCommands>(setup.Overlay)
            .AddSingleton(setup.Machines)
            .BuildServiceProvider();

        // Not started: that would ask the real network.
        var widget = ActivatorUtilities.CreateInstance<MoonlightWidget>(services);

        Assert.Equal(("moonlight", "Moonlight"), (widget.Id, widget.Title));
        _ = widget.SettingsPage.CreateView();
        Assert.Empty(widget.GetMachineActions(new WidgetMachine("tower", "tower", true)));
        Assert.Null(widget.Status);
        await widget.StopAsync(CancellationToken.None);
    });
}
