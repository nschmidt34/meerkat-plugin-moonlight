using Meerkat.Plugins.Moonlight.Client;
using Meerkat.Plugins.Moonlight.Hosts;
using Meerkat.Plugins.Moonlight.Settings;

namespace Meerkat.Plugins.Moonlight.Tests;

public class ClientTests
{
    [Theory]
    [InlineData("tower", "tower")]
    [InlineData("  Tower.local. ", "Tower.local")]
    [InlineData("gaming_pc", "gaming_pc")]
    [InlineData("192.168.1.20", "192.168.1.20")]
    [InlineData("192.168.1.20:47989", "192.168.1.20")]
    [InlineData("192.168.1.20:48089", "192.168.1.20:48089")]
    [InlineData("fe80::1", "fe80::1")]
    [InlineData("[fd00::5]:48089", "[fd00::5]:48089")]
    public void HostAddress_IsTaken(string text, string expected) => Assert.Equal(expected, HostAddress.TryParse(text)?.Text);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-h")]
    [InlineData("--help")]
    [InlineData("tower; reboot")]
    [InlineData("tower app")]
    [InlineData("$(id)")]
    [InlineData("user@tower")]
    [InlineData("tower/path")]
    [InlineData("tower?x=1")]
    [InlineData("tower#x")]
    [InlineData("http://tower")]
    [InlineData("tower:0")]
    [InlineData("tower:65535")]
    [InlineData("tower:abc")]
    [InlineData("tower\n")]
    [InlineData("fe80::1%eth0")]
    [InlineData("[tower]")]
    [InlineData("a..b")]
    public void HostAddress_IsRefused(string? text) =>
        // A line end around a name is trimmed away, which leaves a plain name.
        Assert.Equal(text == "tower\n" ? "tower" : null, HostAddress.TryParse(text)?.Text);

    [Fact]
    public void HostAddress_NamesTheAddressesOfSunshine()
    {
        var host = HostAddress.TryParse("192.168.1.20")!;

        Assert.Equal("http://192.168.1.20:47989/serverinfo?uniqueid=0123456789ABCDEF", host.ServerInfo.AbsoluteUri);
        Assert.Equal("https://192.168.1.20:47990/pin", host.PinPage.AbsoluteUri);
        Assert.Equal("https://[fd00::5]:48090/pin", HostAddress.TryParse("[fd00::5]:48089")!.PinPage.AbsoluteUri);
    }

    [Theory]
    [InlineData("Desktop", true)]
    [InlineData("Some Game 3: \"Deluxe\" & $HOME", true)]
    [InlineData("--quit-after", false)]
    [InlineData("-x", false)]
    [InlineData("two\nlines", false)]
    [InlineData(" ", false)]
    [InlineData(null, false)]
    public void AppName_IsCheckedBeforeItReachesACommandLine(string? name, bool isTaken) => Assert.Equal(isTaken, Names.IsAppName(name));

    [Fact]
    public void StreamSettings_BecomeTheOptionsMoonlightKnows()
    {
        var settings = new StreamSettings { Resolution = "2560x1440", Fps = 120, BitrateKbps = 40000, Codec = "HEVC", DisplayMode = "borderless", QuitAfter = true };

        Assert.Equal(
            ["--resolution", "2560x1440", "--fps", "120", "--bitrate", "40000", "--video-codec", "HEVC", "--display-mode", "borderless", "--quit-after"],
            settings.ToArguments());
        Assert.Equal(["--no-quit-after"], new StreamSettings { QuitAfter = false }.ToArguments());
        Assert.Empty(new StreamSettings().ToArguments());
    }

    [Fact]
    public void StreamSettings_LeaveOutWhatMoonlightDoesNotTake() => Assert.Empty(
        new StreamSettings { Resolution = "1920x1080 --help", Fps = 5, BitrateKbps = 100, Codec = "VP9", DisplayMode = "--" }.ToArguments());

    [Fact]
    public void StreamSettings_OfAHostComeBeforeTheDefaults()
    {
        var defaults = new StreamSettings { Resolution = "1920x1080", Fps = 60, QuitAfter = true };

        var effective = defaults.OverriddenBy(new StreamSettings { Fps = 120, QuitAfter = false });

        Assert.Equal(["--resolution", "1920x1080", "--fps", "120", "--no-quit-after"], effective.ToArguments());
        Assert.Equal(defaults.ToArguments(), defaults.OverriddenBy(null).ToArguments());
    }

    [Theory]
    [InlineData("40", 40000)]
    [InlineData("12.5", 12500)]
    [InlineData("0.5", 500)]
    [InlineData("0.4", null)]
    [InlineData("501", null)]
    [InlineData("fast", null)]
    [InlineData("1,000", null)]
    public Task Bitrate_IsTypedInMegabits(string text, int? kilobits) => Headless.Run(() => Assert.Equal(kilobits, StreamSettingsViewModel.ParseBitrate(text)));

    [Fact]
    public void Apps_AreReadFromTheListAsMoonlightPrintsIt()
    {
        var output = FakeMoonlight.Header
            + "\"Desktop\",1,false,false,false,false,\"file:/a.png\"\r\n"
            + "\"Say \"\"hi\"\", then,2,true\",3,false,false,false,false,\"file:/b.png\"\n"
            + "\"Hidden one\",4,false,false,true,false,\"file:/c.png\"\n"
            + "\"--help\",5,false,false,false,false,\"file:/d.png\"\n"
            + "00:00:01 - SDL Info (0): something\n";

        var apps = MoonlightClient.ParseApps(output);

        Assert.Equal(["Desktop", "Say \"\"hi\"\", then,2,true"], apps.Select(app => app.Name));
        Assert.Equal([1, 3], apps.Select(app => app.Id));
    }

