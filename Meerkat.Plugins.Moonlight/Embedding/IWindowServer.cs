namespace Meerkat.Plugins.Moonlight.Embedding;

/// <summary>What a program says about one of its windows.</summary>
/// <param name="Class">Both names of the window class, joined.</param>
/// <param name="ProcessId">The process that says the window is its own; null if it does not say.</param>
/// <param name="IsViewable">Whether the window is on the screen.</param>
public sealed record WindowInfo(string Title, string Class, int? ProcessId, bool IsViewable);

/// <summary>Where a window is, in pixels within its parent.</summary>
/// <param name="IsMapped">Whether it was asked to be shown, even if something around it is not.</param>
public readonly record struct WindowPlace(uint Parent, int X, int Y, int Width, int Height, bool IsMapped);

/// <summary>
/// The X server, as far as putting the window of another program into one of our own needs it. A window of
/// another program may vanish at any moment: whatever is asked about one that is gone answers so, or does nothing.
/// </summary>
public interface IWindowServer
{
    uint Root { get; }

    /// <summary>The windows of programs that are on the screen.</summary>
    IReadOnlyList<uint> Clients();

    WindowInfo? Describe(uint window);

    WindowPlace? Locate(uint window);

    /// <summary>Where the top left corner of a window is on the screen.</summary>
    (int X, int Y) PositionOnScreen(uint window);

    /// <summary>
    /// A window of our own that holds the foreign one. It is moved into the panel and out again, with the
    /// foreign window inside, and is never destroyed while Meerkat runs.
    /// </summary>
    uint CreateHolder();

    /// <summary>Takes a window off the screen and tells the window manager that it is no longer its to look after.</summary>
    void Withdraw(uint window);

    /// <summary>Whether the window manager has let go of a withdrawn window.</summary>
    bool IsWithdrawn(uint window);

    /// <summary>Puts a window into another one. False if it could not be done.</summary>
    bool Reparent(uint window, uint parent, int x, int y);

    void MoveResize(uint window, int x, int y, int width, int height);

    void Map(uint window);

    void Unmap(uint window);

    /// <summary>Asks the server to put the window back on the screen should Meerkat end with the window still held.</summary>
    void Protect(uint window, bool protect);

    /// <summary>Asks the program to close the window, as its close button would.</summary>
    void AskToClose(uint window);

    /// <summary>Throws away what the server sent unasked; to be called now and then.</summary>
    void Drain();
}
