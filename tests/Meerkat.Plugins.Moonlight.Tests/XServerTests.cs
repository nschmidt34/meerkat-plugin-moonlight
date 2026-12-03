using System.Runtime.Versioning;
using Meerkat.Plugins.Moonlight.Client;
using Meerkat.Plugins.Moonlight.Embedding;
using Meerkat.Plugins.Moonlight.Hosts;
using Meerkat.Plugins.Moonlight.Settings;

namespace Meerkat.Plugins.Moonlight.Tests;

/// <summary>
/// The same on a real X server with a window manager, with a stand-in that opens windows as Moonlight does.
/// Runs only when the environment variable MOONLIGHT_STAND_IN names that program (tests/stand-in/moonlight)
/// and DISPLAY an X server that nobody works on, such as Xvfb: windows appear there.
/// </summary>
[SupportedOSPlatform("linux")]
public class XServerTests
{
    private static readonly string? StandIn = Environment.GetEnvironmentVariable("MOONLIGHT_STAND_IN");

    private static async Task<StreamPicture> StreamAsync(XcbWindowServer windows, Action<IRunningProgram> started)
    {
        var holder = windows.CreateHolder();
        var before = windows.Clients().ToList();
        var client = new MoonlightClient(new ProgramRunner(), () => StandIn);
        var program = client.Stream(HostAddress.TryParse("tower")!, "Desktop", new StreamSettings(), inTab: true);
        started(program);
        var finder = new StreamWindowFinder(windows, new ProcessTree(), program.Id, before);
        var picture = new StreamPicture(windows, finder, holder, TimeProvider.System, null);
        await UntilAsync(picture, () => picture.State == PictureState.Inside, "the picture in the holder");
        return picture;
    }

    private static async Task UntilAsync(StreamPicture picture, Func<bool> condition, string what)
    {
        for (var tick = 0; tick < 150; tick++)
        {
            picture.Tick();
            if (condition())
            {
                return;
            }

            await Task.Delay(100);
        }

        Assert.Fail($"Waited in vain for {what}; {picture.State}, {picture.Problem}");
    }

    private static async Task RunAsync(StreamPicture picture, double seconds)
    {
        for (var tick = 0; tick < seconds * 10; tick++)
        {
            picture.Tick();
            await Task.Delay(100);
        }
    }

    // The window of the stand-in, found by its title wherever it is.
    private static uint PictureWindow(XcbWindowServer windows, uint within)
    {
        var found = Find(within, 0);
        Assert.NotEqual(0u, found);
        return found;

        uint Find(uint parent, int depth)
        {
            foreach (var child in windows.ChildrenOf(parent))
            {
                if (windows.Describe(child)?.Title == "TOWER - Moonlight")
                {
                    return child;
                }

                if (depth < 4 && Find(child, depth + 1) is var below and not 0)
                {
                    return below;
                }
            }

            return 0;
        }
    }

    [Fact]
    public async Task Picture_IsHeldResizedGivenBackAndClosed()
    {
        if (StandIn is null)
        {
            return;
        }

        using var windows = XcbWindowServer.TryConnect() ?? throw new InvalidOperationException("There is no X server.");
        IRunningProgram? program = null;
        try
        {
            var picture = await StreamAsync(windows, started => program = started);
            var window = PictureWindow(windows, picture.Holder);

            // The stand-in moves back to its old place a moment after it is shown, as SDL does.
            await RunAsync(picture, 1);
            var place = windows.Locate(window)!.Value;
            Assert.Equal((picture.Holder, 0, 0, 640, 360), (place.Parent, place.X, place.Y, place.Width, place.Height));
            Assert.Equal(16.0 / 9, picture.AspectRatio);

            windows.MoveResize(picture.Holder, 0, 0, 800, 450);
            await RunAsync(picture, 0.5);
            place = windows.Locate(window)!.Value;
            Assert.Equal((0, 0, 800, 450), (place.X, place.Y, place.Width, place.Height));

            picture.PopOut();
            await RunAsync(picture, 1);
            place = windows.Locate(window)!.Value;
            Assert.NotEqual(picture.Holder, place.Parent);
            Assert.True(windows.Describe(window)!.IsViewable);
            Assert.Equal((1280, 720), (place.Width, place.Height));
            Assert.Contains(window, windows.Clients());

            picture.PopIn();
            await UntilAsync(picture, () => picture.State == PictureState.Inside, "the picture back in the holder");
            await RunAsync(picture, 1);
            Assert.Equal((picture.Holder, 0, 0), (windows.Locate(window)!.Value.Parent, windows.Locate(window)!.Value.X, windows.Locate(window)!.Value.Y));
            Assert.Null(picture.Problem);

            Assert.True(picture.Close());
            Assert.Equal(0, await program!.Exited.WaitAsync(TimeSpan.FromSeconds(10)));
            await UntilAsync(picture, () => picture.State == PictureState.Waiting, "the window to be gone");
            Assert.Null(windows.Describe(window));
        }
        finally
        {
            program?.Kill();
        }
    }

    [Fact]
    public async Task Window_OutlivesTheConnectionThatHeldIt()
    {
        if (StandIn is null)
        {
            return;
        }

        using var observer = XcbWindowServer.TryConnect() ?? throw new InvalidOperationException("There is no X server.");
        var holding = XcbWindowServer.TryConnect()!;
        IRunningProgram? program = null;
        try
        {
            var picture = await StreamAsync(holding, started => program = started);
            var window = PictureWindow(holding, picture.Holder);

            // As when Meerkat ends without a word: its holder goes, and what is inside has to stay.
            holding.Dispose();
            await Task.Delay(500);

            var place = observer.Locate(window);
            Assert.NotNull(place);
            Assert.NotEqual(picture.Holder, place.Value.Parent);
            Assert.True(observer.Describe(window)!.IsViewable);
            Assert.False(program!.Exited.IsCompleted);
        }
        finally
        {
            holding.Dispose();
            program?.Kill();
        }
    }

    [Fact]
    public void Windows_ThatAreGoneAreAskedAboutWithoutHarm()
    {
        if (StandIn is null)
        {
            return;
        }

        using var windows = XcbWindowServer.TryConnect() ?? throw new InvalidOperationException("There is no X server.");
        const uint Nothing = 0x1FFFFFF0;

        Assert.Null(windows.Describe(Nothing));
        Assert.Null(windows.Locate(Nothing));
        Assert.False(windows.IsWithdrawn(Nothing));
        Assert.False(windows.Reparent(Nothing, windows.Root, 0, 0));
        windows.Withdraw(Nothing);
        windows.MoveResize(Nothing, 0, 0, 10, 10);
        windows.Map(Nothing);
        windows.Unmap(Nothing);
        windows.Protect(Nothing, true);
        windows.AskToClose(Nothing);
        windows.Drain();

        var holder = windows.CreateHolder();
        Assert.Equal(new WindowPlace(windows.Root, 0, 0, 640, 360, false), windows.Locate(holder));
    }
}
