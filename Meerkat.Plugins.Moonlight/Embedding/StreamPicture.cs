namespace Meerkat.Plugins.Moonlight.Embedding;

public enum PictureState
{
    /// <summary>Moonlight has not shown a window with a picture yet, or the one it had is gone.</summary>
    Waiting,

    /// <summary>The window manager was asked to let go of the window.</summary>
    Entering,

    /// <summary>The window is in the holder.</summary>
    Inside,

    /// <summary>The window is on its own: asked for, or because it could not be held.</summary>
    Outside,
}

/// <summary>
/// The picture of one stream: finds its window, puts it into a holder of our own and keeps it filling that,
/// and lets it go again. Everything happens in <see cref="Tick"/>, which is to be called several times a
/// second; nothing waits. All members may be called from any thread, as Meerkat may be told to end by a signal.
/// </summary>
public sealed class StreamPicture
{
    /// <summary>A holder smaller than this is not being shown; the window keeps the size it had.</summary>
    internal const int SmallestSize = 32;

    internal static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan LetGoTime = TimeSpan.FromSeconds(3);
    internal static readonly TimeSpan OverdueTime = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan SearchPause = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan CountingTime = TimeSpan.FromSeconds(5);

    // SDL moves its window back once or twice after it was put somewhere. One that keeps doing so will not stay.
    private const int MostCorrections = 40;
    private const int MostEscapes = 3;

    private readonly Lock _gate = new();
    private readonly IWindowServer _windows;
    private readonly StreamWindowFinder _finder;
    private readonly TimeProvider _timeProvider;

    private uint _window;
    private (int X, int Y, int Width, int Height) _own;
    private (int Width, int Height) _size;
    private DateTimeOffset _waitingSince;
    private DateTimeOffset _searched;
    private DateTimeOffset _since;
    private DateTimeOffset _countingSince;
    private int _corrections;
    private int _escapes;
    private bool _isUntold;

    internal StreamPicture(IWindowServer windows, StreamWindowFinder finder, uint holder, TimeProvider timeProvider, double? aspectRatio)
    {
        _windows = windows;
        _finder = finder;
        Holder = holder;
        _timeProvider = timeProvider;
        AspectRatio = aspectRatio ?? (16.0 / 9);
        IsAspectGiven = aspectRatio is not null;
        _waitingSince = timeProvider.GetUtcNow();
    }

    /// <summary>The window of our own that holds the picture; for the view to put into the panel.</summary>
    public uint Holder { get; }

    public PictureState State { get; private set; }

    /// <summary>Width by height of the picture.</summary>
    public double AspectRatio { get; private set; }

    private bool IsAspectGiven { get; }

    /// <summary>Whether a picture was ever seen.</summary>
    public bool HasAppeared { get; private set; }

    /// <summary>Whether it takes unusually long for a picture to come.</summary>
    public bool IsOverdue { get; private set; }

    /// <summary>Why the picture is not in the holder although it should be.</summary>
    public string? Problem { get; private set; }

    /// <summary>Raised when one of the properties changed, on the thread that called.</summary>
    public event EventHandler? Changed;

    public void Tick()
    {
        bool changed;
        lock (_gate)
        {
            var before = Facts();
            _windows.Drain();
            switch (State)
            {
                case PictureState.Waiting:
                    Wait();
                    break;
                case PictureState.Entering:
                    Enter();
                    break;
                case PictureState.Inside:
                    Hold();
                    break;
                default:
                    if (_window != 0 && _windows.Locate(_window) is null)
                    {
                        _window = 0;
                    }

                    break;
            }

            changed = before != Facts() || _isUntold;
            _isUntold = false;
        }

        Tell(changed);
    }

    /// <summary>
    /// Gives the window back without telling anybody, for when Meerkat is about to end. Unlike
    /// <see cref="PopOut"/> this may be called while another thread shows what <see cref="Changed"/> told.
    /// </summary>
    public void Release()
    {
        lock (_gate)
        {
            LetGo();
            State = PictureState.Outside;

            // Told by the next Tick, should there be one: Meerkat may go on after all.
            _isUntold = true;
        }
    }

    /// <summary>Gives the stream a window of its own, or leaves it in the one it has.</summary>
    public void PopOut()
    {
        bool changed;
        lock (_gate)
        {
            var before = Facts();
            LetGo();
            State = PictureState.Outside;
            Problem = null;
            changed = before != Facts();
        }

        Tell(changed);
    }

    /// <summary>Takes the picture back into the holder.</summary>
    public void PopIn()
    {
        bool changed;
        lock (_gate)
        {
            if (State != PictureState.Outside)
            {
                return;
            }

            var before = Facts();
            Problem = null;
            _escapes = 0;
            if (_window != 0 && _windows.Locate(_window) is not null)
            {
                Remember();
                BeginEntering();
            }
            else
            {
                BeginWaiting();
            }

            changed = before != Facts();
        }

        Tell(changed);
    }

