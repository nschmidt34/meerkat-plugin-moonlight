using Meerkat.Plugins.Moonlight.Embedding;

namespace Meerkat.Plugins.Moonlight.Tests;

/// <summary>A clock that moves only when told.</summary>
internal sealed class ManualTime : TimeProvider
{
    private DateTimeOffset _now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan time) => _now += time;
}

internal sealed class FakeProcesses : IProcessTree
{
    public Dictionary<int, (int Parent, string Name)> Known { get; } = [];

    public int? ParentOf(int processId) => Known.TryGetValue(processId, out var process) ? process.Parent : null;

    public string? NameOf(int processId) => Known.TryGetValue(processId, out var process) ? process.Name : null;
}

internal sealed class FakeWindow
{
    public required uint Id { get; init; }

    public string Title { get; set; } = string.Empty;

    public string Class { get; set; } = string.Empty;

    public int? ProcessId { get; set; }

    public uint Parent { get; set; }

    public int X { get; set; }

    public int Y { get; set; }

    public int Width { get; set; }

    public int Height { get; set; }

    public bool IsMapped { get; set; }

    /// <summary>Whether the window manager still looks after it.</summary>
    public bool IsManaged { get; set; }

    public (uint Parent, int X, int Y, int Width, int Height, bool IsMapped) Place => (Parent, X, Y, Width, Height, IsMapped);
}

/// <summary>An X server with a window manager, as far as the plugin sees one.</summary>
internal sealed class FakeWindows : IWindowServer
{
    private const uint Frame = 2;
    private uint _next = 100;

    public uint Root => 1;

    public Dictionary<uint, FakeWindow> All { get; } = [];

    public HashSet<uint> Protected { get; } = [];

    public List<uint> AskedToClose { get; } = [];

    public List<uint> Holders { get; } = [];

    /// <summary>A window manager that does not let go of a withdrawn window.</summary>
    public bool KeepsHold { get; set; }

    /// <summary>A server that refuses to make a window.</summary>
    public bool RefusesHolder { get; set; }

    /// <summary>How often a window moves back after being shown inside another, as one of SDL does.</summary>
    public int SnapBacks { get; set; }

    /// <summary>A window on the screen, framed by the window manager.</summary>
    public FakeWindow Add(string title, int? process = null, string @class = "moonlight Moonlight", int width = 1280, int height = 720)
    {
        var window = new FakeWindow
        {
            Id = _next++,
            Title = title,
            Class = @class,
            ProcessId = process,
            Parent = Frame,
            Width = width,
            Height = height,
            IsMapped = true,
            IsManaged = true,
        };
        All.Add(window.Id, window);
        return window;
    }

    public IReadOnlyList<uint> Clients() => [.. All.Values.Where(window => window.IsManaged).Select(window => window.Id)];

    public WindowInfo? Describe(uint window) =>
        All.TryGetValue(window, out var found) ? new WindowInfo(found.Title, found.Class, found.ProcessId, found.IsMapped) : null;

    public WindowPlace? Locate(uint window) => All.TryGetValue(window, out var found)
        ? new WindowPlace(found.Parent, found.X, found.Y, found.Width, found.Height, found.IsMapped)
        : null;

    public (int X, int Y) PositionOnScreen(uint window) => (320, 180);

    public uint CreateHolder()
    {
        if (RefusesHolder)
        {
            throw new InvalidOperationException("The X server refused to create a window.");
        }

        var holder = _next++;
        All.Add(holder, new FakeWindow { Id = holder, Parent = Root, Width = 640, Height = 360 });
        Holders.Add(holder);
        return holder;
    }

    public void Withdraw(uint window)
    {
        if (All.TryGetValue(window, out var found))
        {
            found.IsMapped = false;
            if (!KeepsHold)
            {
                found.IsManaged = false;
                found.Parent = Root;
            }
        }
    }

    public bool IsWithdrawn(uint window) => All.TryGetValue(window, out var found) && !found.IsManaged && found.Parent == Root && !found.IsMapped;

    public bool Reparent(uint window, uint parent, int x, int y)
    {
        if (!All.TryGetValue(window, out var found) || (parent != Root && !All.ContainsKey(parent)))
        {
            return false;
        }

        (found.Parent, found.X, found.Y, found.IsManaged) = (parent, x, y, false);
        return true;
    }

    public void MoveResize(uint window, int x, int y, int width, int height)
    {
        if (All.TryGetValue(window, out var found))
        {
            (found.X, found.Y, found.Width, found.Height) = (x, y, width, height);
        }
    }

    public void Map(uint window)
    {
        if (!All.TryGetValue(window, out var found))
        {
            return;
        }

        found.IsMapped = true;
        if (found.Parent == Root)
        {
            (found.Parent, found.IsManaged) = (Frame, true);
        }
        else if (SnapBacks > 0)
        {
            SnapBacks--;
            (found.X, found.Y) = (128, 72);
        }
    }

    public void Unmap(uint window)
    {
        if (All.TryGetValue(window, out var found))
        {
            found.IsMapped = false;
        }
    }

    public void Protect(uint window, bool protect)
    {
        if (protect)
        {
            Protected.Add(window);
        }
        else
        {
            Protected.Remove(window);
        }
    }

    public void AskToClose(uint window) => AskedToClose.Add(window);

    public void Drain()
    {
    }
}
