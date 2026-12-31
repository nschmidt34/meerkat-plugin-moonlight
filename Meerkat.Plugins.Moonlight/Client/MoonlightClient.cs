using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Meerkat.Plugins.Moonlight.Hosts;

namespace Meerkat.Plugins.Moonlight.Client;

/// <summary>An app a host offers.</summary>
public sealed class StreamApp
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;
}

public enum AppListOutcome
{
    /// <summary>The host answered with its apps, so this computer is paired with it.</summary>
    Listed,
    NotPaired,
    Unreachable,
    Failed,
}

public sealed record AppList(AppListOutcome Outcome, IReadOnlyList<StreamApp> Apps, string? Problem = null)
{
    public static AppList Because(AppListOutcome outcome, string problem) => new(outcome, [], problem);
}

/// <summary>
/// What Moonlight does when asked on its command line. Its own settings, which hold the key this computer
/// is known by, are neither read nor written here.
/// </summary>
public sealed partial class MoonlightClient(IProgramRunner runner, Func<string?> program)
{
    public const string NotFound = "Moonlight was not found on this computer.";

    // Moonlight itself looks for a host for 30 seconds, and a snap takes a while to start.
    private static readonly TimeSpan ListTimeout = TimeSpan.FromSeconds(60);

    // Moonlight on Windows prints the list and then does not end (it waits for pictures of the apps); this much
    // silence after the list is taken as its end.
    private static readonly TimeSpan ListQuiet = TimeSpan.FromSeconds(4);

    // What Moonlight prints is Qt's "local 8 bit" text: UTF-8 on Linux, on Windows the ANSI code page of the system
    // (windows-1252 for German), also into a pipe. The provider knows no 65001, where the system is set to UTF-8.
    private static readonly Encoding Printed = OperatingSystem.IsWindows()
        ? CodePagesEncodingProvider.Instance.GetEncoding((int)GetACP()) ?? Encoding.UTF8
        : Encoding.UTF8;

    public bool IsAvailable => program() is not null;

    public static string NewPin() => RandomNumberGenerator.GetInt32(10_000).ToString("D4", CultureInfo.InvariantCulture);

    public async Task<AppList> ListAsync(HostAddress host, CancellationToken cancellationToken)
    {
        if (program() is not { } moonlight)
        {
            return AppList.Because(AppListOutcome.Failed, NotFound);
        }

        ProgramResult result;
        try
        {
            result = await runner.RunAsync(moonlight, ["list", host.Text, "--csv"], ListTimeout, cancellationToken, ListQuiet, Printed);
        }
        catch (Exception exception) when (exception is Win32Exception or IOException)
        {
            return AppList.Because(AppListOutcome.Failed, $"Moonlight could not be started: {exception.Message}");
        }

        if (result.TimedOut && ParseApps(result.Output) is { Count: > 0 } printed)
        {
            return new AppList(AppListOutcome.Listed, printed);
        }

        if (result.TimedOut)
        {
            return AppList.Because(AppListOutcome.Failed, "Moonlight did not answer in time.");
        }

        if (result.ExitCode == 0)
        {
            return new AppList(AppListOutcome.Listed, ParseApps(result.Output));
        }

        // Not translated by Moonlight, unlike what it says about a host it is not paired with.
        if (result.Error.Contains("Failed to connect", StringComparison.Ordinal))
        {
            return AppList.Because(AppListOutcome.Unreachable, "Moonlight could not connect to the host.");
        }

        if (result.Error.Contains("has not been paired", StringComparison.Ordinal) || EndedAsUnpaired(result))
        {
            return AppList.Because(AppListOutcome.NotPaired, "This computer is not paired with the host.");
        }

        var said = result.Error.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        return AppList.Because(
            AppListOutcome.Failed,
            said is null ? $"Moonlight ended with code {result.ExitCode}." : $"Moonlight said: {Names.Shown(said, 200)}");
    }

    // Moonlight says that it is not paired in the language it is set to. But by its sources (4.3 to 6.2) <c>list</c> ends
    // with -1, of which Linux keeps 255, after saying something of its own only for that and for a host it cannot connect
    // to. What it logs, such as a part of it that does not start, begins with the time.
    private static bool EndedAsUnpaired(ProgramResult result) =>
        result.ExitCode is -1 or 255
        && result.Error.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(line => !LogLine().IsMatch(line));

    /// <summary>Reads what <c>list --csv</c> prints: a header and one line per app, its name in quotes.</summary>
    public static IReadOnlyList<StreamApp> ParseApps(string output) =>
    [
        .. output.Split('\n')
            .Select(line => AppLine().Match(line.TrimEnd('\r')))
            .Where(match => match.Success && match.Groups["hidden"].Value == "false" && Hosts.Names.IsAppName(match.Groups["name"].Value))
            .Select(match => new StreamApp
            {
                Name = match.Groups["name"].Value,
                Id = int.TryParse(match.Groups["id"].Value, CultureInfo.InvariantCulture, out var id) ? id : 0,
            })
            .Take(500),
    ];

    /// <summary>Opens Moonlight to pair with the given PIN, which the user enters in Sunshine.</summary>
    public IRunningProgram Pair(HostAddress host, string pin) => Start(["pair", host.Text, "--pin", pin]);

    /// <summary>Ends the app that runs on the host; Moonlight opens a window while it does.</summary>
    public IRunningProgram Quit(HostAddress host) => Start(["quit", host.Text]);

    /// <summary>Starts a stream.</summary>
    /// <param name="inTab">
    /// Whether the picture is to be put into the tab, or another window. That works with a window of the X server
    /// only, and with the mouse where it points, as the picture is smaller than the screen of the host.
    /// </param>
    /// <param name="windowed">Whether it is a window and not the whole screen, whatever the settings say.</param>
    public IRunningProgram Stream(HostAddress host, string app, StreamSettings settings, bool inTab = false, bool windowed = false) => Hosts.Names.IsAppName(app)
        ? inTab
            ? Start(["stream", host.Text, app, .. settings.ForTab().ToArguments(), "--absolute-mouse"], X11Environment)
            : Start(["stream", host.Text, app, .. (windowed ? settings.ForTab() : settings).ToArguments()])
        : throw new ArgumentException("This is not a name Moonlight can be given.", nameof(app));

    /// <summary>Makes SDL and Qt use the X server, also on a Wayland desktop.</summary>
    public static IReadOnlyDictionary<string, string?> X11Environment { get; } = new Dictionary<string, string?>
    {
        ["SDL_VIDEODRIVER"] = "x11",
        ["SDL_VIDEO_DRIVER"] = "x11",
        ["QT_QPA_PLATFORM"] = "xcb",
        ["WAYLAND_DISPLAY"] = null,
    };

    private IRunningProgram Start(IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string?>? environment = null) =>
        runner.Start(program() ?? throw new Win32Exception(NotFound), arguments, environment);

    // The name is not escaped, so it is everything up to the last place where the other columns can begin.
    [GeneratedRegex("""^"(?<name>.*)",(?<id>[0-9]+),(?:true|false),(?:true|false),(?<hidden>true|false),(?:true|false),".*"$""")]
    private static partial Regex AppLine();

    [GeneratedRegex("^[0-9]{2}:[0-9]{2}:[0-9]{2} - ")]
    private static partial Regex LogLine();

    [DllImport("kernel32")]
    private static extern uint GetACP();
}
