using Meerkat.Abstractions;
using Meerkat.Plugins.Moonlight.Settings;

namespace Meerkat.Plugins.Moonlight.Tests;

/// <summary>Streaming, pairing, quitting and what is offered for machines.</summary>
public class ControllerTests
{
    private const string Key = "machine:tower";
    private const string Address = "192.168.1.20";

    private static async Task<(Setup Setup, MoonlightWidget Widget)> StartAsync(bool paired = true, int running = 0)
    {
        var setup = new Setup(Setup.Machine("tower", Address));
        setup.Tick("tower");
        setup.Network.Up(Address, "uid-1", "TOWER", running: running);
        if (paired)
        {
            setup.Moonlight.Paired.Add(Address);
        }

        var widget = await setup.StartAsync();
        await widget.Controller.CheckPairingAsync(CancellationToken.None);
        return (setup, widget);
    }

    private static IReadOnlyList<WidgetMachineAction> Offered(MoonlightWidget widget, bool isOnline = true, string machine = "tower") =>
        widget.GetMachineActions(new WidgetMachine(machine, machine, isOnline));

    [Fact]
    public Task Stream_UsesTheSettingsOfTheHostOverTheDefaults() => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync();
        setup.Settings(settings =>
        {
            settings.Defaults = new() { Resolution = "1920x1080", Fps = 60 };
            settings.HostStreams[Key] = new() { Fps = 120, QuitAfter = true };
        });
        await widget.ViewModel.RefreshAsync(discover: false);

        Assert.Null(widget.Controller.StartStream(Key, "Desktop"));

        Assert.Equal(["stream", Address, "Desktop", "--resolution", "1920x1080", "--fps", "120", "--quit-after"], setup.Moonlight.Started.Single().Arguments);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Stream_IsInTheStatusBarWhileItRunsAndNoSecondOneStarts() => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync();
        var changes = 0;
        widget.StatusChanged += (_, _) => changes++;
        Assert.Null(widget.Status);

        Assert.Null(widget.Controller.StartStream(Key, "Desktop"));

        Assert.Equal(new WidgetStatus("Stream", "Desktop", WidgetSeverity.Ok), widget.Status);
        Assert.Contains("is running", widget.Controller.StartStream(Key, "Desktop"));
        Assert.Single(setup.Moonlight.Started);

        setup.Moonlight.Started[0].End();
        await Headless.Until(() => widget.Status is null, "the end of the stream");
        Assert.Null(widget.Controller.NoticeFor(Key));
        Assert.Equal(2, changes);
        Assert.Empty(((IOverlayWidget)widget).Alerts);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Stream_ThatFailsIsSaidAndOneIsLeftAloneWhenTheWidgetStops() => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync();
        widget.Controller.StartStream(Key, "Desktop");
        setup.Moonlight.Started[0].End(1);
        await Headless.Until(() => widget.Controller.NoticeFor(Key) is not null, "the notice");
        Assert.Equal("Moonlight ended with code 1 while streaming Desktop. " + MoonlightController.OneStreamOnly, widget.Controller.NoticeFor(Key)!.Text);

        widget.Controller.StartStream(Key, "Desktop");
        await widget.StopAsync(CancellationToken.None);

