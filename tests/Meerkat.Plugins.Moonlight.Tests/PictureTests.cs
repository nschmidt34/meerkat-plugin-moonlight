using System.Diagnostics;
using Meerkat.Plugins.Moonlight.Embedding;

namespace Meerkat.Plugins.Moonlight.Tests;

/// <summary>Finding the window of a stream, holding it and letting it go.</summary>
public class PictureTests
{
    private const int Moonlight = 500;
    private const string Title = "TOWER - Moonlight";

    private readonly FakeWindows _windows = new();
    private readonly FakeProcesses _processes = new();
    private readonly ManualTime _time = new();

    private StreamPicture Picture(double? aspectRatio = null)
    {
        _processes.Known[Moonlight] = (1, "moonlight");
        var holder = _windows.CreateHolder();
        var finder = new StreamWindowFinder(_windows, _processes, Moonlight, _windows.Clients());
        return new StreamPicture(_windows, finder, holder, _time, aspectRatio);
    }

    private void Run(StreamPicture picture, double seconds)
    {
        for (var tick = 0; tick < seconds * 10; tick++)
        {
            _time.Advance(TimeSpan.FromMilliseconds(100));
            picture.Tick();
        }
    }

    private (StreamPicture Picture, FakeWindow Window) Embedded()
    {
        var picture = Picture();
        var window = _windows.Add(Title, Moonlight);
        Run(picture, 2);
        Assert.Equal(PictureState.Inside, picture.State);
        return (picture, window);
    }

    [Fact]
    public void Picture_IsTakenIntoTheHolderAMomentAfterItAppears()
    {
        var picture = Picture();
        var window = _windows.Add(Title, Moonlight);

        Run(picture, 0.8);
        Assert.Equal((PictureState.Waiting, true), (picture.State, window.IsManaged));
        Run(picture, 0.6);

        Assert.Equal(PictureState.Inside, picture.State);
        Assert.Equal((picture.Holder, 0, 0, 640, 360, true), window.Place);
        Assert.Contains(window.Id, _windows.Protected);
        Assert.True(picture.HasAppeared);
        Assert.Null(picture.Problem);
    }

    [Fact]
    public void Picture_IsNeitherTheWindowOfMoonlightNorOneThatWasThereNorOneOfAnotherMoonlight()
    {
        var old = _windows.Add("LAPTOP - Moonlight", 77);
        var picture = Picture();
        _processes.Known[900] = (1, "moonlight");
        _processes.Known[901] = (1, "firefox");
        var dialog = _windows.Add("Moonlight", Moonlight);
        var other = _windows.Add("ATTIC - Moonlight", 900);
        var browser = _windows.Add("Notes about - Moonlight", 901, "Navigator firefox");

        Run(picture, 3);

        Assert.Equal(PictureState.Waiting, picture.State);
        Assert.All(new[] { old, dialog, other, browser }, window => Assert.True(window.IsManaged));
    }

    [Theory]
    // A process Moonlight started itself.
    [InlineData(501, "something")]
    // Its number is one of a sandbox: here it belongs to nobody, or to something that is not Moonlight.
    [InlineData(2, "moonlight Moonlight")]
    [InlineData(3, "com.moonlight_stream.Moonlight com.moonlight_stream.Moonlight")]
    [InlineData(null, "moonlight Moonlight")]
    public void Picture_IsKnownByItsProcessOrElseByItsClass(int? process, string @class)
    {
        _processes.Known[501] = (Moonlight, "moonlight-real");
        _processes.Known[3] = (2, "kworker");
        var picture = Picture();
        _windows.Add(Title, process, @class);

        Run(picture, 2);

        Assert.Equal(PictureState.Inside, picture.State);
    }

    [Fact]
    public void Picture_OfTheStartedProcessGoesBeforeOneThatOnlySaysItIsMoonlights()
    {
        var picture = Picture();
        var unknown = _windows.Add("ATTIC - Moonlight");
        var ours = _windows.Add(Title, Moonlight);

        Run(picture, 2);

        Assert.Equal(picture.Holder, ours.Parent);
        Assert.True(unknown.IsManaged);
    }

    [Fact]
    public void Picture_IsPutBackWhereItBelongsWhenItMovesItself()
    {
        _windows.SnapBacks = 2;
        var (picture, window) = Embedded();

        Assert.Equal((picture.Holder, 0, 0, 640, 360, true), window.Place);

        // Later as well, such as after SDL was told something about its old place.
        (window.X, window.Y, window.Width, window.Height) = (128, 72, 1280, 720);
        Run(picture, 0.2);
        Assert.Equal((picture.Holder, 0, 0, 640, 360, true), window.Place);
        Assert.Equal(PictureState.Inside, picture.State);
    }

