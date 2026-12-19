using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Meerkat.Abstractions;
using Meerkat.Plugins.Moonlight.Client;
using Meerkat.Plugins.Moonlight.Embedding;
using Meerkat.Plugins.Moonlight.Settings;
using Meerkat.Plugins.Moonlight.ViewModels;
using Meerkat.Plugins.Moonlight.Views;

namespace Meerkat.Plugins.Moonlight.Tests;

/// <summary>Streams shown in the tab: what Moonlight is told, the buttons and what is shown.</summary>
public class EmbeddedStreamTests
{
    private const string Key = "machine:tower";
    private const string Address = "192.168.1.20";

    private static async Task<(Setup Setup, MoonlightWidget Widget)> StartAsync(Action<MoonlightSettings>? settings = null)
    {
        var setup = new Setup(Setup.Machine("tower", Address)) { Windows = new FakeWindows(), Time = new ManualTime() };
        setup.Tick("tower");
        setup.Network.Up(Address, "uid-1", "TOWER");
        setup.Moonlight.Paired.Add(Address);
        if (settings is not null)
        {
            setup.Settings(settings);
        }

        var widget = await setup.StartAsync();
        await widget.Controller.CheckPairingAsync(CancellationToken.None);
        return (setup, widget);
    }

    // Moonlight shows its picture, and time passes until it has been taken.
    private static FakeWindow Appear(Setup setup, MoonlightWidget widget)
    {
        var started = setup.Moonlight.Started[^1];
        setup.Processes.Known[started.Id] = (1, "moonlight");
        var window = setup.Windows!.Add("TOWER - Moonlight", started.Id);
        Run(setup, widget, 2);
        return window;
    }

    private static void Run(Setup setup, MoonlightWidget widget, double seconds)
    {
        for (var tick = 0; tick < seconds * 10; tick++)
        {
            setup.Time!.Advance(TimeSpan.FromMilliseconds(100));
            widget.Controller.Tick();
        }

        Headless.Settle();
    }

    [Fact]
    public Task Stream_ForTheTabIsStartedOnTheXServerInAWindowWithAbsoluteMouse() => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync(settings => settings.Defaults = new() { Resolution = "1920x1080", DisplayMode = "fullscreen" });

        Assert.Null(widget.Controller.StartStream(Key, "Desktop"));

