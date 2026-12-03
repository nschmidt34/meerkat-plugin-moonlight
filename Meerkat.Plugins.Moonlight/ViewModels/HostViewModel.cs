using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Meerkat.Plugins.Moonlight.Hosts;

namespace Meerkat.Plugins.Moonlight.ViewModels;

public sealed record AppViewModel(HostViewModel Host, string Name, bool IsRunning, bool CanStream);

/// <summary>The card of one host.</summary>
public sealed partial class HostViewModel(string key) : ObservableObject
{
    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _addressText = string.Empty;

    [ObservableProperty]
    private string _stateText = string.Empty;

    [ObservableProperty]
    private bool _isOnline;

    [ObservableProperty]
    private bool _canShowApps;

    [ObservableProperty]
    private bool _needsConsent;

    [ObservableProperty]
    private bool _canAllow;

    [ObservableProperty]
    private bool _canPair;

    [ObservableProperty]
    private bool _canQuit;

    [ObservableProperty]
    private string _quitText = string.Empty;

    [ObservableProperty]
    private bool _canForget;

    [ObservableProperty]
    private bool _hasButtons;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AppsText))]
    private bool _isAppsOpen;

    [ObservableProperty]
    private bool _isLoadingApps;

    [ObservableProperty]
    private string? _appsProblem;

    [ObservableProperty]
    private bool _isPairing;

    [ObservableProperty]
    private string? _pin;

    [ObservableProperty]
    private bool _isAskingQuit;

    [ObservableProperty]
    private string? _quitQuestion;

    [ObservableProperty]
    private bool _isQuitting;

    [ObservableProperty]
    private string? _streamingText;

    [ObservableProperty]
    private string? _notice;

    [ObservableProperty]
    private bool _isNoticeError;

    public string Key { get; } = key;

    public string AppsText => IsAppsOpen ? "Hide apps" : "Apps";

    public HostEntry? Entry { get; set; }

    public Uri? PinPage { get; set; }

    /// <summary>The app the question about quitting was asked for.</summary>
    public int QuitAppId { get; set; }

    public ObservableCollection<AppViewModel> Apps { get; } = [];
}
