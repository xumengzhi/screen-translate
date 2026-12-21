using System.Runtime.InteropServices;

namespace ScreenTranslate.Prototype;

internal static class NativeMethods
{
    internal const int HotkeyMessage = 0x0312;
    internal const uint ModControl = 0x0002;
    internal const uint ModShift = 0x0004;
    internal const uint ModNoRepeat = 0x4000;
    internal const uint VirtualKeyF9 = 0x78;
    internal const uint VirtualKeyF8 = 0x77;

    internal const int ExtendedWindowStyle = -20;
    internal const int WindowTransparent = 0x00000020;
    internal const int WindowTool = 0x00000080;
    internal const int WindowNoActivate = 0x08000000;
    internal const uint PositionNoActivate = 0x0010;
    internal const uint PositionNoOwnerZOrder = 0x0200;
    internal static readonly nint TopmostWindow = -1;

    [StructLayout(LayoutKind.Sequential)]
    internal struct WindowRect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    internal static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetWindowRect(nint window, out WindowRect rect);

    [DllImport("dwmapi.dll")]
    internal static extern int DwmFlush();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool UnregisterHotKey(nint window, int id);

    // GWL_EXSTYLE is a 32-bit value on both x86 and x64.
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    internal static extern int GetWindowLong(nint window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    internal static extern int SetWindowLong(nint window, int index, int value);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
}
