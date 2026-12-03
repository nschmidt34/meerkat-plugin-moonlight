using Avalonia;
using Avalonia.Controls;
using Meerkat.Plugins.Moonlight.ViewModels;

namespace Meerkat.Plugins.Moonlight.Views;

public partial class MoonlightWidgetView : UserControl
{
    public MoonlightWidgetView() => InitializeComponent();

    // Hosts are asked more often while the tab is on the screen.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        (DataContext as MoonlightWidgetViewModel)?.SetAttached(true);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        (DataContext as MoonlightWidgetViewModel)?.SetAttached(false);
    }
}
