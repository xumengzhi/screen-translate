using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using ScreenTranslate.Prototype;

namespace ScreenTranslate.WindowLab;

internal static class MotionOcr
{
    private const int Padding = 8;
    private sealed record Strip(Rectangle Source, bool LightInk, int Scale, int Top)
    {
        internal int Bottom => Top + Source.Height * Scale;
    }

    internal static Task<IReadOnlyList<ScreenText>> ReadAsync(Bitmap bitmap, Rectangle area, CancellationToken token) =>
        Task.Run(async () =>
        {
            var strips = Locate(bitmap, token);
            if (strips.Count == 0) return (IReadOnlyList<ScreenText>)Array.Empty<ScreenText>();

            // A single Tesseract invocation for all rows, independent of their screen positions.
            int width = strips.Max(s => s.Source.Width * s.Scale) + Padding * 2;
            int height = strips[^1].Bottom + Padding;
            // Highly textured footage can generate hundreds of false rows. Skip such a
            // frame instead of allocating an unbounded canvas or feeding a partial page.
            if ((long)width * height > 6_000_000 || width > 16384 || height > 16384)
                return Array.Empty<ScreenText>();
            using var png = new MemoryStream();
            using (var sheet = new Bitmap(width, height, PixelFormat.Format24bppRgb))
            {
                using var graphics = Graphics.FromImage(sheet);
                graphics.Clear(Color.White);
                // Leave small antialiased glyphs intact. Suppress low-contrast background
                // behind larger outlined captions; Tesseract expects dark ink on white.
                using var dark = AdjustInk(1.35f, 0);
                using var light = AdjustInk(-1, 1);
                using var outline = AdjustInk(-2, 1.95f);
                foreach (var strip in strips)
                {
                    token.ThrowIfCancellationRequested();
                    var r = strip.Source;
                    var output = new Rectangle(Padding, strip.Top, r.Width * strip.Scale, r.Height * strip.Scale);
                    var contrast = strip.LightInk ? (strip.Scale > 1 ? light : outline) : dark;
                    graphics.DrawImage(bitmap, output, r.X, r.Y, r.Width, r.Height, GraphicsUnit.Pixel, contrast);
                }
                sheet.Save(png, ImageFormat.Png);
            }
            var rows = await ScreenOcr.ReadImageAsync(png, new Rectangle(0, 0, width, height), token,
                separateBlocks: strips.Count > 1);
            var lines = new List<ScreenText>();
            foreach (var row in rows)
            {
                var box = row.Bounds;
                int middle = box.Y + box.Height / 2;
                var strip = strips.Find(s => s.Top <= middle && middle < s.Bottom);
                if (strip == null) continue;
                int scale = strip.Scale;
                var source = strip.Source;
                int left = source.Left + (box.X - Padding) / scale;
                int top = source.Top + (box.Y - strip.Top) / scale;
                int right = source.Left + (box.X + box.Width - Padding + scale - 1) / scale;
                int bottom = source.Top + (box.Y + box.Height - strip.Top + scale - 1) / scale;
                var rect = Rectangle.Intersect(source, Rectangle.FromLTRB(left, top, right, bottom));
                if (rect.Width > 0 && rect.Height > 0)
                    lines.Add(new ScreenText(row.Text, new(area.X + rect.X, area.Y + rect.Y, rect.Width, rect.Height)));
            }
            return lines;
        }, token);

    private static ImageAttributes AdjustInk(float gain, float offset)
    {
        var attributes = new ImageAttributes();
        attributes.SetColorMatrix(new ColorMatrix
        {
            Matrix00 = gain, Matrix11 = gain, Matrix22 = gain,
            Matrix40 = offset, Matrix41 = offset, Matrix42 = offset
        });
        return attributes;
    }

    private readonly record struct StrokeRow(int Left, int Right, int Pattern, int Polarity);