    [Theory]
    [InlineData(255, "Computer tower has not been paired. Please open Moonlight to pair before retrieving games list.", AppListOutcome.NotPaired)]
    [InlineData(255, "Failed to connect to tower", AppListOutcome.Unreachable)]
    [InlineData(1, "Host unreachable", AppListOutcome.Failed)]
    // As Moonlight's translations say it (qml_de.ts, qml_fr.ts); -1 is what Windows keeps of the exit code.
    [InlineData(-1, "Gerät tower wurde noch nicht gekoppelt. Bitte öffnen Sie Moonlight zum Koppeln, bevor die Anwendungsliste abgerufen werden kann.", AppListOutcome.NotPaired)]
    [InlineData(255, "L'ordinateur tower n'a pas été couplé. Veuillez ouvrir Moonlight pour coupler avant de récupérer la liste des jeux.", AppListOutcome.NotPaired)]
    [InlineData(-1, "00:00:00 - Qt Critical: something\r\nGerät tower wurde noch nicht gekoppelt.", AppListOutcome.NotPaired)]
    [InlineData(-1, "Failed to connect to tower", AppListOutcome.Unreachable)]
    [InlineData(-1, "00:00:00 - SDL Error (0): SDL_InitSubSystem(SDL_INIT_TIMER) failed: none", AppListOutcome.Failed)]
    [InlineData(-1, "", AppListOutcome.Failed)]
    [InlineData(1, "Something of the host went wrong", AppListOutcome.Failed)]
    public async Task List_TellsWhyItCouldNot(int code, string said, AppListOutcome outcome)
    {
        var client = new MoonlightClient(new Answering(new ProgramResult(code, string.Empty, said + "\n")), () => "/usr/bin/moonlight");

        var apps = await client.ListAsync(HostAddress.TryParse("tower")!, CancellationToken.None);

        Assert.Equal(outcome, apps.Outcome);
        Assert.NotNull(apps.Problem);
    }

    [Fact]
    public async Task List_SaysSoWhenMoonlightIsMissingOrSlow()
    {
        var host = HostAddress.TryParse("tower")!;
        var missing = new MoonlightClient(new FakeMoonlight(), () => null);
        var slow = new MoonlightClient(new Answering(new ProgramResult(-1, string.Empty, string.Empty, TimedOut: true)), () => "/usr/bin/moonlight");

        Assert.False(missing.IsAvailable);
        Assert.Equal(MoonlightClient.NotFound, (await missing.ListAsync(host, CancellationToken.None)).Problem);
        Assert.Equal("Moonlight did not answer in time.", (await slow.ListAsync(host, CancellationToken.None)).Problem);
    }

    [Fact]
    public async Task List_TakesTheListOfAMoonlightThatDoesNotEnd()
    {
        var host = HostAddress.TryParse("tower")!;
        var printed = "Name, ID, HDR Support, App Collection Game, Hidden, Direct Launch, Boxart URL\n\"Desktop\",881448767,false,false,false,false,\"qrc:/res/no_app_image.png\"\n";
        var client = new MoonlightClient(new Answering(new ProgramResult(-1, printed, string.Empty, TimedOut: true)), () => "moonlight.exe");

        var apps = await client.ListAsync(host, CancellationToken.None);

        Assert.Equal(AppListOutcome.Listed, apps.Outcome);
        Assert.Equal("Desktop", apps.Apps.Single().Name);
    }

    [Fact]
    public async Task Commands_ArePassedAsSingleArguments()
    {
        var moonlight = new FakeMoonlight();
        var client = new MoonlightClient(moonlight, () => "/usr/bin/moonlight");
        var host = HostAddress.TryParse("192.168.1.20:48089")!;

        await client.ListAsync(host, CancellationToken.None);
        client.Pair(host, "0042");
        client.Quit(host);
        client.Stream(host, "Steam Big Picture", new StreamSettings { Fps = 60 });

        Assert.Equal(["list", "192.168.1.20:48089", "--csv"], moonlight.Listed.Single());
        Assert.Equal(["pair", "192.168.1.20:48089", "--pin", "0042"], moonlight.Started[0].Arguments);
        Assert.Equal(["quit", "192.168.1.20:48089"], moonlight.Started[1].Arguments);
        Assert.Equal(["stream", "192.168.1.20:48089", "Steam Big Picture", "--fps", "60"], moonlight.Started[2].Arguments);
        Assert.Throws<ArgumentException>(() => client.Stream(host, "--help", new StreamSettings()));
        Assert.Equal(3, moonlight.Started.Count);
    }

    [Fact]
    public void Pin_HasFourDigits() => Assert.All(Enumerable.Range(0, 200).Select(_ => MoonlightClient.NewPin()), pin => Assert.Matches("^[0-9]{4}$", pin));

    private sealed class Answering(ProgramResult result) : IProgramRunner
    {
        public Task<ProgramResult> RunAsync(string program, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken, TimeSpan? quietAfterOutput = null, System.Text.Encoding? encoding = null) =>
            Task.FromResult(result);

        public IRunningProgram Start(string program, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string?>? environment = null) => throw new NotSupportedException();
    }
}
