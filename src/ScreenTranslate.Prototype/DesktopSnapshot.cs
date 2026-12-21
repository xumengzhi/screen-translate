using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ScreenTranslate.Prototype;

// Whole-screen capture is built only into the legacy snapshot app.
internal static partial class ScreenOcr
{
    private const uint CopyLayeredPixels = 0x40CC0020; // SRCCOPY | CAPTUREBLT

    internal static Task<IReadOnlyList<ScreenText>> ReadAsync(CancellationToken token, bool japanese = false) => Task.Run(async () =>
    {
        token.ThrowIfCancellationRequested();
        Rectangle screen = Screen.PrimaryScreen?.Bounds
            ?? throw new InvalidOperationException("未找到主显示器。");

        using var image = new MemoryStream();
        using (var bitmap = new Bitmap(screen.Width, screen.Height, PixelFormat.Format24bppRgb))
        {
            CaptureScreen(bitmap, screen);
            bitmap.Save(image, ImageFormat.Png);
        }

        return await ReadImageAsync(image, screen, token, japanese).ConfigureAwait(false);
    }, token);

    private static void CaptureScreen(Bitmap bitmap, Rectangle screen)
    {
        nint source = GetDC(0);
        if (source == 0)
        {
            throw new InvalidOperationException("无法读取当前桌面。");
        }

        try
        {
            using var graphics = Graphics.FromImage(bitmap);
            nint target = graphics.GetHdc();
            try
            {
                if (!BitBlt(target, 0, 0, screen.Width, screen.Height, source, screen.X, screen.Y, CopyLayeredPixels))
                {
                    throw new InvalidOperationException("主显示器截图失败。", new Win32Exception(Marshal.GetLastPInvokeError()));
                }
            }
            finally
            {
                graphics.ReleaseHdc(target);
            }
        }
        finally
        {
            ReleaseDC(0, source);
        }
    }

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint deviceContext);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BitBlt(nint target, int x, int y, int width, int height, nint source,
        int sourceX, int sourceY, uint rasterOperation);
}
