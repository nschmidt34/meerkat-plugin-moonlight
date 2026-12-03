using System.Runtime.InteropServices;
using System.Text;

namespace Meerkat.Plugins.Moonlight.Embedding;

/// <summary>
/// Talks to the X server over a connection of its own, which on a Wayland desktop is XWayland. XCB is used
/// rather than Xlib: a request about a window that has just vanished comes back as an error of that request,
/// while Xlib hands it to a handler for the whole process, which is Meerkat's. XCB may be used from any thread.
/// </summary>
internal sealed class XcbWindowServer : IWindowServer, IDisposable
{
    private const string Xcb = "libxcb.so.1";
    private const string XcbXfixes = "libxcb-xfixes.so.0";

    private const byte MapStateUnmapped = 0;
    private const byte MapStateViewable = 2;
    private const ushort InputOutput = 1;
    private const uint BackPixel = 1 << 1;
    private const uint OverrideRedirect = 1 << 9;
    private const ushort ConfigureXywh = 1 | 2 | 4 | 8;
    private const uint SubstructureNotifyAndRedirect = (1 << 19) | (1 << 20);
    private const byte UnmapNotify = 18;
    private const byte ClientMessage = 33;
    private const uint AnyPropertyType = 0;
    private const int MaxDepth = 4;

    private readonly nint _connection;
    private readonly bool _hasXfixes;
    private readonly uint _blackPixel;
    private readonly uint _netClientList;
    private readonly uint _netWmName;
    private readonly uint _netWmPid;
    private readonly uint _wmName;
    private readonly uint _wmClass;
    private readonly uint _wmState;
    private readonly uint _wmProtocols;
    private readonly uint _wmDeleteWindow;
    private bool _disposed;

    private XcbWindowServer(nint connection, uint root, uint blackPixel)
    {
        _connection = connection;
        Root = root;
        _blackPixel = blackPixel;
        _netClientList = Atom("_NET_CLIENT_LIST");
        _netWmName = Atom("_NET_WM_NAME");
        _netWmPid = Atom("_NET_WM_PID");
        _wmName = Atom("WM_NAME");
        _wmClass = Atom("WM_CLASS");
        _wmState = Atom("WM_STATE");
        _wmProtocols = Atom("WM_PROTOCOLS");
        _wmDeleteWindow = Atom("WM_DELETE_WINDOW");
        _hasXfixes = QueryXfixes();
    }

    public uint Root { get; }

    /// <summary>The X server of this session; null if there is none to talk to.</summary>
    public static XcbWindowServer? TryConnect()
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
        {
            return null;
        }

