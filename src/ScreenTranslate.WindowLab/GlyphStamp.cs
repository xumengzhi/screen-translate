using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows;

namespace ScreenTranslate.WindowLab;

// Keep the shape of high-contrast strokes, not the moving image behind them.
internal sealed class GlyphStamp
{
    private readonly Rectangle crop;
    private readonly bool light;
    private readonly bool[] ink;
    private readonly int count;

    internal GlyphStamp(Bitmap frame, Rectangle area, Int32Rect box)
    {
        int margin = Math.Clamp(box.Height / 3, 3, 20);
        crop = Rectangle.Intersect(new(0, 0, frame.Width, frame.Height),
            new(box.X - area.X - margin, box.Y - area.Y, box.Width + margin * 2, box.Height));
        var pixels = Luma(frame);
        light = pixels.Count(p => p >= 175) < pixels.Count(p => p <= 110);
        ink = Array.ConvertAll(pixels, IsInk);
        count = ink.Count(p => p);
    }

    private bool IsInk(byte value) => light ? value >= 185 : value <= 80;

    internal bool Matches(Bitmap frame)
    {
        if (count < 10) return false;
        var pixels = Luma(frame);
        // A single changed character in a long line should also invalidate it.
        int differences = 0, local = 0;
        int size = Math.Max(8, crop.Height);
        var columns = new int[size];
        for (int x = 0; x < crop.Width; x++)
        {
            int changed = 0;
            for (int index = x; index < ink.Length; index += crop.Width)
                if (ink[index] != IsInk(pixels[index])) changed++;
            // Slide by one column so changes straddling a block edge are counted together.
            local += changed - columns[x % size];
            columns[x % size] = changed;
            differences += changed;
            if (local > Math.Max(6, size * size / 22) || differences > count / 12) return false;
        }
        return true;
    }

    private byte[] Luma(Bitmap frame)
    {
        var result = new byte[crop.Width * crop.Height];
        if (result.Length == 0) return result;
        var row = new int[crop.Width];
        var data = frame.LockBits(crop, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            int i = 0;
            for (int y = 0; y < crop.Height; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                foreach (int rgb in row)
                    result[i++] = (byte)(((rgb >> 16 & 255) + 2 * (rgb >> 8 & 255) + (rgb & 255)) / 4);
            }
        }
        finally { frame.UnlockBits(data); }
        return result;
    }
}
