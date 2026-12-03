using System.Globalization;
using System.Text.RegularExpressions;

namespace Meerkat.Plugins.Moonlight.Client;

/// <summary>
/// How to stream, as far as Moonlight takes it on its command line. Whatever is null is not passed on:
/// for the defaults that means Moonlight's own setting, for a host the default.
/// </summary>
public sealed partial class StreamSettings
{
    public const int MinFps = 10;
    public const int MaxFps = 480;
    public const int MinBitrateKbps = 500;
    public const int MaxBitrateKbps = 500_000;

    /// <summary>The words Moonlight knows for <c>--video-codec</c>.</summary>
    public static readonly IReadOnlyList<string> Codecs = ["auto", "H.264", "HEVC", "AV1"];

    /// <summary>The words Moonlight knows for <c>--display-mode</c>.</summary>
    public static readonly IReadOnlyList<string> DisplayModes = ["fullscreen", "windowed", "borderless"];

    /// <summary>Width and height, such as "1920x1080".</summary>
    public string? Resolution { get; set; }

    public int? Fps { get; set; }

    public int? BitrateKbps { get; set; }

    public string? Codec { get; set; }

    public string? DisplayMode { get; set; }

    /// <summary>Whether the app on the host is ended together with the stream.</summary>
    public bool? QuitAfter { get; set; }

    /// <summary>
    /// Whether the picture is shown in the tab rather than in a window of Moonlight's own. No option of
    /// Moonlight. Null means yes, where it is possible.
    /// </summary>
    public bool? ShowInTab { get; set; }

    public bool IsEmpty() =>
        Resolution is null && Fps is null && BitrateKbps is null && Codec is null && DisplayMode is null && QuitAfter is null && ShowInTab is null;

    public static bool IsResolution(string? text) =>
        text is not null && ResolutionPattern().Match(text) is { Success: true } match
        && int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) is >= 320 and <= 7680
        && int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) is >= 240 and <= 4320;

    /// <summary>These settings with what <paramref name="host"/> sets in their place.</summary>
    public StreamSettings OverriddenBy(StreamSettings? host) => new()
    {
        Resolution = host?.Resolution ?? Resolution,
        Fps = host?.Fps ?? Fps,
        BitrateKbps = host?.BitrateKbps ?? BitrateKbps,
        Codec = host?.Codec ?? Codec,
        DisplayMode = host?.DisplayMode ?? DisplayMode,
        QuitAfter = host?.QuitAfter ?? QuitAfter,
        ShowInTab = host?.ShowInTab ?? ShowInTab,
    };

    /// <summary>These settings for a picture in the tab, which has to be a window.</summary>
    public StreamSettings ForTab()
    {
        var settings = OverriddenBy(null);
        settings.DisplayMode = "windowed";
        return settings;
    }

    /// <summary>Width by height as set; null where Moonlight chooses.</summary>
    public double? AspectRatio() => IsResolution(Resolution)
        ? double.Parse(Resolution!.Split('x')[0], CultureInfo.InvariantCulture) / double.Parse(Resolution.Split('x')[1], CultureInfo.InvariantCulture)
        : null;

    /// <summary>The options for <c>moonlight stream</c>. A value a hand-written settings file got wrong is left out.</summary>
    public IReadOnlyList<string> ToArguments()
    {
        var arguments = new List<string>();
        if (IsResolution(Resolution))
        {
            arguments.AddRange(["--resolution", Resolution!]);
        }

        if (Fps is >= MinFps and <= MaxFps)
        {
            arguments.AddRange(["--fps", Fps.Value.ToString(CultureInfo.InvariantCulture)]);
        }

        if (BitrateKbps is >= MinBitrateKbps and <= MaxBitrateKbps)
        {
            arguments.AddRange(["--bitrate", BitrateKbps.Value.ToString(CultureInfo.InvariantCulture)]);
        }

        if (Codec is not null && Codecs.Contains(Codec))
        {
            arguments.AddRange(["--video-codec", Codec]);
        }

        if (DisplayMode is not null && DisplayModes.Contains(DisplayMode))
        {
            arguments.AddRange(["--display-mode", DisplayMode]);
        }

        if (QuitAfter is { } quitAfter)
        {
            arguments.Add(quitAfter ? "--quit-after" : "--no-quit-after");
        }

        return arguments;
    }

    [GeneratedRegex(@"^([0-9]{3,4})x([0-9]{3,4})\z")]
    private static partial Regex ResolutionPattern();
}