        try
        {
            var connection = xcb_connect(0, out var screen);
            if (xcb_connection_has_error(connection) != 0)
            {
                xcb_disconnect(connection);
                return null;
            }

            var screens = xcb_setup_roots_iterator(xcb_get_setup(connection));
            for (var index = 0; index < screen && screens.Remaining > 1; index++)
            {
                xcb_screen_next(ref screens);
            }

            // xcb_screen_t: root, default_colormap, white_pixel, black_pixel, …
            return new XcbWindowServer(connection, (uint)Marshal.ReadInt32(screens.Data), (uint)Marshal.ReadInt32(screens.Data, 12));
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    public IReadOnlyList<uint> Clients()
    {
        // The window manager lists the windows it looks after; without that the tree has to be searched.
        if (Property(Root, _netClientList) is { Length: > 0 } list)
        {
            var clients = new List<uint>(list.Length / 4);
            for (var offset = 0; offset + 4 <= list.Length; offset += 4)
            {
                clients.Add(BitConverter.ToUInt32(list, offset));
            }

            return clients;
        }

        var found = new List<uint>();
        Walk(Root, 0, found);
        return found;
    }

    public WindowInfo? Describe(uint window)
    {
        if (MapState(window) is not { } state)
        {
            return null;
        }

        var title = Property(window, _netWmName) is { Length: > 0 } utf8
            ? Encoding.UTF8.GetString(utf8)
            : Encoding.Latin1.GetString(Property(window, _wmName) ?? []);
        var classes = Encoding.Latin1.GetString(Property(window, _wmClass) ?? []).Replace('\0', ' ').Trim();
        int? process = Property(window, _netWmPid) is { Length: >= 4 } pid ? BitConverter.ToInt32(pid) : null;
        return new WindowInfo(title.TrimEnd('\0'), classes, process, state == MapStateViewable);
    }

    public WindowPlace? Locate(uint window)
    {
        if (MapState(window) is not { } state)
        {
            return null;
        }

        var geometry = xcb_get_geometry_reply(_connection, xcb_get_geometry(_connection, window), 0);
        if (geometry == 0)
        {
            return null;
        }

        var tree = xcb_query_tree_reply(_connection, xcb_query_tree(_connection, window), 0);
        if (tree == 0)
        {
            Marshal.FreeHGlobal(geometry);
            return null;
        }

        // xcb_get_geometry_reply_t: …, root @8, x @12, y @14, width @16, height @18. xcb_query_tree_reply_t: parent @12.
        var place = new WindowPlace(
            (uint)Marshal.ReadInt32(tree, 12),
            Marshal.ReadInt16(geometry, 12),
            Marshal.ReadInt16(geometry, 14),
            (ushort)Marshal.ReadInt16(geometry, 16),
            (ushort)Marshal.ReadInt16(geometry, 18),
            state != MapStateUnmapped);
        Marshal.FreeHGlobal(geometry);
        Marshal.FreeHGlobal(tree);
        return place;
    }

    public (int X, int Y) PositionOnScreen(uint window)
    {
        var reply = xcb_translate_coordinates_reply(_connection, xcb_translate_coordinates(_connection, window, Root, 0, 0), 0);
        if (reply == 0)
        {
            return (0, 0);
        }

        // xcb_translate_coordinates_reply_t: …, child @8, dst_x @12, dst_y @14.
        var position = (Marshal.ReadInt16(reply, 12), Marshal.ReadInt16(reply, 14));
        Marshal.FreeHGlobal(reply);
        return position;
    }

    public uint CreateHolder()
    {
        var holder = xcb_generate_id(_connection);

        // The visual of the screen, not that of the parent: the panel is a window with transparency, and the
        // picture must not become part of it. The values go in the order of their bits.
        uint[] values = [_blackPixel, 1];
        var failed = Failed(xcb_create_window_checked(
            _connection, 0, holder, Root, 0, 0, 640, 360, 0, InputOutput, 0, BackPixel | OverrideRedirect, values));
        return failed ? throw new InvalidOperationException("The X server refused to create a window.") : holder;
    }

    public void Withdraw(uint window)
    {
        Failed(xcb_unmap_window_checked(_connection, window));

        // ICCCM 4.1.4: whoever withdraws a window says so to the root window as well.
        var message = new byte[32];
        message[0] = UnmapNotify;
        BitConverter.TryWriteBytes(message.AsSpan(4), Root);
        BitConverter.TryWriteBytes(message.AsSpan(8), window);
        Failed(xcb_send_event_checked(_connection, 0, Root, SubstructureNotifyAndRedirect, message));
    }

    public bool IsWithdrawn(uint window)
    {
        if (Locate(window) is not { } place || place.Parent != Root || place.IsMapped)
        {
            return false;
        }

        // WM_STATE is gone, or says Withdrawn (0), once the window manager is done with the window.
        return Property(window, _wmState) is not { Length: >= 4 } state || BitConverter.ToUInt32(state) == 0;
    }

    public bool Reparent(uint window, uint parent, int x, int y) =>
        !Failed(xcb_reparent_window_checked(_connection, window, parent, Short(x), Short(y)));

    public void MoveResize(uint window, int x, int y, int width, int height)
    {
        uint[] values = [unchecked((uint)x), unchecked((uint)y), (uint)Math.Max(1, width), (uint)Math.Max(1, height)];
        Failed(xcb_configure_window_checked(_connection, window, ConfigureXywh, values));
    }

    public void Map(uint window) => Failed(xcb_map_window_checked(_connection, window));

    public void Unmap(uint window) => Failed(xcb_unmap_window_checked(_connection, window));

    public void Protect(uint window, bool protect)
    {
        var mode = (byte)(protect ? 0 : 1);

        // XFixes can say where the window goes: to the root window, shown. The plain request would leave it
        // in the nearest window that is not ours, which is one of the panel and goes down with Meerkat.
        if (_hasXfixes)
        {
            Failed(xcb_xfixes_change_save_set_checked(_connection, mode, 1, 0, window));
        }
        else
        {
            Failed(xcb_change_save_set_checked(_connection, mode, window));
        }
    }

    public void AskToClose(uint window)
    {
        var message = new byte[32];
        message[0] = ClientMessage;
        message[1] = 32;
        BitConverter.TryWriteBytes(message.AsSpan(4), window);
        BitConverter.TryWriteBytes(message.AsSpan(8), _wmProtocols);
        BitConverter.TryWriteBytes(message.AsSpan(12), _wmDeleteWindow);
        Failed(xcb_send_event_checked(_connection, 0, window, 0, message));
    }

    public void Drain()
    {
        nint received;
        while ((received = xcb_poll_for_event(_connection)) != 0)
        {
            Marshal.FreeHGlobal(received);
        }
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            xcb_disconnect(_connection);
        }
    }