    [Fact]
    public void Picture_FollowsTheSizeOfTheHolderButNotOneThatIsNotShown()
    {
        var (picture, window) = Embedded();
        var holder = _windows.All[picture.Holder];

        // Dragged wider, step by step, for longer than moving back would be put up with.
        for (var step = 0; step < 100; step++)
        {
            holder.Width = 650 + step;
            Run(picture, 0.1);
        }

        Assert.Equal((749, PictureState.Inside), (window.Width, picture.State));

        (holder.Width, holder.Height) = (1, 1);
        Run(picture, 1);
        Assert.Equal((749, 360), (window.Width, window.Height));
    }

    [Fact]
    public void Picture_ThatKeepsMovingIsLeftInAWindowOfItsOwn()
    {
        var (picture, window) = Embedded();

        for (var step = 0; step < 100 && picture.State == PictureState.Inside; step++)
        {
            window.X = 128;
            Run(picture, 0.1);
        }

        Assert.Equal(PictureState.Outside, picture.State);
        Assert.Contains("does not keep its place", picture.Problem);
        Assert.Equal((320, 180, 1280, 720), (window.X, window.Y, window.Width, window.Height));
        Assert.True(window is { IsManaged: true, IsMapped: true });
        Assert.DoesNotContain(window.Id, _windows.Protected);
    }

    [Fact]
    public void Picture_TakenBackByTheWindowManagerIsFetchedAFewTimes()
    {
        var (picture, window) = Embedded();

        _windows.Reparent(window.Id, _windows.Root, 0, 0);
        _windows.Map(window.Id);
        Run(picture, 0.5);
        Assert.Equal((PictureState.Inside, picture.Holder), (picture.State, window.Parent));

        for (var time = 0; time < 3; time++)
        {
            _windows.Reparent(window.Id, _windows.Root, 0, 0);
            _windows.Map(window.Id);
            Run(picture, 0.5);
        }

        Assert.Equal(PictureState.Outside, picture.State);
        Assert.Contains("does not stay", picture.Problem);
        Assert.True(window is { IsManaged: true, IsMapped: true });
    }

    [Fact]
    public void Picture_ThatTheWindowManagerKeepsStaysAWindowAndSaysSo()
    {
        _windows.KeepsHold = true;
        var picture = Picture();
        var window = _windows.Add(Title, Moonlight);

        Run(picture, 6);

        Assert.Equal(PictureState.Outside, picture.State);
        Assert.Contains("did not let go", picture.Problem);
        Assert.True(window.IsMapped);
        Assert.NotEqual(picture.Holder, window.Parent);
    }

    [Fact]
    public void Picture_WaitsForTheNextWindowWhenOneCloses()
    {
        var (picture, window) = Embedded();

        _windows.All.Remove(window.Id);
        Run(picture, 0.2);
        Assert.Equal((PictureState.Waiting, true), (picture.State, picture.HasAppeared));
        var next = _windows.Add(Title, Moonlight);
        Run(picture, 2);

        Assert.Equal(picture.Holder, next.Parent);
    }

    [Fact]
    public void Picture_PopsOutAndBackIn()
    {
        var (picture, window) = Embedded();
        var changes = 0;
        picture.Changed += (_, _) => changes++;

        picture.PopOut();
        Run(picture, 1);

        Assert.Equal((PictureState.Outside, 1), (picture.State, changes));
        Assert.True(window is { IsManaged: true, IsMapped: true });
        Assert.Equal((320, 180, 1280, 720), (window.X, window.Y, window.Width, window.Height));
        Assert.DoesNotContain(window.Id, _windows.Protected);
        Assert.Null(picture.Problem);

        picture.PopIn();
        Run(picture, 0.2);
        Assert.Equal((picture.Holder, 0, 0, 640, 360, true), window.Place);
        Assert.Equal(PictureState.Inside, picture.State);
    }

    [Fact]
    public void Picture_PoppedOutBeforeItCameIsLeftAloneUntilFetched()
    {
        var picture = Picture();
        picture.PopOut();
        var window = _windows.Add(Title, Moonlight);
        Run(picture, 3);
        Assert.Equal((PictureState.Outside, true), (picture.State, window.IsManaged));

        picture.PopIn();
        Run(picture, 2);

        Assert.Equal(picture.Holder, window.Parent);
    }

