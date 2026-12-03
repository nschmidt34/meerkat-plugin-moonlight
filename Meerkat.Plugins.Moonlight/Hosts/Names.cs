namespace Meerkat.Plugins.Moonlight.Hosts;

/// <summary>What may be taken from the network or the user as a name.</summary>
public static class Names
{
    private const int MaxAppName = 200;

    /// <summary>
    /// Whether the name of an app can be handed to <c>moonlight stream</c>. It is passed as one argument
    /// without a shell, so only what Moonlight would read as an option and control characters are left out.
    /// </summary>
    public static bool IsAppName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= MaxAppName && !name.StartsWith('-') && !name.Any(char.IsControl);

    /// <summary>A name another computer states about itself, made fit to be shown.</summary>
    public static string Shown(string? name, int length = 64)
    {
        var cleaned = new string([.. (name ?? string.Empty).Where(character => !char.IsControl(character))]).Trim();
        return cleaned.Length <= length ? cleaned : cleaned[..length] + "…";
    }
}