        var started = setup.Moonlight.Started.Single();
        Assert.Equal(["stream", Address, "Desktop", "--resolution", "1920x1080", "--display-mode", "windowed", "--absolute-mouse"], started.Arguments);
        Assert.Equal("x11", started.Environment!["SDL_VIDEODRIVER"]);
        Assert.Equal("x11", started.Environment["SDL_VIDEO_DRIVER"]);
        Assert.Equal("xcb", started.Environment["QT_QPA_PLATFORM"]);
        Assert.Null(started.Environment["WAYLAND_DISPLAY"]);
        Assert.True(started.Environment.ContainsKey("WAYLAND_DISPLAY"));
        Assert.Equal(16.0 / 9, widget.Controller.Picture!.AspectRatio);
        await widget.StopAsync(CancellationToken.None);
    });

    [Theory]
    [InlineData(false, null)]
    [InlineData(null, false)]
    [InlineData(true, false)]
    public Task Stream_InAWindowOfItsOwnIsStartedAsBefore(bool? forAll, bool? forHost) => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync(settings =>
        {
            settings.Defaults = new() { ShowInTab = forAll };
            if (forHost is not null)
            {
                settings.HostStreams[Key] = new() { ShowInTab = forHost };
            }
        });

        Assert.Null(widget.Controller.StartStream(Key, "Desktop"));

        Assert.Equal(["stream", Address, "Desktop"], setup.Moonlight.Started.Single().Arguments);
        Assert.Null(setup.Moonlight.Started.Single().Environment);
        Assert.Null(widget.Controller.Picture);
        Assert.Empty(setup.Windows!.Holders);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Stream_FallsBackToAWindowAndSaysSoWhenNothingCanHoldIt() => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync();
        setup.Windows!.RefusesHolder = true;

        Assert.Null(widget.Controller.StartStream(Key, "Desktop"));

        Assert.Equal(["stream", Address, "Desktop"], setup.Moonlight.Started.Single().Arguments);
        Assert.Null(widget.Controller.Picture);
        Assert.Contains("cannot be shown in the tab", widget.Controller.NoticeFor(Key)!.Text);
        await widget.StopAsync(CancellationToken.None);
    });

    // Where Meerkat does not run on an X server, as on Windows, the picture is always in a window of Moonlight:
    // the stream is started as before, without anything of the X server, and nothing is said to be wrong.
    [Theory]
    [InlineData(null)]
    [InlineData(true)]
    public Task Stream_WhereThereIsNoXServerIsInAWindowOfItsOwn(bool? showInTab) => Headless.Run(async () =>
    {
        var setup = new Setup(Setup.Machine("tower", Address));
        setup.Tick("tower");
        setup.Network.Up(Address, "uid-1", "TOWER");
        setup.Moonlight.Paired.Add(Address);
        setup.Settings(settings => settings.Defaults = new() { ShowInTab = showInTab });
        var widget = await setup.StartAsync();
        await widget.Controller.CheckPairingAsync(CancellationToken.None);

        Assert.Null(widget.Controller.StartStream(Key, "Desktop"));

        Assert.Equal(["stream", Address, "Desktop"], setup.Moonlight.Started.Single().Arguments);
        Assert.Null(setup.Moonlight.Started.Single().Environment);
        Assert.Null(widget.Controller.Picture);
        Assert.NotNull(widget.Controller.Stream);
        Assert.Null(widget.Controller.NoticeFor(Key));
        await widget.StopAsync(CancellationToken.None);
    });

    // On Windows there is no X server: the real embedding has to say so, and the stream goes on in a window
    // of its own, with the real list of processes at hand.
    [Fact]
    public Task Stream_OnWindowsIsInAWindowOfItsOwn() => Headless.Run(async () =>
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var embedding = StreamEmbedding.OfThisComputer();
        Assert.Null(embedding.Windows.Value);
        var setup = new Setup(Setup.Machine("tower", Address)) { Embedding = embedding };
        setup.Tick("tower");
        setup.Network.Up(Address, "uid-1", "TOWER");
        setup.Moonlight.Paired.Add(Address);
        var widget = await setup.StartAsync();
        await widget.Controller.CheckPairingAsync(CancellationToken.None);

        Assert.Null(widget.Controller.StartStream(Key, "Desktop"));

        Assert.Equal(["stream", Address, "Desktop"], setup.Moonlight.Started.Single().Arguments);
        Assert.Null(widget.Controller.Picture);
        var page = (MoonlightSettingsPageViewModel)widget.SettingsPage.CreateView().DataContext!;
        Assert.Equal("In a window of its own", page.Defaults.Place.Options[0].Label);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Stream_KeepsOneHolderForAllItsStreams() => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync();

        widget.Controller.StartStream(Key, "Desktop");
        setup.Moonlight.Started[0].End();
        await Headless.Until(() => widget.Controller.Stream is null);
        widget.Controller.StartStream(Key, "Desktop");

        Assert.Single(setup.Windows!.Holders);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Ending_WithoutAPictureExplainsError503() => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync();
        widget.Controller.StartStream(Key, "Desktop");

        setup.Moonlight.Started[0].End();
        await Headless.Until(() => widget.Controller.Stream is null);

        var notice = widget.Controller.NoticeFor(Key)!;
        Assert.True(notice.IsError);
        Assert.Contains("without showing a picture of Desktop", notice.Text);
        Assert.Contains("503", notice.Text);
        Assert.Contains("one stream at a time", notice.Text);
        Assert.Null(widget.Controller.Picture);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Ending_AfterThePictureSaysNothing() => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync();
        widget.Controller.StartStream(Key, "Desktop");
        var window = Appear(setup, widget);

        setup.Windows!.All.Remove(window.Id);
        setup.Moonlight.Started[0].End();
        await Headless.Until(() => widget.Controller.Stream is null);

        Assert.Null(widget.Controller.NoticeFor(Key));
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Disconnect_AsksTheWindowToCloseAndInsistsIfItDoesNot() => Headless.Run(async () =>
    {
        var setup = new Setup(Setup.Machine("tower", Address)) { Windows = new FakeWindows() };
        setup.Tick("tower");
        setup.Network.Up(Address, "uid-1", "TOWER");
        setup.Moonlight.Paired.Add(Address);
        var widget = await setup.StartAsync();
        await widget.Controller.CheckPairingAsync(CancellationToken.None);
        widget.Controller.CloseGrace = TimeSpan.FromMilliseconds(30);
        widget.Controller.StartStream(Key, "Desktop");
        var program = setup.Moonlight.Started[0];
        setup.Processes.Known[program.Id] = (1, "moonlight");
        var window = setup.Windows!.Add("TOWER - Moonlight", program.Id);
        program.IgnoresTerminate = true;
        await Headless.Until(
            () =>
            {
                widget.Controller.Tick();
                return widget.Controller.Picture!.State == PictureState.Inside;
            },
            "the picture");

        widget.Controller.Disconnect();

        Assert.Equal([window.Id], setup.Windows.AskedToClose);
        Assert.False(program.WasTerminated);
        await Headless.Until(() => program.WasKilled, "the program to be killed");
        Assert.True(program.WasTerminated);
        await Headless.Until(() => widget.Controller.Stream is null);
        Assert.Null(widget.Controller.NoticeFor(Key));
        Assert.False(widget.Controller.IsDisconnecting);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Disconnect_BeforeThereIsAPictureEndsMoonlight() => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync();
        widget.Controller.StartStream(Key, "Desktop");

        widget.Controller.Disconnect();

        Assert.True(setup.Moonlight.Started[0].WasTerminated);
        await Headless.Until(() => widget.Controller.Stream is null);
        Assert.Null(widget.Controller.NoticeFor(Key));
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Stop_GivesTheWindowBackBeforeItReturnsAndTheStreamGoesOn() => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync();
        widget.Controller.StartStream(Key, "Desktop");
        var window = Appear(setup, widget);
        Assert.Equal(widget.Controller.Picture!.Holder, window.Parent);

        var stopped = widget.StopAsync(CancellationToken.None);

        Assert.True(window is { IsManaged: true, IsMapped: true });
        await stopped;
        Assert.False(setup.Moonlight.Started[0].WasTerminated);
        Assert.NotNull(widget.Controller.Stream);

        // Switched on again, the stream is still known and can be fetched back.
        await widget.StartAsync(CancellationToken.None);
        Assert.True(widget.ViewModel.Picture.CanPopIn);
        widget.ViewModel.Picture.PopInCommand.Execute(null);
        Run(setup, widget, 1);
        Assert.Equal(widget.Controller.Picture.Holder, window.Parent);
        await widget.StopAsync(CancellationToken.None);
    });

    [Theory]
    [InlineData(null)]
    [InlineData(true)]
    public Task StreamInAWindow_IsAWindowThatCanBeMovedAndNoTabIsChosen(bool? showInTab) => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync(settings => settings.Defaults = new() { ShowInTab = showInTab, DisplayMode = "fullscreen" });
        var action = widget.GetMachineActions(new WidgetMachine("tower", "tower", true)).Single(offered => offered.Id == "stream-window");
        Assert.Null(action.Confirm!(new WidgetMachineChoice("Desktop", "Desktop", null)));

        var result = await action.Run(new WidgetMachineChoice("Desktop", "Desktop", null), CancellationToken.None);

        Assert.Equal(WidgetActionResult.Success("Moonlight is streaming Desktop in a window of its own."), result);
        var started = setup.Moonlight.Started.Single();
        Assert.Equal(["stream", Address, "Desktop", "--display-mode", "windowed", "--absolute-mouse"], started.Arguments);
        Assert.Equal("x11", started.Environment!["SDL_VIDEODRIVER"]);
        Assert.Null(widget.Controller.Picture);
        Assert.Empty(setup.Windows!.Holders);
        Assert.Empty(setup.Overlay.Shown);
        Assert.NotNull(widget.Controller.Stream);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task StreamInAWindow_AsksFirstWhereTheAppEndsWithTheStream() => Headless.Run(async () =>
    {
        var (_, widget) = await StartAsync(settings => settings.HostStreams[Key] = new() { QuitAfter = true });
        var action = widget.GetMachineActions(new WidgetMachine("tower", "tower", true)).Single(offered => offered.Id == "stream-window");

        var asked = action.Confirm!(new WidgetMachineChoice("Desktop", "Desktop", null));

        Assert.Equal("Stream Desktop and end it with the stream?", asked!.Question);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task StreamInAWindow_WithoutAnXServerIsAWindowAndNotTheWholeScreen() => Headless.Run(async () =>
    {
        var setup = new Setup(Setup.Machine("tower", Address));
        setup.Tick("tower");
        setup.Network.Up(Address, "uid-1", "TOWER");
        setup.Moonlight.Paired.Add(Address);
        var widget = await setup.StartAsync();
        await widget.Controller.CheckPairingAsync(CancellationToken.None);

        Assert.Null(widget.Controller.StartStream(Key, "Desktop", inOwnWindow: true));

        Assert.Equal(["stream", Address, "Desktop", "--display-mode", "windowed"], setup.Moonlight.Started.Single().Arguments);
        Assert.Null(setup.Moonlight.Started.Single().Environment);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task MachineAction_OpensTheTabForAPictureShownThere() => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync();
        var action = widget.GetMachineActions(new WidgetMachine("tower", "tower", true)).Single(offered => offered.Id == "stream");

        await action.Run(new WidgetMachineChoice("Desktop", "Desktop", null), CancellationToken.None);

        Assert.Equal([MoonlightWidget.WidgetId], setup.Overlay.Shown);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Tab_ShowsTheStreamWithItsButtons() => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync();
        var window = Headless.Show(widget.View, 592, 900);
        var view = window.All<PictureView>().Single();
        Assert.False(view.IsEffectivelyVisible);

        widget.Controller.StartStream(Key, "Desktop");
        Headless.Settle();

        Assert.True(view.IsEffectivelyVisible);
        Assert.NotNull(view.Host);
        Assert.Equal("Desktop · tower", window.Classed<TextBlock>("pictureTitle").Text);
        Assert.Equal("Waiting for the picture of Moonlight …", window.Classed<TextBlock>("pictureMessage").Text);
        Assert.Equal("Streaming Desktop in this tab.", window.Classed<TextBlock>("streaming").Text);
        Assert.False(window.Classed<TextBlock>("keyHint").IsEffectivelyVisible);

        Run(setup, widget, 21);
        Assert.Contains("503", window.Classed<TextBlock>("pictureMessage").Text);

        var picture = Appear(setup, widget);
        Assert.True(window.Classed<TextBlock>("keyHint").IsEffectivelyVisible);

        window.Click(window.Classed<Button>("popOut"));
        Assert.True(picture is { IsManaged: true, IsMapped: true });
        Assert.Equal("The stream is in a window of its own.", window.Classed<TextBlock>("ownWindow").Text);
        Assert.False(window.All<AspectPanel>().Single().IsEffectivelyVisible);
        Assert.StartsWith("Streaming Desktop to this computer.", window.Classed<TextBlock>("streaming").Text);
        Assert.False(window.Classed<Button>("popOut").IsEffectivelyVisible);

        window.Click(window.Classed<Button>("popIn"));
        Run(setup, widget, 1);
        Assert.Equal(widget.Controller.Picture!.Holder, picture.Parent);

        window.Click(window.Classed<Button>("disconnect"));
        Assert.Equal([picture.Id], setup.Windows!.AskedToClose);
        Assert.Equal("Disconnecting …", widget.ViewModel.Picture.Message);
        Assert.False(window.Classed<Button>("disconnect").IsEffectivelyEnabled);

        setup.Windows.All.Remove(picture.Id);
        setup.Moonlight.Started[0].End();
        await Headless.Until(() => !view.IsEffectivelyVisible, "the end of the stream");
        Assert.Null(view.Host);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Disconnect_AsksFirstWhereTheAppEndsWithTheStream() => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync(settings => settings.Defaults = new() { QuitAfter = true });
        var window = Headless.Show(widget.View, 592, 900);
        widget.Controller.StartStream(Key, "Desktop");
        var picture = Appear(setup, widget);

        window.Click(window.Classed<Button>("disconnect"));

        Assert.Empty(setup.Windows!.AskedToClose);
        Assert.Contains("Desktop ends on tower", window.Classed<TextBlock>("disconnectText").Text);
        window.Click(window.Classed<Button>("cancelDisconnect"));
        Assert.False(window.Classed<Border>("disconnectQuestion").IsEffectivelyVisible);
        window.Click(window.Classed<Button>("disconnect"));
        window.Click(window.Classed<Button>("confirmDisconnect"));
        Assert.Equal([picture.Id], setup.Windows.AskedToClose);
        await widget.StopAsync(CancellationToken.None);
    });

    [Theory]
    [InlineData(592, 900)]
    [InlineData(1200, 900)]
    [InlineData(1200, 500)]
    public Task Tab_KeepsTheShapeOfThePictureAndFollowsTheWidth(double width, double height) => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync(settings => settings.Defaults = new() { Resolution = "1920x1200" });
        var window = Headless.Show(widget.View, width, height);

        widget.Controller.StartStream(Key, "Desktop");
        Headless.Settle();

        var area = window.All<AspectPanel>().Single().Bounds;
        Assert.Equal(1.6, area.Width / area.Height, 2);
        Assert.True(area.Height <= height);
        Assert.True(Math.Abs(area.Width - width) < 1 || area.Height > height - 100, $"{area} in {width}x{height}");

        window.Width = width - 100;
        Headless.Settle();
        var narrower = window.All<AspectPanel>().Single().Bounds;
        Assert.Equal(1.6, narrower.Width / narrower.Height, 2);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Panel_ThatSlidesOrFadesIsNotAtRest() => Headless.Run(() =>
    {
        var child = new Border();
        var panel = new Border { Child = child };
        var window = Headless.Show(panel);
        Assert.True(PictureView.IsAtRest(child));

        var slide = new TranslateTransform();
        panel.RenderTransform = slide;
        Assert.True(PictureView.IsAtRest(child));
        slide.X = 120;
        Assert.False(PictureView.IsAtRest(child));
        slide.X = 0;
        panel.Opacity = 0.4;
        Assert.False(PictureView.IsAtRest(child));
        window.Close();
    });

    [Fact]
    public Task Picture_LeavesAsSoonAsThePanelCloses() => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync();
        widget.Controller.StartStream(Key, "Desktop");
        Assert.True(widget.ViewModel.Picture.IsPanelOpen);

        setup.Overlay.Set(isVisible: true, isPanelOpen: false);
        Assert.False(widget.ViewModel.Picture.IsPanelOpen);
        setup.Overlay.Set(isVisible: false, isPanelOpen: true);
        Assert.False(widget.ViewModel.Picture.IsPanelOpen);
        setup.Overlay.Set(isVisible: true, isPanelOpen: true);
        Assert.True(widget.ViewModel.Picture.IsPanelOpen);
        await widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task SettingsPage_KeepsWhereThePictureIsShown() => Headless.Run(async () =>
    {
        var (setup, widget) = await StartAsync();
        var view = widget.SettingsPage.CreateView();
        var window = Headless.Show(view, 640, 2400);
        var page = (MoonlightSettingsPageViewModel)view.DataContext!;
        Assert.Equal("In the tab", page.Defaults.Place.Options[0].Label);
        Assert.Contains("X server", window.Classed<TextBlock>("pictureHint").Text);

        page.Defaults.Place.Selected = page.Defaults.Place.Options.Single(option => option.Value == "window");

        Assert.False(setup.Store.Saved.Defaults.ShowInTab);
        Assert.Empty(setup.Store.Saved.Defaults.ToArguments());
        window.Close();

        var elsewhere = new Setup();
        var other = await elsewhere.StartAsync();
        var without = (MoonlightSettingsPageViewModel)other.SettingsPage.CreateView().DataContext!;
        Assert.Equal("In a window of its own", without.Defaults.Place.Options[0].Label);
        await widget.StopAsync(CancellationToken.None);
        await other.StopAsync(CancellationToken.None);
    });
}