    private static short Short(int value) => (short)Math.Clamp(value, short.MinValue, short.MaxValue);

    // Waits until the server has dealt with the request, so that what follows on other connections finds it done.
    private bool Failed(uint cookie)
    {
        var error = xcb_request_check(_connection, cookie);
        if (error == 0)
        {
            return false;
        }

        Marshal.FreeHGlobal(error);
        return true;
    }

    private byte? MapState(uint window)
    {
        var reply = xcb_get_window_attributes_reply(_connection, xcb_get_window_attributes(_connection, window), 0);
        if (reply == 0)
        {
            return null;
        }

        // xcb_get_window_attributes_reply_t: map_state @26.
        var state = Marshal.ReadByte(reply, 26);
        Marshal.FreeHGlobal(reply);
        return state;
    }

    /// <summary>The windows directly inside another one.</summary>
    internal IReadOnlyList<uint> ChildrenOf(uint window)
    {
        var reply = xcb_query_tree_reply(_connection, xcb_query_tree(_connection, window), 0);
        if (reply == 0)
        {
            return [];
        }

        var children = new int[xcb_query_tree_children_length(reply)];
        if (children.Length > 0)
        {
            Marshal.Copy(xcb_query_tree_children(reply), children, 0, children.Length);
        }

        Marshal.FreeHGlobal(reply);
        return [.. children.Select(child => (uint)child)];
    }

    private void Walk(uint window, int depth, List<uint> found)
    {
        foreach (var child in ChildrenOf(window))
        {
            found.Add(child);
            if (depth < MaxDepth)
            {
                Walk(child, depth + 1, found);
            }
        }
    }

    private byte[]? Property(uint window, uint property)
    {
        var reply = xcb_get_property_reply(_connection, xcb_get_property(_connection, 0, window, property, AnyPropertyType, 0, 4096), 0);
        if (reply == 0)
        {
            return null;
        }

        var length = xcb_get_property_value_length(reply);
        var value = new byte[Math.Max(0, length)];
        if (value.Length > 0)
        {
            Marshal.Copy(xcb_get_property_value(reply), value, 0, value.Length);
        }

        Marshal.FreeHGlobal(reply);
        return value.Length > 0 ? value : null;
    }

    private uint Atom(string name)
    {
        var bytes = Encoding.ASCII.GetBytes(name);
        var reply = xcb_intern_atom_reply(_connection, xcb_intern_atom(_connection, 0, (ushort)bytes.Length, bytes), 0);
        if (reply == 0)
        {
            return 0;
        }

        // xcb_intern_atom_reply_t: atom @8.
        var atom = (uint)Marshal.ReadInt32(reply, 8);
        Marshal.FreeHGlobal(reply);
        return atom;
    }

