using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Meerkat.Plugins.Moonlight.Embedding;

namespace Meerkat.Plugins.Moonlight.ViewModels;

/// <summary>The part of the tab that shows the running stream, and its buttons.</summary>
public sealed partial class PictureViewModel(MoonlightController controller) : ObservableObject
{
    private StreamPicture? _picture;

    [ObservableProperty]
    private bool _isShown;

    [ObservableProperty]
    private string _title = string.Empty;

    /// <summary>The window to put into the tab; 0 while there is no stream.</summary>
    [ObservableProperty]
    private uint _holder;

    [ObservableProperty]
    private double _aspectRatio = 16.0 / 9;

    /// <summary>Whether the picture is in the holder, to be shown where the holder is.</summary>
    [ObservableProperty]
    private bool _isInside;

    /// <summary>Whether the panel is open; the picture leaves with it at once and comes back when it has arrived.</summary>
    [ObservableProperty]
    private bool _isPanelOpen;

    /// <summary>What stands where the picture belongs while it is not there.</summary>
    [ObservableProperty]
    private string _message = string.Empty;

    [ObservableProperty]
    private bool _isProblem;

    /// <summary>Whether there is an area for the picture; not while the stream has a window of its own.</summary>
    [ObservableProperty]
    private bool _hasArea;

    [ObservableProperty]
    private bool _canPopOut;

    [ObservableProperty]
    private bool _canPopIn;

    [ObservableProperty]
    private bool _canDisconnect;

    [ObservableProperty]
    private bool _isAskingDisconnect;

    [ObservableProperty]
    private string _question = string.Empty;

    public void Show()
    {
        var picture = controller.Picture;
        var stream = controller.Stream;
        if (picture != _picture)
        {
            _picture = picture;
            IsAskingDisconnect = false;
        }

        if (picture is null || stream is null)
        {
            IsShown = IsInside = HasArea = IsAskingDisconnect = false;
            Holder = 0;
            return;
        }

        var leaving = controller.IsDisconnecting;
        Title = $"{stream.App} · {stream.HostName}";
        Question = $"Disconnect? {stream.App} ends on {stream.HostName} too, as set for this host.";
        Holder = picture.Holder;
        AspectRatio = picture.AspectRatio;
        IsInside = picture.State == PictureState.Inside;
        HasArea = picture.State != PictureState.Outside;
        CanPopOut = !leaving && picture.State != PictureState.Outside;
        CanPopIn = !leaving && picture.State == PictureState.Outside;
        CanDisconnect = !leaving;
        IsAskingDisconnect &= !leaving;
        IsProblem = !leaving && (picture.Problem is not null || picture is { State: PictureState.Waiting, IsOverdue: true });
        Message = leaving ? "Disconnecting …" : picture.State switch
        {
            PictureState.Entering => "Putting the picture into the tab …",
            PictureState.Inside => string.Empty,
            PictureState.Outside => picture.Problem ?? "The stream is in a window of its own.",
            _ when picture.IsOverdue =>
                $"No picture yet. Moonlight may be asking something or reporting an error in a window of its own. {MoonlightController.OneStreamOnly}",
            _ => "Waiting for the picture of Moonlight …",
        };
        IsShown = true;
    }

    [RelayCommand]
    private void PopOut() => controller.Picture?.PopOut();

    [RelayCommand]
    private void PopIn() => controller.Picture?.PopIn();

    [RelayCommand]
    private void Disconnect()
    {
        // Where the app ends on the host with the stream, that is asked first, as ending it always is.
        if (controller.Stream is { QuitsApp: true })
        {
            IsAskingDisconnect = true;
        }
        else
        {
            controller.Disconnect();
        }
    }

    [RelayCommand]
    private void ConfirmDisconnect()
    {
        IsAskingDisconnect = false;
        controller.Disconnect();
    }

    [RelayCommand]
    private void CancelDisconnect() => IsAskingDisconnect = false;
}