        Assert.False(setup.Moonlight.Started[1].WasKilled);
    });

    [Fact]
    public Task Pairing_ShowsThePinAndAsksMoonlightWhatCameOfIt() => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync(paired: false);

        var pairing = widget.Controller.PairAsync(Key, CancellationToken.None);

        var started = setup.Moonlight.Started.Single();
        var pin = widget.Controller.Pairing!.Pin;
        Assert.Equal(["pair", Address, "--pin", pin], started.Arguments);
        Assert.Equal("https://192.168.1.20:47990/pin", widget.Controller.Pairing.PinPage.AbsoluteUri);

        setup.Moonlight.Paired.Add(Address);
        started.End();
        await pairing;

        Assert.Null(widget.Controller.Pairing);
        Assert.Equal(new HostNotice("Paired with tower."), widget.Controller.NoticeFor(Key));
        Assert.True(widget.Monitor.Find(Key)!.Paired);
        Assert.Empty(setup.Store.SecretsUsed);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Pairing_ThatWasNotCompletedOrCancelledSaysSo() => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync(paired: false);

        var pairing = widget.Controller.PairAsync(Key, CancellationToken.None);
        setup.Moonlight.Started[0].End();
        await pairing;
        Assert.True(widget.Controller.NoticeFor(Key)!.IsError);
        Assert.False(widget.Monitor.Find(Key)!.Paired);

        var cancelled = widget.Controller.PairAsync(Key, CancellationToken.None);
        widget.Controller.CancelPairing();
        await cancelled;
        Assert.True(setup.Moonlight.Started[1].WasKilled);
        Assert.Equal("Pairing cancelled.", widget.Controller.NoticeFor(Key)!.Text);
        Assert.Null(widget.Controller.Pairing);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task SwitchedOffWhilePairing_NothingIsWaitedForAfterwards() => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync(paired: false);
        using var cancellation = new CancellationTokenSource();
        var pairing = widget.Controller.PairAsync(Key, cancellation.Token);

        await widget.StopAsync(CancellationToken.None);
        cancellation.Cancel();
        setup.Moonlight.Started[0].End();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pairing);
        Assert.Null(widget.Controller.Pairing);
        Assert.False(setup.Moonlight.Started[0].WasKilled);
    });

    [Fact]
    public Task Quit_SaysWhatTheHostSaysAfterwards() => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync(running: FakeMoonlight.SteamId);
        widget.Controller.QuitPoll = TimeSpan.FromMilliseconds(10);

        var quitting = widget.Controller.QuitAsync(Key, CancellationToken.None);
        Assert.Equal(["quit", Address], setup.Moonlight.Started.Single().Arguments);
        Assert.Equal(Key, widget.Controller.Quitting);
        setup.Network.Up(Address, "uid-1", "TOWER", announces: false);
        setup.Moonlight.Started[0].End();
        await quitting;

        Assert.Equal(new HostNotice("Steam Big Picture on tower was ended."), widget.Controller.NoticeFor(Key));
        Assert.False(widget.Monitor.Find(Key)!.IsBusy);
        Assert.Null(widget.Controller.Quitting);

        // And one that stays.
        setup.Network.Up(Address, "uid-1", "TOWER", running: 1, announces: false);
        await widget.ViewModel.RefreshAsync(discover: false);
        quitting = widget.Controller.QuitAsync(Key, CancellationToken.None);
        setup.Moonlight.Started[1].End();
        await quitting;
        Assert.True(widget.Controller.NoticeFor(Key)!.IsError);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Machine_ThatIsAHostOffersToStreamAnApp() => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync(running: FakeMoonlight.SteamId);

        var action = Offered(widget)[0];
        Assert.Equal(["stream", "stream-window"], Offered(widget).Select(offered => offered.Id));
        Assert.Equal(("stream", "Stream …", false), (action.Id, action.Title, action.ShowOnOfflineCard));
        Assert.Empty(Offered(widget, machine: "other"));

        var choices = await action.Chooser!.Load(CancellationToken.None);
        Assert.Equal(["Desktop", "Steam Big Picture"], choices.Choices.Select(choice => choice.Title));
        Assert.Equal("running", choices.Choices[1].Hint);
        Assert.Contains("Moonlight asks before it ends it", choices.Text);
        Assert.Null(action.Confirm);

        var result = await action.Run(choices.Choices[0], CancellationToken.None);
        Assert.Equal(WidgetActionResult.Success("Moonlight is streaming Desktop."), result);
        Assert.Equal(["stream", Address, "Desktop"], setup.Moonlight.Started.Single().Arguments);
        Assert.False((await action.Run(choices.Choices[0], CancellationToken.None)).Succeeded);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Machine_ThatDoesNotAnswerOthersButIsAHostOffersItOnItsCard() => Headless.Run(async () =>
    {
        var (_, widget) = await StartAsync();

        // One way to stream is enough there.
        Assert.Equal([true, false], Offered(widget, isOnline: false).Select(offered => offered.ShowOnOfflineCard));
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Machine_OffersNothingWhileTheHostIsOffNotPairedOrTheWidgetIsOff() => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync();
        var changes = 0;
        widget.StatusChanged += (_, _) => changes++;

        setup.Network.Down(Address);
        await widget.ViewModel.RefreshAsync(discover: true);
        Assert.Empty(Offered(widget));
        Assert.Equal(1, changes);

        // Nothing changed, so nothing is announced.
        await widget.ViewModel.RefreshAsync(discover: true);
        Assert.Equal(1, changes);
        await widget.StopAsync(CancellationToken.None);

        var (_, unpaired) = await StartAsync(paired: false);
        Assert.Empty(Offered(unpaired));
        await unpaired.StopAsync(CancellationToken.None);

        var (_, stopped) = await StartAsync();
        await stopped.StopAsync(CancellationToken.None);
        Assert.Empty(Offered(stopped));
    });

    [Fact]
    public Task WithoutMoonlight_NothingIsOfferedButHostsAreListed() => Headless.Run(async () =>
    {
        var setup = new Setup(Setup.Machine("tower", Address)) { Program = null };
        setup.Network.Up(Address, "uid-1", "TOWER");

        var widget = await setup.StartAsync();
        widget.ViewModel.SetAttached(true);
        await widget.ViewModel.RefreshAsync(discover: true);

        Assert.True(widget.ViewModel.IsMoonlightMissing);
        Assert.True(widget.ViewModel.Hosts.Single().IsOnline);
        Assert.False(widget.ViewModel.Hosts.Single().CanPair);
        Assert.Empty(Offered(widget));
        Assert.Empty(setup.Moonlight.Listed);
        await widget.StopAsync(CancellationToken.None);
    });
}
