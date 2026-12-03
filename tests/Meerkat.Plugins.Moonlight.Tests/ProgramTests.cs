using Meerkat.Plugins.Moonlight.Client;
using Meerkat.Plugins.Moonlight.Hosts;

namespace Meerkat.Plugins.Moonlight.Tests;

/// <summary>Real processes: a script stands in for Moonlight and writes down what it was given.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
public sealed class ProgramTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("moonlight-test-").FullName;
    private readonly string _program;

    public ProgramTests()
    {
        _program = Path.Combine(_folder, "moonlight");
        File.WriteAllText(_program, """
            #!/bin/sh
            printf '%s\n' "$@" >> "$0.arguments"
            case "$1:$2" in
              list:paired)
                echo 'Name, ID, HDR Support, App Collection Game, Hidden, Direct Launch, Boxart URL'
                echo '"Desktop",1,false,false,false,false,"file:/a.png"' ;;
              list:slow) exec sleep 30 ;;
              list:chatty) head -c 2000000 /dev/zero | tr '\0' a; head -c 2000000 /dev/zero | tr '\0' b >&2 ;;
              list:*) echo "Computer $2 has not been paired." >&2; exit 255 ;;
              stream:*) exit 3 ;;
              pair:*) exec sleep 30 ;;
            esac

            """.ReplaceLineEndings("\n"));
        File.SetUnixFileMode(_program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string[] Arguments => File.ReadAllLines(_program + ".arguments");

    private MoonlightClient Client => new(new ProgramRunner(), () => _program);

    [Fact]
    public async Task List_RunsTheProgramAndReadsWhatItPrints()
    {
        var paired = await Client.ListAsync(HostAddress.TryParse("paired")!, CancellationToken.None);
        var other = await Client.ListAsync(HostAddress.TryParse("other")!, CancellationToken.None);

        Assert.Equal(AppListOutcome.Listed, paired.Outcome);
        Assert.Equal("Desktop", paired.Apps.Single().Name);
        Assert.Equal(AppListOutcome.NotPaired, other.Outcome);
        Assert.Equal(["list", "paired", "--csv", "list", "other", "--csv"], Arguments);
    }

    [Fact]
    public async Task Stream_HandsOverEveryArgumentUnchangedAndWithoutAShell()
    {
        const string App = "Name with \"quotes\"; $(touch pwned) `id` * | & > x";

        var program = Client.Stream(HostAddress.TryParse("tower")!, App, new StreamSettings { Fps = 60 });

        Assert.Equal(3, await program.Exited.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(["stream", "tower", App, "--fps", "60"], Arguments);
        Assert.False(File.Exists(Path.Combine(Environment.CurrentDirectory, "pwned")));
    }

    [Fact]
    public async Task Run_EndsAProgramThatTakesTooLong()
    {
        var result = await new ProgramRunner().RunAsync(_program, ["list", "slow"], TimeSpan.FromMilliseconds(500), CancellationToken.None);

        Assert.True(result.TimedOut);
    }

    [Fact]
    public async Task Run_KeepsOnlySoMuchOfWhatIsSaid()
    {
        var result = await new ProgramRunner().RunAsync(_program, ["list", "chatty"], TimeSpan.FromSeconds(30), CancellationToken.None);

        Assert.Equal((0, 256 * 1024, 256 * 1024), (result.ExitCode, result.Output.Length, result.Error.Length));
    }

    [Fact]
    public async Task Started_CanBeEnded()
    {
        var program = Client.Pair(HostAddress.TryParse("tower")!, "1234");

        program.Kill();

        Assert.NotEqual(0, await program.Exited.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Stream_ForTheTabGetsTheVariablesForTheXServer()
    {
        File.WriteAllText(_program, "#!/bin/sh\nenv > \"$0.environment\"\n");
        Environment.SetEnvironmentVariable("WAYLAND_DISPLAY", "wayland-7");
        try
        {
            var program = Client.Stream(HostAddress.TryParse("tower")!, "Desktop", new StreamSettings(), inTab: true);
            Assert.Equal(0, await program.Exited.WaitAsync(TimeSpan.FromSeconds(20)));
        }
        finally
        {
            Environment.SetEnvironmentVariable("WAYLAND_DISPLAY", null);
        }

        var environment = File.ReadAllLines(_program + ".environment");
        Assert.Contains("SDL_VIDEODRIVER=x11", environment);
        Assert.Contains("SDL_VIDEO_DRIVER=x11", environment);
        Assert.Contains("QT_QPA_PLATFORM=xcb", environment);
        Assert.DoesNotContain(environment, line => line.StartsWith("WAYLAND_DISPLAY=", StringComparison.Ordinal));
        Assert.Contains(environment, line => line.StartsWith("PATH=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Started_CanBeAskedToEnd()
    {
        var program = Client.Pair(HostAddress.TryParse("tower")!, "1234");
        Assert.True(program.Id > 0);

        program.Terminate();

        // 128 and the number of SIGTERM: ended by the signal, not killed.
        Assert.Equal(143, await program.Exited.WaitAsync(TimeSpan.FromSeconds(10)));
        program.Terminate();
    }

    [Fact]
    public void Locator_TakesTheEnteredPathOrLooksForTheProgram()
    {
        Assert.Equal(_program, MoonlightLocator.Find(null, searchPath: $"relative{Path.PathSeparator}{_folder}"));
        Assert.Equal(_program, MoonlightLocator.Find(_program, searchPath: string.Empty));
        Assert.Null(MoonlightLocator.Find(null, searchPath: "/nowhere"));

        // An entered path is used and nothing else, and it has to be a full one.
        Assert.Null(MoonlightLocator.Find("moonlight", searchPath: _folder));
        Assert.Null(MoonlightLocator.Find(_program + "-gone", searchPath: _folder));
    }
}
