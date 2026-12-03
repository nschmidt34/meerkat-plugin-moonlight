using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Meerkat.Plugins.Moonlight.Settings;

namespace Meerkat.Plugins.Moonlight.Tests;

/// <summary>
/// Pictures of the tab and the settings page with invented hosts. They are made only when the environment
/// variable MOONLIGHT_SHOTS names a folder for them. A picture of a stream in the tab cannot be drawn here,
/// as it is a window of another program; for that, run Meerkat on a virtual X server with tests/stand-in.
/// </summary>
public class Screenshots
{
    private const string Pc = "192.168.1.20";
    private const string MediaPc = "192.168.1.31";

    // The width of the page in the panel at its usual and at its narrowest size.
    private const double Usual = 592;
    private const double Narrow = 432;

    private static readonly string? Folder = Environment.GetEnvironmentVariable("MOONLIGHT_SHOTS");

    private static async Task<(Setup Setup, MoonlightWidget Widget)> StartAsync()
    {
        var setup = new Setup(Setup.Machine("gaming-pc", Pc));
        setup.Settings(settings => settings.Hosts.Add(new AddedHost { Id = "attic", Name = "Attic", Addresses = "attic.lan" }));
        setup.Tick("gaming-pc");
        setup.Network.Up(Pc, "uid-pc", "DESKTOP-9", "AA:BB:CC:00:11:22", FakeMoonlight.SteamId);
        setup.Network.Up(MediaPc, "uid-media", "mediapc");
        setup.Moonlight.Paired.Add(Pc);
        var widget = await setup.StartAsync();
        await widget.Controller.CheckPairingAsync(CancellationToken.None);
        return (setup, widget);
    }

    private static Window Page(Control content, double width)
    {
        var page = new Border { Padding = new(16, 12), Child = content };
        page[!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Overlay.SurfaceSolid");
        var window = new Window { Content = page, Width = width + 32, SizeToContent = SizeToContent.Height };
        window.Show();
        Headless.Settle();
        return window;
    }

    private static Window Tab(MoonlightWidget widget, double width = Usual) =>
        Page(new StackPanel { Spacing = 12, Children = { widget.HeaderView!, widget.View } }, width);

    private static void Save(Window window, string name, bool close = true)
    {
        Headless.Settle();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Headless.Settle();
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Nothing was drawn.");
        frame.Save(Path.Combine(Folder!, name + ".png"), new PngBitmapEncoderOptions());
        if (close)
        {
            window.Close();
        }
    }

    private static T First<T>(Window window, string style)
        where T : Control => window.All<T>().First(control => control.Classes.Contains(style) && control.IsEffectivelyVisible);

    [Fact]
    public Task Tab_Pictures() => Headless.Run(async () =>
    {
        if (Folder is null)
        {
            return;
        }

        Directory.CreateDirectory(Folder);
        foreach (var (name, width) in new[] { ("01-hosts", Usual), ("02-hosts-narrow", Narrow) })
        {
            var (_, widget) = await StartAsync();
            var window = Tab(widget, width);
            window.Click(First<Button>(window, "apps"));
            Save(window, name);
            await widget.StopAsync(CancellationToken.None);
        }

        var (setup, pairing) = await StartAsync();
        var view = Tab(pairing);

        // The host that only announced itself is allowed first; then it can be paired.
        view.Click(First<Button>(view, "allow"));
        await Headless.Until(() => pairing.Monitor.Entries.All(entry => !entry.IsOnline || entry.Paired is not null), "the answer of Moonlight");
        view.Click(First<Button>(view, "pair"));
        Save(view, "03-pairing");
        pairing.Controller.CancelPairing();
        await pairing.StopAsync(CancellationToken.None);

        var (_, quitting) = await StartAsync();
        view = Tab(quitting);
        view.Click(First<Button>(view, "quit"));
        Save(view, "04-quit-question");
        await quitting.StopAsync(CancellationToken.None);

        var (streaming, running) = await StartAsync();
        view = Tab(running);
        view.Click(First<Button>(view, "apps"));
        view.Click(First<Button>(view, "stream"));
        Save(view, "05-streaming", close: false);
        streaming.Moonlight.Started[0].End(1);
        await Headless.Until(() => running.Status is null);
        Save(view, "06-stream-failed");
        await running.StopAsync(CancellationToken.None);

        var none = new Setup { Program = null };
        var empty = await none.StartAsync();
        Save(Tab(empty), "07-nothing-found");
        await empty.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Settings_Pictures() => Headless.Run(async () =>
    {
        if (Folder is null)
        {
            return;
        }

        Directory.CreateDirectory(Folder);
        var (setup, widget) = await StartAsync();

        // As on a computer where the picture can be shown in the tab.
        setup.Windows = new FakeWindows();
        setup.Settings(settings =>
        {
            settings.Defaults = new() { Resolution = "1920x1080", Fps = 60, BitrateKbps = 20000, Codec = "HEVC" };
            settings.HostStreams["machine:gaming-pc"] = new() { Resolution = "2560x1440", Fps = 120 };
            settings.Machines.Single().IsHost = true;
            settings.Machines.Single().OtherAddresses = "192.168.1.87";
        });
        await widget.ViewModel.RefreshAsync(discover: true);
        var view = widget.SettingsPage.CreateView();
        view.VerticalAlignment = VerticalAlignment.Top;
        var window = Page(view, Usual);
        window.Click(First<Button>(window, "open"));
        Save(window, "08-settings");
        await widget.StopAsync(CancellationToken.None);
    });
}
