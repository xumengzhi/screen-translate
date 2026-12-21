using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using ScreenTranslate.Prototype;

namespace ScreenTranslate.WindowLab;

internal interface IWindowFocus
{
    nint Foreground { get; }
    bool Covered(WindowTarget target, Rectangle area, nint overlay);
}

internal sealed class DesktopFocus : IWindowFocus
{
    public nint Foreground => NativeMethods.GetForegroundWindow();
    public bool Covered(WindowTarget target, Rectangle area, nint overlay) => target.Obscured(area, overlay);
}

// Only keep an identity for windows the user has explicitly selected.
internal readonly record struct WindowTarget(nint Handle, uint ProcessId, uint ThreadId)
{
    public static WindowTarget Identify(nint handle)
    {
        uint thread = GetWindowThreadProcessId(handle, out var pid);
        return new WindowTarget(handle, pid, thread);
    }

    internal bool Current => Handle != 0 && ThreadId != 0 && this == Identify(Handle);

    internal string Title()
    {
        var title = new StringBuilder(512);
        GetWindowText(Handle, title, title.Capacity);
        return title.ToString();
    }

    // A floating notification or menu above the target should not receive an overlay.
    internal bool Obscured(Rectangle bounds, nint overlay)
    {
        nint above = GetWindow(Handle, 3); // GW_HWNDPREV
        for (int i = 0; above != 0 && i < 512; i++, above = GetWindow(above, 3))
        {
            if (above == overlay || !IsWindowVisible(above)) continue;
            if (DwmGetWindowAttribute(above, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                continue;
            if (NativeMethods.GetWindowRect(above, out var r)
                && bounds.IntersectsWith(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom)))
                return true;
        }
        return above != 0;
    }

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint hwnd, StringBuilder text, int length);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint direction);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, uint key, out int value, int size);
}

// HWNDs can be recycled even by the same thread. Retire a selection when Windows destroys it.
internal sealed class WindowLifetime : IDisposable
{
    private delegate void WinEvent(nint hook, uint evt, nint hwnd, int obj, int child, uint thread, uint time);
    private readonly WinEvent callback;
    private readonly nint hook;
    internal bool Available => hook != 0;

    internal WindowLifetime(Action<nint> destroyed)
    {
        callback = (_, _, hwnd, obj, child, _, _) =>
        {
            if (hwnd != 0 && obj == 0 && child == 0) destroyed(hwnd);
        };
        const uint objectDestroy = 0x8001;
        hook = SetWinEventHook(objectDestroy, objectDestroy, 0, callback, 0, 0, 2);
    }

    public void Dispose()
    {
        if (hook != 0) UnhookWinEvent(hook);
        GC.KeepAlive(callback);
    }

    [DllImport("user32.dll")] private static extern nint SetWinEventHook(
        uint first, uint last, nint module, WinEvent callback, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
}
