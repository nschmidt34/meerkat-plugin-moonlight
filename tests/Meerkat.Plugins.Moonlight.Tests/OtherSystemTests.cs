using Avalonia.Controls;
using Meerkat.Abstractions;

namespace Meerkat.Plugins.Moonlight.Tests;

/// <summary>Meerkat loads a plugin on every system it runs on; this one says there that it needs Linux.</summary>
public class OtherSystemTests
{
    [Fact]
    public Task OnAnotherSystem_SaysItNeedsLinux_AndOffersNothing() => Headless.Run(async () =>
    {
        var setup = new Setup(Setup.Machine("tower", "192.168.1.20")) { IsLinux = false };
        setup.Tick("tower");
        IOverlayWidget widget = setup.Create();

        await widget.StartAsync(CancellationToken.None);

        Assert.Equal(("needs Linux", WidgetSeverity.Warning), (widget.Status!.Summary, widget.Status.Severity));
        Assert.Contains("Linux only", Assert.IsType<TextBlock>(widget.View).Text, StringComparison.Ordinal);
        Assert.Null(widget.HeaderView);
        Assert.Null(widget.SettingsPage);
        Assert.Empty(widget.GetMachineActions(new WidgetMachine("tower", "tower", IsOnline: true)));
        await widget.StopAsync(CancellationToken.None);
    });
}