    [Fact]
    public void Release_AlsoGivesBackAWindowOnItsWayIn()
    {
        _windows.KeepsHold = true;
        var picture = Picture();
        var window = _windows.Add(Title, Moonlight);
        Run(picture, 1.4);
        Assert.Equal((PictureState.Entering, false), (picture.State, window.IsMapped));
        var changes = 0;
        picture.Changed += (_, _) => changes++;

        picture.Release();

        Assert.Equal((PictureState.Outside, true, 0), (picture.State, window.IsMapped, changes));

        // Meerkat that goes on after all hears of it on its own thread.
        Run(picture, 0.3);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void Picture_IsOverdueAfterAWhileAndStillTaken()
    {
        var picture = Picture();
        var dialog = _windows.Add("Moonlight", Moonlight);

        Run(picture, 19);
        Assert.False(picture.IsOverdue);
        Run(picture, 2);
        Assert.True(picture.IsOverdue);

        _windows.Add(Title, Moonlight);
        Run(picture, 2);
        Assert.Equal((PictureState.Inside, false), (picture.State, picture.IsOverdue));
        Assert.True(dialog.IsManaged);
    }

    [Fact]
    public void Close_AsksTheWindowIfThereIsOne()
    {
        var picture = Picture();
        Assert.False(picture.Close());
        var window = _windows.Add(Title, Moonlight);
        Run(picture, 2);

        Assert.True(picture.Close());

        Assert.Equal([window.Id], _windows.AskedToClose);
    }

    [Fact]
    public void Shape_IsTheResolutionThatWasSetOrElseThatOfTheWindow()
    {
        var picture = Picture();
        Assert.Equal(16.0 / 9, picture.AspectRatio);
        _windows.Add(Title, Moonlight, width: 1920, height: 1200);
        Run(picture, 2);
        Assert.Equal(1.6, picture.AspectRatio);

        var set = Picture(aspectRatio: 3440.0 / 1440);
        _windows.Add(Title, Moonlight, width: 1920, height: 1200);
        Run(set, 2);
        Assert.Equal(3440.0 / 1440, set.AspectRatio);
    }

    [Fact]
    public void ProcessTree_ReadsTheParentFromTheLineOfTheKernel()
    {
        Assert.Equal(1, ProcessTree.ParentFromStat("4242 (moonlight) S 1 4242 4242 0 -1"));
        // The name may hold spaces and brackets of its own.
        Assert.Equal(77, ProcessTree.ParentFromStat("4242 (Web Content) (x) S 77 4242 4242 0 -1"));
        Assert.Null(ProcessTree.ParentFromStat(null));
        Assert.Null(ProcessTree.ParentFromStat("4242 (moonlight)"));
        Assert.Null(ProcessTree.ParentFromStat("4242 (moonlight) S many"));
    }

    [Fact]
    public async Task ProcessTree_ReadsTheProcessesOfThisComputer()
    {
        var processes = new ProcessTree();
        using var started = Process.Start(new ProcessStartInfo(TestTool.Path, ["children"]) { UseShellExecute = false, RedirectStandardOutput = true })!;
        try
        {
            // The program says the number of the one it started, which is a child of it in turn.
            var child = int.Parse((await started.StandardOutput.ReadLineAsync())!, System.Globalization.CultureInfo.InvariantCulture);

            Assert.Equal(Environment.ProcessId, processes.ParentOf(started.Id));
            Assert.Equal(started.Id, processes.ParentOf(child));
            Assert.StartsWith("Meerkat.Plugins", processes.NameOf(child), StringComparison.Ordinal);
            Assert.True(processes.ParentOf(Environment.ProcessId) > 0);
            Assert.NotNull(processes.NameOf(Environment.ProcessId));
            Assert.Null(processes.ParentOf(int.MaxValue));
            Assert.Null(processes.NameOf(int.MaxValue));
        }
        finally
        {
            started.Kill(entireProcessTree: true);
        }
    }

    [Fact]
    public async Task ProcessTree_LetsTheFinderRecognizeAWindowOfAGrandchild()
    {
        using var started = Process.Start(new ProcessStartInfo(TestTool.Path, ["children"]) { UseShellExecute = false, RedirectStandardOutput = true })!;
        try
        {
            var child = int.Parse((await started.StandardOutput.ReadLineAsync())!, System.Globalization.CultureInfo.InvariantCulture);
            var windows = new FakeWindows();
            var window = windows.Add(Title, child);

            var found = new StreamWindowFinder(windows, new ProcessTree(), started.Id, []).Find();

            Assert.Equal(window.Id, found?.Window);
        }
        finally
        {
            started.Kill(entireProcessTree: true);
        }
    }
}
