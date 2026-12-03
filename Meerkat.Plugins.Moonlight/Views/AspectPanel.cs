using Avalonia;
using Avalonia.Controls;

namespace Meerkat.Plugins.Moonlight.Views;

/// <summary>
/// As large as fits with the given width by height, so that a picture of that shape fills it without bars.
/// Its children fill it. It lies in the middle where the room is wider than it.
/// </summary>
public sealed class AspectPanel : Panel
{
    public static readonly StyledProperty<double> AspectRatioProperty =
        AvaloniaProperty.Register<AspectPanel, double>(nameof(AspectRatio), 16.0 / 9);

    static AspectPanel() => AffectsMeasure<AspectPanel>(AspectRatioProperty);

    public double AspectRatio
    {
        get => GetValue(AspectRatioProperty);
        set => SetValue(AspectRatioProperty, value);
    }

    internal static Size Fit(Size room, double ratio)
    {
        if (!double.IsFinite(ratio) || ratio <= 0)
        {
            ratio = 16.0 / 9;
        }

        var width = double.IsFinite(room.Width) ? room.Width : double.IsFinite(room.Height) ? room.Height * ratio : 0;
        var height = width / ratio;
        return height > room.Height ? new Size(room.Height * ratio, room.Height) : new Size(width, height);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = Fit(availableSize, AspectRatio);
        foreach (var child in Children)
        {
            child.Measure(size);
        }

        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = Fit(finalSize, AspectRatio);
        foreach (var child in Children)
        {
            child.Arrange(new Rect(size));
        }

        return size;
    }
}
