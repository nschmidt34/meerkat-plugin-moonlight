namespace Meerkat.Plugins.Moonlight.Embedding;

/// <summary>
/// Finds the window with the picture of a stream among all windows. Moonlight first shows a window of its own
/// called "Moonlight", which says what it is doing and what went wrong; the picture comes in a later one,
/// called after the host: "NAME - Moonlight".
/// </summary>
internal sealed class StreamWindowFinder
{
    private const string TitleEnd = " - Moonlight";
    private const string Program = "moonlight";

    private readonly IWindowServer _windows;
    private readonly IProcessTree _processes;
    private readonly int _processId;
    private readonly HashSet<uint> _before;

    /// <summary>To be made before Moonlight is started: what is on the screen by then is not its picture.</summary>
    /// <param name="windows">The X server.</param>
    /// <param name="processes">Tells which process a window belongs to.</param>
    /// <param name="processId">The process that was started for the stream, once it is.</param>
    /// <param name="before">The windows there were before it was started.</param>
    public StreamWindowFinder(IWindowServer windows, IProcessTree processes, int processId, IEnumerable<uint> before)
    {
        _windows = windows;
        _processes = processes;
        _processId = processId;
        _before = [.. before];
    }

    public (uint Window, WindowInfo Info)? Find()
    {
        (uint, WindowInfo)? unattributed = null;
        foreach (var window in _windows.Clients())
        {
            if (_before.Contains(window)
                || _windows.Describe(window) is not { IsViewable: true } info
                || !info.Title.EndsWith(TitleEnd, StringComparison.Ordinal))
            {
                continue;
            }

            if (info.ProcessId is { } owner && IsOurs(owner))
            {
                return (window, info);
            }

            // Packaged in a sandbox, Moonlight gives a process number of its own world. Then the window has
            // to say it is Moonlight's, and must not be that of another Moonlight that can be seen to run.
            if (info.Class.Contains(Program, StringComparison.OrdinalIgnoreCase)
                && !(info.ProcessId is { } other && _processes.NameOf(other)?.Contains(Program, StringComparison.OrdinalIgnoreCase) == true))
            {
                unattributed ??= (window, info);
            }
        }

        return unattributed;
    }

    private bool IsOurs(int processId)
    {
        for (var depth = 0; depth < 32 && processId > 1; depth++)
        {
            if (processId == _processId)
            {
                return true;
            }

            if (_processes.ParentOf(processId) is not { } parent)
            {
                return false;
            }

            processId = parent;
        }

        return false;
    }
}
