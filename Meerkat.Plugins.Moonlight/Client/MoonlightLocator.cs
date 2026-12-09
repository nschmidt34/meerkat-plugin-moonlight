namespace Meerkat.Plugins.Moonlight.Client;

/// <summary>Finds the Moonlight client of this computer.</summary>
public static class MoonlightLocator
{
    private static readonly string[] Names = ["moonlight", "moonlight-qt"];

    /// <summary>
    /// Where packages put it besides the folders of PATH, which Meerkat may be started without. Programs are
    /// only found with the ending of one on Windows, and only as a program: a script ("moonlight.cmd") is
    /// started by cmd.exe, which reads the arguments once more, and that is a shell.
    /// </summary>
    private static IEnumerable<string> WellKnown() => OperatingSystem.IsWindows()
        ? new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
            .Select(Environment.GetFolderPath)
            .Where(folder => folder.Length > 0)
            .Select(folder => Path.Combine(folder, "Moonlight Game Streaming", "Moonlight.exe"))
        :
        [
            "/snap/bin/moonlight",
            "/var/lib/flatpak/exports/bin/com.moonlight_stream.Moonlight",
        ];

    /// <summary>The program to start, or null if there is none.</summary>
    /// <param name="configured">A full path the user entered; it is used and nothing else.</param>
    public static string? Find(string? configured, string? searchPath = null)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var path = configured.Trim();
            return Path.IsPathFullyQualified(path) && File.Exists(path) ? path : null;
        }

        var folders = (searchPath ?? Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(Path.IsPathFullyQualified);
        var inPath = folders.SelectMany(folder => Names.Select(name => Path.Combine(folder, name + ProgramEnding)));
        return inPath.Concat(searchPath is null ? WellKnown() : []).FirstOrDefault(File.Exists);
    }

    private static string ProgramEnding => OperatingSystem.IsWindows() ? ".exe" : string.Empty;
}
