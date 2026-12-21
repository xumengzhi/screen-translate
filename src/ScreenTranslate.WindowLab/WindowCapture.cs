using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ScreenTranslate.WindowLab;

internal static class WindowCapture
{
    private const uint PwClientOnly = 1, PwRenderFullContent = 2, DwmwaCloaked = 14;
    private static int busy;

    // PerMonitorV2 callers use physical pixels, including negative monitor origins.
    internal static Rectangle? ClientArea(nint hwnd)
    {
        if (hwnd == 0 || hwnd == GetDesktopWindow() || hwnd == GetShellWindow() ||
            !IsWindowVisible(hwnd) || IsIconic(hwnd) || IsHungAppWindow(hwnd) ||
            DwmGetWindowAttribute(hwnd, DwmwaCloaked, out int cloaked, sizeof(int)) != 0 || cloaked != 0 ||
            !GetClientRect(hwnd, out var rect) || rect.Right <= 0 || rect.Bottom <= 0)
            return null;

        // Mapping both corners also handles mirrored windows. Zero displacement is valid.
        if (MapWindowPoints(hwnd, 0, ref rect, 2) == 0 && Marshal.GetLastPInvokeError() != 0)
            return null;
        return Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
    }

    internal static async Task<Bitmap?> ReadAsync(nint hwnd, Rectangle bounds, CancellationToken token)
    {
        if (token.IsCancellationRequested || Interlocked.Exchange(ref busy, 1) != 0)
            return null;

        // PrintWindow can block inside the target. Keep the slot until it actually
        // returns, even if the caller has already timed out or cancelled.
        var result = new TaskCompletionSource<Bitmap?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(750);
        using var registration = deadline.Token.Register(() => result.TrySetResult(null));
        _ = Task.Run(() =>
        {
            Bitmap? frame = null;
            bool valid = false;
            try
            {
                if (result.Task.IsCompleted || ClientArea(hwnd) != bounds)
                    return;

                frame = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppRgb);
                valid = PrintClient(hwnd, frame) && !result.Task.IsCompleted &&
                    ClientArea(hwnd) == bounds && !IsUniform(frame);
            }
            catch (Exception error) when (error is ArgumentException or ExternalException or OutOfMemoryException)
            {
                // A failed GDI+ allocation or render is an unavailable frame.
            }
            finally
            {
                // Allow an immediate next read. A late frame still belongs to this worker.
                Volatile.Write(ref busy, 0);
                bool delivered = result.TrySetResult(valid ? frame : null);
                if (!valid || !delivered) frame?.Dispose();
            }
        });
        return await result.Task.ConfigureAwait(false);
    }

    private static bool PrintClient(nint hwnd, Bitmap frame)
    {
        using var graphics = Graphics.FromImage(frame);
        nint target = graphics.GetHdc();
        try { return PrintWindow(hwnd, target, PwRenderFullContent | PwClientOnly); }
        finally { graphics.ReleaseHdc(target); }
    }

    private static bool IsUniform(Bitmap frame)
    {
        // Check every RGB pixel until a difference is found, so sparse text survives.
        var row = new int[frame.Width];
        var data = frame.LockBits(new Rectangle(Point.Empty, frame.Size), ImageLockMode.ReadOnly, frame.PixelFormat);
        try
        {
            int first = Marshal.ReadInt32(data.Scan0) & 0xFFFFFF;
            for (int y = 0; y < data.Height; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                foreach (int pixel in row)
                    if ((pixel & 0xFFFFFF) != first)
                        return false;
            }
            return true;
        }
        finally { frame.UnlockBits(data); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern nint GetDesktopWindow();
    [DllImport("user32.dll")] private static extern nint GetShellWindow();
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern int MapWindowPoints(nint source, nint target, ref Rect rect, uint count);
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, uint attribute, out int value, int size);
    [DllImport("user32.dll")] private static extern bool PrintWindow(nint hwnd, nint hdc, uint flags);
}
