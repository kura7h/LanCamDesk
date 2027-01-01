using Avalonia;
using Avalonia.Platform;
using LibVLCSharp.Avalonia;
using LibVLCSharp.Shared;

namespace LanCamDesk.Desktop.Views;

/// <summary>
/// Subclasses <see cref="VideoView"/> to ensure <see cref="MediaPlayer.Hwnd"/> is
/// attached whenever the Win32 child handle is created.
/// In <c>LibVLCSharp.Avalonia</c> 3.10.x, <c>CreateNativeControlCore</c> stores the
/// native handle without calling <c>Attach()</c>, which leaves <c>MediaPlayer.Hwnd</c>
/// at <see cref="IntPtr.Zero"/> when <see cref="VideoView.MediaPlayer"/> was already
/// bound via MVVM before the control became visible.
/// </summary>
public sealed class VlcVideoView : VideoView
{
    private IPlatformHandle? _nativeHandle;

    static VlcVideoView()
    {
        MediaPlayerProperty.Changed.AddClassHandler<VlcVideoView>((view, _) => view.AttachPlayerHandle());
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        var handle = base.CreateNativeControlCore(parent);
        _nativeHandle = handle;
        AttachPlayerHandle();
        return handle;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AttachPlayerHandle();
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        _nativeHandle = null;
        base.DestroyNativeControlCore(control);
    }

    private void AttachPlayerHandle()
    {
        if (!OperatingSystem.IsWindows()) return;
        if (MediaPlayer is not { } player || _nativeHandle is not { } handle || handle.Handle == IntPtr.Zero) return;

        if (player.Hwnd != handle.Handle)
        {
            player.Hwnd = handle.Handle;
        }
    }
}
