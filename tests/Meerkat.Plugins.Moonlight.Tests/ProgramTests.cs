using System.Text;
using Meerkat.Plugins.Moonlight.Client;
using Meerkat.Plugins.Moonlight.Hosts;

namespace Meerkat.Plugins.Moonlight.Tests;

/// <summary>Real processes: a stand-in program takes the place of Moonlight and writes down what it was given.</summary>
public sealed class ProgramTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("moonlight-test-").FullName;
    private readonly string _program;

    public ProgramTests() => _program = TestTool.CopyTo(_folder, "moonlight");

    public void Dispose()
    {
        // A program that is still ending holds its file for a moment on Windows.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Delete(_folder, recursive: true);
                return;
            }
            catch (IOException) when (attempt < 20)
            {
                Thread.Sleep(100);
            }
        }
    }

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
    public async Task List_ReadsNamesWithUmlautsAsMoonlightWritesThem()
    {
        var listed = await Client.ListAsync(HostAddress.TryParse("umlaut")!, CancellationToken.None);

        Assert.Equal("Büro für Ödön", listed.Apps.Single().Name);
    }

    [Fact]
    public async Task List_KnowsAHostItIsNotPairedWithInAnotherLanguage()
    {
        var apps = await Client.ListAsync(HostAddress.TryParse("german")!, CancellationToken.None);

        Assert.Equal(AppListOutcome.NotPaired, apps.Outcome);
    }

    [Fact]
    public async Task Run_ReadsWhatIsSaidInTheCodePageItIsGiven()
    {
        var latin = CodePagesEncodingProvider.Instance.GetEncoding(1252);

        var result = await new ProgramRunner().RunAsync(_program, ["list", "latin"], TimeSpan.FromSeconds(30), CancellationToken.None, encoding: latin);

        Assert.Equal("Gerät Öffnen\n", result.Error);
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
        Environment.SetEnvironmentVariable("WAYLAND_DISPLAY", "wayland-7");
        try
        {
            var program = Client.Stream(HostAddress.TryParse("tower")!, "Desktop", new StreamSettings(), inTab: true);
            Assert.Equal(3, await program.Exited.WaitAsync(TimeSpan.FromSeconds(20)));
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
        Assert.Contains(environment, line => line.StartsWith("PATH=", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Stream_NotForTheTabLeavesTheEnvironmentAlone()
    {
        Environment.SetEnvironmentVariable("WAYLAND_DISPLAY", "wayland-7");
        try
        {
            var program = Client.Stream(HostAddress.TryParse("tower")!, "Desktop", new StreamSettings());
            Assert.Equal(3, await program.Exited.WaitAsync(TimeSpan.FromSeconds(20)));
        }
        finally
        {
            Environment.SetEnvironmentVariable("WAYLAND_DISPLAY", null);
        }

        var environment = File.ReadAllLines(_program + ".environment");
        Assert.Contains("WAYLAND_DISPLAY=wayland-7", environment);
        Assert.DoesNotContain(environment, line => line.StartsWith("SDL_VIDEODRIVER=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Started_CanBeAskedToEnd()
    {
        var program = Client.Pair(HostAddress.TryParse("tower")!, "1234");
        Assert.True(program.Id > 0);

        program.Terminate();

        if (OperatingSystem.IsWindows())
        {
            // Windows asks a program to end by closing its window, and this one has none: it goes on, and
            // what is left to end it is Kill, which the controller does after a grace period.
            await Task.Delay(300);
            Assert.False(program.Exited.IsCompleted);
            program.Kill();
            Assert.NotEqual(0, await program.Exited.WaitAsync(TimeSpan.FromSeconds(10)));
        }
        else
        {
            // 128 and the number of SIGTERM: ended by the signal, not killed.
            Assert.Equal(143, await program.Exited.WaitAsync(TimeSpan.FromSeconds(10)));
        }

        program.Terminate();
        program.Kill();
    }

    [Fact]
    public void Locator_TakesTheEnteredPathOrLooksForTheProgram()
    {
        var nowhere = Path.Combine(Path.GetTempPath(), "moonlight-nowhere-" + Guid.NewGuid().ToString("N"));

        Assert.Equal(_program, MoonlightLocator.Find(null, searchPath: $"relative{Path.PathSeparator}{_folder}"));
        Assert.Equal(_program, MoonlightLocator.Find(_program, searchPath: string.Empty));
        Assert.Null(MoonlightLocator.Find(null, searchPath: nowhere));
        Assert.Null(MoonlightLocator.Find(null, searchPath: string.Empty));

        // An entered path is used and nothing else, and it has to be a full one.
        Assert.Null(MoonlightLocator.Find("moonlight", searchPath: _folder));
        Assert.Null(MoonlightLocator.Find(_program + "-gone", searchPath: _folder));
    }

    [Fact]
    public void Locator_FindsTheProgramUnderTheNameOfItsSystem()
    {
        var other = Path.Combine(_folder, "other");
        var qt = TestTool.CopyTo(other, "moonlight-qt");

        // "moonlight-qt" is the name some packages use; on Windows the ending of a program is added.
        Assert.Equal(qt, MoonlightLocator.Find(null, searchPath: other));

        // Where both are, "moonlight" comes first.
        TestTool.CopyTo(_folder, "moonlight-qt");
        Assert.Equal(_program, MoonlightLocator.Find(null, searchPath: _folder));
    }

    [Fact]
    public void Locator_TakesNoScriptOnWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // cmd.exe would read the arguments of a script once more, which is a shell.
        var scripts = Path.Combine(_folder, "scripts");
        Directory.CreateDirectory(scripts);
        File.WriteAllText(Path.Combine(scripts, "moonlight.cmd"), "@echo off\r\n");
        File.WriteAllText(Path.Combine(scripts, "moonlight.bat"), "@echo off\r\n");

        Assert.Null(MoonlightLocator.Find(null, searchPath: scripts));
    }
}
