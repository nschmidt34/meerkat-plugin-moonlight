using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Meerkat.Plugins.Moonlight.Client;

namespace Meerkat.Plugins.Moonlight.Settings;

/// <summary>An entry of a list to choose from; the value null leaves the setting open.</summary>
public sealed record Option(string Label, string? Value, bool IsCustom = false)
{
    public override string ToString() => Label;
}

/// <summary>One setting chosen from a list, with a value of one's own where that makes sense.</summary>
public sealed partial class ChoiceViewModel : ObservableObject
{
    private readonly Func<string, bool>? _isValid;

    [ObservableProperty]
    private Option _selected;

    [ObservableProperty]
    private string _text = string.Empty;

    [ObservableProperty]
    private bool _isCustom;

    [ObservableProperty]
    private bool _isInvalid;

    /// <param name="isValid">Given, the list ends in an entry for a value that is typed.</param>
    public ChoiceViewModel(string unset, IEnumerable<(string Label, string Value)> options, string? value, Func<string, bool>? isValid = null)
    {
        _isValid = isValid;
        var list = new List<Option> { new(unset, null) };
        list.AddRange(options.Select(option => new Option(option.Label, option.Value)));
        var known = value is null ? list[0] : list.FirstOrDefault(option => option.Value == value);
        if (isValid is not null)
        {
            list.Add(new Option("Other …", null, true));
        }

        Options = list;
        _selected = known ?? (isValid is null ? list[0] : list[^1]);
        _isCustom = _selected.IsCustom;
        _text = _isCustom ? value ?? string.Empty : string.Empty;
        _isInvalid = _isCustom && !isValid!(_text);
    }

    /// <summary>Raised when <see cref="Value"/> may have changed.</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<Option> Options { get; }

    public string? Value => !IsCustom ? Selected.Value : IsInvalid ? null : Text.Trim();

    partial void OnSelectedChanged(Option? oldValue, Option newValue)
    {
        // A list that is taken off the screen may select nothing; that is no choice of the user.
        if (newValue is null)
        {
            if (oldValue is not null)
            {
                Selected = oldValue;
            }

            return;
        }

        IsCustom = newValue.IsCustom;
        Check();
    }

    partial void OnTextChanged(string value) => Check();

    private void Check()
    {
        IsInvalid = IsCustom && Text.Trim().Length > 0 && _isValid?.Invoke(Text.Trim()) != true;
        if (IsCustom && Text.Trim().Length == 0)
        {
            return;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>The stream settings of all hosts or of one.</summary>
public sealed partial class StreamSettingsViewModel : ObservableObject
{
    [ObservableProperty]
    private string _bitrate;

    [ObservableProperty]
    private bool _isBitrateInvalid;

    /// <param name="settings">What is set.</param>
    /// <param name="unset">What leaving a setting open means: Moonlight's own, or the default of all hosts.</param>
    /// <param name="unsetPlace">What leaving the place of the picture open means.</param>
    public StreamSettingsViewModel(StreamSettings settings, string unset, string unsetPlace)
    {
        Unset = unset;
        Place = new ChoiceViewModel(
            unsetPlace,
            [("In the tab", "tab"), ("In a window of its own", "window")],
            settings.ShowInTab switch { true => "tab", false => "window", _ => null });
        Resolution = new ChoiceViewModel(
            unset,
            [("1280 × 720", "1280x720"), ("1920 × 1080", "1920x1080"), ("1920 × 1200", "1920x1200"), ("2560 × 1440", "2560x1440"), ("3440 × 1440", "3440x1440"), ("3840 × 2160 (4K)", "3840x2160")],
            settings.Resolution,
            StreamSettings.IsResolution);
        Fps = new ChoiceViewModel(
            unset,
            new[] { "30", "60", "90", "120", "144", "165", "240" }.Select(fps => ($"{fps} fps", fps)),
            settings.Fps?.ToString(CultureInfo.InvariantCulture),
            text => ParseFps(text) is not null);
        Codec = new ChoiceViewModel(unset, [("Automatic", "auto"), ("H.264", "H.264"), ("HEVC", "HEVC"), ("AV1", "AV1")], settings.Codec);
        DisplayMode = new ChoiceViewModel(unset, [("Fullscreen", "fullscreen"), ("Windowed", "windowed"), ("Borderless window", "borderless")], settings.DisplayMode);
        QuitAfter = new ChoiceViewModel(
            unset,
            [("Yes", "yes"), ("No", "no")],
            settings.QuitAfter switch { true => "yes", false => "no", _ => null });
        _bitrate = settings.BitrateKbps is { } kbps ? (kbps / 1000.0).ToString("0.###", CultureInfo.CurrentCulture) : string.Empty;
        foreach (var choice in new[] { Place, Resolution, Fps, Codec, DisplayMode, QuitAfter })
        {
            choice.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? Changed;

    public string Unset { get; }

    /// <summary>Where the picture is shown: in the tab, or in a window.</summary>
    public ChoiceViewModel Place { get; }

    public ChoiceViewModel Resolution { get; }

    public ChoiceViewModel Fps { get; }

    public ChoiceViewModel Codec { get; }

    public ChoiceViewModel DisplayMode { get; }

    public ChoiceViewModel QuitAfter { get; }

    public StreamSettings ToSettings() => new()
    {
        Resolution = Resolution.Value,
        Fps = ParseFps(Fps.Value),
        BitrateKbps = ParseBitrate(Bitrate),
        Codec = Codec.Value,
        DisplayMode = DisplayMode.Value,
        QuitAfter = QuitAfter.Value switch { "yes" => true, "no" => false, _ => null },
        ShowInTab = Place.Value switch { "tab" => true, "window" => false, _ => null },
    };

    /// <summary>Megabits per second as typed, as the kilobits Moonlight takes; null where it takes none.</summary>
    public static int? ParseBitrate(string? text)
    {
        const NumberStyles Plain = NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite;
        if ((!double.TryParse(text, Plain, CultureInfo.CurrentCulture, out var megabits) && !double.TryParse(text, Plain, CultureInfo.InvariantCulture, out megabits))
            || megabits * 1000 is < StreamSettings.MinBitrateKbps or > StreamSettings.MaxBitrateKbps)
        {
            return null;
        }

        return (int)Math.Round(megabits * 1000);
    }

    private static int? ParseFps(string? text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var fps) && fps is >= StreamSettings.MinFps and <= StreamSettings.MaxFps
            ? fps
            : null;

    partial void OnBitrateChanged(string value)
    {
        IsBitrateInvalid = !string.IsNullOrWhiteSpace(value) && ParseBitrate(value) is null;
        if (!IsBitrateInvalid)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