    private bool QueryXfixes()
    {
        try
        {
            // The version has to be asked before the extension takes any request.
            var reply = xcb_xfixes_query_version_reply(_connection, xcb_xfixes_query_version(_connection, 5, 0), 0);
            if (reply == 0)
            {
                return false;
            }

            Marshal.FreeHGlobal(reply);
            return true;
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    // Replies and errors are allocated with malloc and freed with Marshal.FreeHGlobal, which is free here.
    // A cookie is a struct of one 32 bit number and travels like it.
    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenIterator
    {
        public nint Data;
        public int Remaining;
        public int Index;
    }

#pragma warning disable IDE1006 // The names of the C library.
    [DllImport(Xcb)]
    private static extern nint xcb_connect(nint display, out int screen);

    [DllImport(Xcb)]
    private static extern int xcb_connection_has_error(nint connection);

    [DllImport(Xcb)]
    private static extern void xcb_disconnect(nint connection);

    [DllImport(Xcb)]
    private static extern nint xcb_get_setup(nint connection);

    [DllImport(Xcb)]
    private static extern ScreenIterator xcb_setup_roots_iterator(nint setup);

    [DllImport(Xcb)]
    private static extern void xcb_screen_next(ref ScreenIterator screens);

    [DllImport(Xcb)]
    private static extern uint xcb_generate_id(nint connection);

    [DllImport(Xcb)]
    private static extern nint xcb_request_check(nint connection, uint cookie);

    [DllImport(Xcb)]
    private static extern nint xcb_poll_for_event(nint connection);

    [DllImport(Xcb)]
    private static extern uint xcb_create_window_checked(
        nint connection, byte depth, uint window, uint parent, short x, short y, ushort width, ushort height,
        ushort border, ushort windowClass, uint visual, uint mask, uint[] values);

    [DllImport(Xcb)]
    private static extern uint xcb_unmap_window_checked(nint connection, uint window);

    [DllImport(Xcb)]
    private static extern uint xcb_map_window_checked(nint connection, uint window);

    [DllImport(Xcb)]
    private static extern uint xcb_reparent_window_checked(nint connection, uint window, uint parent, short x, short y);

    [DllImport(Xcb)]
    private static extern uint xcb_configure_window_checked(nint connection, uint window, ushort mask, uint[] values);

    [DllImport(Xcb)]
    private static extern uint xcb_send_event_checked(nint connection, byte propagate, uint destination, uint mask, byte[] message);

    [DllImport(Xcb)]
    private static extern uint xcb_change_save_set_checked(nint connection, byte mode, uint window);

    [DllImport(Xcb)]
    private static extern uint xcb_get_geometry(nint connection, uint window);

    [DllImport(Xcb)]
    private static extern nint xcb_get_geometry_reply(nint connection, uint cookie, nint error);

    [DllImport(Xcb)]
    private static extern uint xcb_get_window_attributes(nint connection, uint window);

    [DllImport(Xcb)]
    private static extern nint xcb_get_window_attributes_reply(nint connection, uint cookie, nint error);

    [DllImport(Xcb)]
    private static extern uint xcb_query_tree(nint connection, uint window);

    [DllImport(Xcb)]
    private static extern nint xcb_query_tree_reply(nint connection, uint cookie, nint error);

    [DllImport(Xcb)]
    private static extern nint xcb_query_tree_children(nint reply);

    [DllImport(Xcb)]
    private static extern int xcb_query_tree_children_length(nint reply);

    [DllImport(Xcb)]
    private static extern uint xcb_translate_coordinates(nint connection, uint source, uint destination, short x, short y);

    [DllImport(Xcb)]
    private static extern nint xcb_translate_coordinates_reply(nint connection, uint cookie, nint error);

    [DllImport(Xcb)]
    private static extern uint xcb_get_property(nint connection, byte delete, uint window, uint property, uint type, uint offset, uint length);

    [DllImport(Xcb)]
    private static extern nint xcb_get_property_reply(nint connection, uint cookie, nint error);

    [DllImport(Xcb)]
    private static extern nint xcb_get_property_value(nint reply);

    [DllImport(Xcb)]
    private static extern int xcb_get_property_value_length(nint reply);

    [DllImport(Xcb)]
    private static extern uint xcb_intern_atom(nint connection, byte onlyIfExists, ushort length, byte[] name);

    [DllImport(Xcb)]
    private static extern nint xcb_intern_atom_reply(nint connection, uint cookie, nint error);

    [DllImport(XcbXfixes)]
    private static extern uint xcb_xfixes_query_version(nint connection, uint major, uint minor);

    [DllImport(XcbXfixes)]
    private static extern nint xcb_xfixes_query_version_reply(nint connection, uint cookie, nint error);

    [DllImport(XcbXfixes)]
    private static extern uint xcb_xfixes_change_save_set_checked(nint connection, byte mode, byte target, byte map, uint window);
#pragma warning restore IDE1006
}
