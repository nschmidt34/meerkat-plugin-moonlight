using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Meerkat.Plugins.Moonlight.ViewModels;

namespace Meerkat.Plugins.Moonlight.Views;

/// <summary>
/// Shows the holder of the stream where the area for the picture is. A window of its own does not take part
/// in what Avalonia draws: it does not slide or fade with the panel. So it is shown only while the panel is
/// open and at rest, and the black area stands in for it otherwise.
/// </summary>
public partial class PictureView : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private PictureViewModel? _viewModel;
    private HolderHost? _host;
    private (Point Position, Size Size, double Scaling)? _shownAt;
    private bool _isAttached;

    public PictureView()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => Place();
    }

    /// <summary>The control that holds the window of the stream, while there is one to hold.</summary>
    internal NativeControlHost? Host => _host;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
        }

        _viewModel = DataContext as PictureViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelChanged;
        }

        Update();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isAttached = true;
        Update();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _isAttached = false;
        _timer.Stop();
        _shownAt = null;
    }

    /// <summary>
    /// Whether the control is where it will stay: nothing around it is moved aside or faded, as the panel is
    /// while it slides in or out.
    /// </summary>
    internal static bool IsAtRest(Visual visual)
    {
        foreach (var current in visual.GetSelfAndVisualAncestors())
        {
            if (current.Opacity < 0.99
                || (current.RenderTransform is { } transform && transform.Value is { M31: not 0 } or { M32: not 0 }))
            {
                return false;
            }
        }

        return true;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PictureViewModel.Holder))
        {
            Update();
        }
        else if (e.PropertyName is nameof(PictureViewModel.IsInside) or nameof(PictureViewModel.IsPanelOpen) or nameof(PictureViewModel.HasArea))
        {
            // Hidden at once, before the panel starts to move; shown by the timer once all is at rest.
            if (_viewModel is not { IsInside: true, IsPanelOpen: true, HasArea: true })
            {
                Hide();
            }
        }
    }

    private void Update()
    {
        var holder = _viewModel?.Holder ?? 0;
        if (_host is not null && _host.Holder != holder)
        {
            Area.Children.Remove(_host);
            _host = null;
        }

        if (_host is null && holder != 0)
        {
            _host = new HolderHost(holder) { IsVisible = false };
            Area.Children.Add(_host);
        }

        _shownAt = null;
        _timer.IsEnabled = _isAttached && _host is not null;
    }

    private void Hide()
    {
        _shownAt = null;
        if (_host is not null)
        {
            _host.IsVisible = false;
        }
    }

    private void Place()
    {
        if (_host is null || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        if (_viewModel is not { IsInside: true, IsPanelOpen: true, HasArea: true } || !IsAtRest(this) || !Area.IsEffectivelyVisible)
        {
            Hide();
            return;
        }

        _host.IsVisible = true;
        if (Area.TranslatePoint(default, top) is not { } position)
        {
            return;
        }

        // The control moves its window when its own bounds change, not when something around it moved.
        var now = (position, Area.Bounds.Size, top.RenderScaling);
        if (_shownAt != now && _host.Bounds.Width > 0)
        {
            _shownAt = now;
            _host.TryUpdateNativeControlPosition();
        }
    }
}
