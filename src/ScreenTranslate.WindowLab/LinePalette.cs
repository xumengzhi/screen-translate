using System.Drawing;
using System.Windows;
using ScreenTranslate.Prototype;
using MediaColor = System.Windows.Media.Color;

namespace ScreenTranslate.WindowLab;

internal static class LinePalette
{
    // Sample only the already selected client image, once per recognized page.
    internal static LineStyle? Sample(Bitmap image, Rectangle area, Int32Rect box)
    {
        int left = box.X - area.Left, right = left + box.Width;
        int top = box.Y - area.Top, bottom = top + box.Height;
        if (top < 2 || bottom + 1 >= image.Height || left < 0 || right > image.Width || box.Width < 1)
            return null;

        Color paper = image.GetPixel(left, top - 2);
        bool Matches(int x, int y)
        {
            Color sample = image.GetPixel(x, y);
            return Math.Abs(paper.R - sample.R) <= 6 && Math.Abs(paper.G - sample.G) <= 6
                && Math.Abs(paper.B - sample.B) <= 6;
        }

        // On artwork, gradients and busy backgrounds keep the opaque high-contrast strip.
        for (int i = 0; i <= 8; i++)
        {
            int x = left + (box.Width - 1) * i / 8;
            if (!Matches(x, top - 2) || !Matches(x, bottom + 1)) return null;
        }
        // A short label on its own patch of colour is likely a centred button.
        int outside = box.Height * 2;
        int middle = top + box.Height / 2;
        bool centered = box.Width <= 6 * box.Height && left >= outside && right + outside < image.Width
            && !Matches(left - outside, middle) && !Matches(right + outside, middle);
        int brightness = (299 * paper.R + 587 * paper.G + 114 * paper.B) / 1000;
        return new LineStyle(MediaColor.FromRgb(paper.R, paper.G, paper.B),
            brightness >= 135 ? MediaColor.FromRgb(18, 44, 40) : MediaColor.FromRgb(255, 255, 255), centered);
    }
}