    /// <summary>Asks Moonlight to close the window, which ends the stream. False if there is no window to ask.</summary>
    public bool Close()
    {
        lock (_gate)
        {
            if (_window == 0 || _windows.Locate(_window) is null)
            {
                return false;
            }

            _windows.AskToClose(_window);
            return true;
        }
    }

    private (PictureState, double, bool, bool, string?) Facts() => (State, AspectRatio, HasAppeared, IsOverdue, Problem);

    private void Tell(bool changed)
    {
        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void BeginWaiting()
    {
        _window = 0;
        State = PictureState.Waiting;
        IsOverdue = false;
        _waitingSince = _timeProvider.GetUtcNow();
        _since = default;
    }

    private void Wait()
    {
        var now = _timeProvider.GetUtcNow();
        IsOverdue = now - _waitingSince >= OverdueTime;
        if (_window == 0)
        {
            if (now - _searched < SearchPause)
            {
                return;
            }

            _searched = now;
            if (_finder.Find() is not { } found)
            {
                return;
            }

            _window = found.Window;
            _since = now;
        }

        // Taken a moment after it appeared: SDL is still setting up a window it has just shown.
        if (_windows.Describe(_window) is not { IsViewable: true })
        {
            _window = 0;
        }
        else if (now - _since >= SettleTime)
        {
            HasAppeared = true;
            IsOverdue = false;
            Remember();
            BeginEntering();
        }
    }

    // Where the window was and how large, to give it back like that.
    private void Remember()
    {
        if (_windows.Locate(_window) is not { } place)
        {
            return;
        }

        var (x, y) = _windows.PositionOnScreen(_window);
        _own = (x, y, place.Width, place.Height);
        _size = (place.Width, place.Height);
        if (!IsAspectGiven && place is { Width: >= SmallestSize, Height: >= SmallestSize })
        {
            AspectRatio = (double)place.Width / place.Height;
        }
    }

    private void BeginEntering()
    {
        State = PictureState.Entering;
        _since = _timeProvider.GetUtcNow();
        _windows.Withdraw(_window);
    }

    private void Enter()
    {
        if (_windows.Locate(_window) is not { } place)
        {
            BeginWaiting();
            return;
        }

        var isLate = _timeProvider.GetUtcNow() - _since >= LetGoTime;

        // Taken before the window manager is done, it would take the window back.
        if (!_windows.IsWithdrawn(_window) && !(isLate && place.Parent == _windows.Root))
        {
            if (isLate)
            {
                Fail("The window manager did not let go of its window.");
            }

            return;
        }

        if (_windows.Locate(Holder) is null || !_windows.Reparent(_window, Holder, 0, 0))
        {
            Fail("Its window could not be moved.");
            return;
        }

        _windows.Protect(_window, true);
        Fill();
        _windows.Map(_window);
        State = PictureState.Inside;
        _since = _countingSince = _timeProvider.GetUtcNow();
        _corrections = 0;
    }

    private void Hold()
    {
        if (_windows.Locate(_window) is not { } place)
        {
            // Moonlight closed it: the stream ends, or it shows another window next.
            BeginWaiting();
            return;
        }

        var now = _timeProvider.GetUtcNow();
        if (place.Parent != Holder)
        {
            if (++_escapes > MostEscapes)
            {
                Fail("Its window does not stay there.");
            }
            else
            {
                BeginEntering();
            }

            return;
        }

        if (now - _countingSince >= CountingTime)
        {
            _countingSince = now;
            _corrections = 0;
        }

        if (!place.IsMapped && now - _since < LetGoTime)
        {
            _windows.Map(_window);
        }

        var wanted = Wanted();
        if ((place.X, place.Y, place.Width, place.Height) != (0, 0, wanted.Width, wanted.Height))
        {
            // A size of our own choosing is not counted: the panel is being resized.
            if ((place.X, place.Y) != (0, 0) || wanted == _size)
            {
                _corrections++;
            }

            Fill();
            if (_corrections > MostCorrections)
            {
                Fail("Its window does not keep its place there.");
            }
        }
    }

    private (int Width, int Height) Wanted() =>
        _windows.Locate(Holder) is { Width: >= SmallestSize, Height: >= SmallestSize } holder ? (holder.Width, holder.Height) : _size;

    private void Fill()
    {
        _size = Wanted();
        _windows.MoveResize(_window, 0, 0, _size.Width, _size.Height);
    }

    private void Fail(string reason)
    {
        LetGo();
        State = PictureState.Outside;
        Problem = $"The picture could not be put into the tab: {reason} The stream is in a window of its own.";
    }

    // Puts a window we hold, or were about to, back on the screen as a window of its own.
    private void LetGo()
    {
        if (_window == 0 || State is not (PictureState.Entering or PictureState.Inside) || _windows.Locate(_window) is not { } place)
        {
            return;
        }

        if (place.Parent == Holder)
        {
            _windows.Unmap(_window);
            _windows.Reparent(_window, _windows.Root, _own.X, _own.Y);
            _windows.Protect(_window, false);
        }

        _windows.MoveResize(_window, _own.X, _own.Y, _own.Width, _own.Height);
        _windows.Map(_window);
    }
}