    // Group nearby edges. Distant high-contrast lights or a horizon are not a line of text.
    private static StrokeRow? FindStrokes(ReadOnlySpan<int> pixels, int minTransitions = 6)
    {
        int left = pixels.Length, right = 0, pattern = 0, polarity = 0;
        int count = 0, previous = 0, edge = -10, start = 0, end = 0;
        int balance = 0, before = 0;
        for (int x = 0; x < pixels.Length; x++)
        {
            int rgb = pixels[x];
            int luma = ((rgb >> 16 & 255) + 2 * (rgb >> 8 & 255) + (rgb & 255)) / 4;
            int shade = luma >= 184 ? 1 : luma <= 95 ? -1 : 0;
            if (shade == 0) continue;
            // Allow two antialiased pixels at a stroke boundary.
            if (shade != previous && x - edge <= 3)
            {
                if (x - end > 24) count = 0;
                if (count++ == 0) { start = edge; before = balance; }
                end = x;
                if (count >= minTransitions && end - start < count * 13)
                {
                    pattern = unchecked(pattern * 31 + end);
                    left = Math.Min(left, start);
                    right = end;
                    polarity += balance - before;
                    before = balance;
                }
            }
            previous = shade;
            edge = x;
            balance += shade;
        }
        return right > left ? new StrokeRow(left, right, pattern, polarity) : null;
    }

    private static List<Strip> Locate(Bitmap image, CancellationToken token)
    {
        var strips = new List<Strip>();
        var frame = new Rectangle(Point.Empty, image.Size);
        var pixels = new int[image.Width];
        var data = image.LockBits(frame, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            int first = -1, last = -1, left = image.Width, right = 0;
            int firstPattern = 0, previousInkBottom = 0, lastStroke = -1;
            bool varies = false;
            long polarity = 0;
            for (int y = 0; y <= image.Height; y++)
            {
                token.ThrowIfCancellationRequested();
                if (y < image.Height)
                {
                    Marshal.Copy(data.Scan0 + y * data.Stride, pixels, 0, pixels.Length);
                    if (FindStrokes(pixels) is { } row)
                    {
                        // A row of window bars has identical edge positions at every height.
                        if (first < 0) { first = y; firstPattern = row.Pattern; }
                        else if (row.Pattern != firstPattern) varies = true;
                        left = Math.Min(left, row.Left);
                        right = Math.Max(right, row.Right);
                        polarity += row.Polarity;
                        last = lastStroke = y;
                        continue;
                    }
                }
                if (first < 0) continue;
                // In large glyphs, horizontal strokes can leave a narrow band with
                // fewer edges. Bridge only continuous ink inside this text span.
                if (y < image.Height && y - last <= 6 && y == lastStroke + 1 &&
                    FindStrokes(pixels.AsSpan(left, right - left + 1), minTransitions: 4) != null)
                {
                    lastStroke = y;
                    continue;
                }
                if (y < image.Height && y - last <= 3) continue;
                int h = last - first + 1;
                if (varies && h is >= 6 and <= 160 && right - left >= 18)
                {
                    // Ascenders and punctuation have fewer transitions than the body of a row.
                    int vertical = Math.Max(6, h / 2);
                    int horizontal = Math.Min(16, h);
                    var rect = Rectangle.FromLTRB(left - horizontal, first - vertical,
                        right + horizontal, last + 1 + vertical);
                    rect.Intersect(frame);
                    // On tightly spaced captions the padding can copy strokes from
                    // the other line. Divide the gap between their actual ink bands.
                    if (strips.Count > 0 && strips[^1].Source.IntersectsWith(rect))
                    {
                        var prior = strips[^1].Source;
                        int split = Math.Clamp((previousInkBottom + first) / 2, rect.Top, prior.Bottom);
                        prior.Height = split - prior.Top;
                        strips[^1] = strips[^1] with { Source = prior };
                        // Avoid pulling background texture from below a subtitle panel.
                        int bottom = Math.Min(rect.Bottom, last + 1 + Math.Max(6, h / 3));
                        rect = Rectangle.FromLTRB(rect.Left, split, rect.Right, bottom);
                    }
                    int next = strips.Count == 0 ? Padding : strips[^1].Bottom + Padding * 2;
                    strips.Add(new Strip(rect, polarity < 0, h < 24 ? 2 : 1, next));
                    previousInkBottom = last + 1;
                }
                first = -1;
                varies = false;
                left = image.Width;
                right = 0;
                polarity = 0;
            }
        }
        finally
        {
            Array.Clear(pixels);
            image.UnlockBits(data);
        }
        return strips;
    }
}
