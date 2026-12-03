using Avalonia.Controls;
using Avalonia.Platform;

namespace Meerkat.Plugins.Moonlight.Views;

/// <summary>
/// Puts the holder of a stream into the window the control is in. The holder is not made here and not
/// destroyed here: Avalonia moves it out of the window when the control leaves, for instance when another
/// tab is chosen, and in again when it returns, with the picture inside and the stream running on.
/// </summary>
internal sealed class HolderHost(uint holder) : NativeControlHost
{
    public uint Holder { get; } = holder;

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent) =>
        parent.HandleDescriptor == "XID" ? new PlatformHandle((nint)Holder, "XID") : base.CreateNativeControlCore(parent);

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        if (control.Handle != (nint)Holder)
        {
            base.DestroyNativeControlCore(control);
        }
    }
}
