using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text.Json;
using ScreenTranslate.WindowLab;
using Media = System.Windows.Media;
using Wpf = System.Windows;
using Imaging = System.Windows.Media.Imaging;

string artifacts = Path.GetFullPath("../../../../../artifacts", AppContext.BaseDirectory);
string ocr = args.Length > 0 ? Path.GetFullPath(args[0]) : new[]
{
    Path.Combine(artifacts, "Motion-Lab-04", "ocr"),
    Path.Combine(artifacts, "Window-Lab-03", "ocr"),
    Path.Combine(artifacts, "benchmarks", "bilingual", "ocr")
}.FirstOrDefault(dir => File.Exists(Path.Combine(dir, "tesseract.exe"))) ?? "";
if (Directory.Exists(ocr)) ocr = Path.Combine(ocr, "tesseract.exe");
if (!File.Exists(ocr)) throw new FileNotFoundException(
    "Unpack the local trial or pass the full path to the bundled OCR directory or tesseract.exe.", ocr);
Environment.SetEnvironmentVariable("SCREEN_TRANSLATE_TESSERACT", ocr);
int failures = 0;
int frames = 0;
foreach (var sample in new[] { "probes", "multi" })
{
    string folder = Path.Combine(artifacts, "benchmarks", "bilingual", sample);
    string manifest = Path.Combine(folder, "labels.json");
    if (!File.Exists(manifest)) throw new FileNotFoundException(
        @"Generate synthetic fixtures with tests\New-JapaneseProbes.ps1 and tests\New-MixedFrames.ps1 first.", manifest);
    using var labels = JsonDocument.Parse(File.ReadAllText(manifest));
    foreach (var frame in labels.RootElement.EnumerateArray().GroupBy(x => x.GetProperty("file").GetString()!))
    {
        using var bitmap = new Bitmap(Path.Combine(folder, frame.Key));
        var expected = frame.Where(x => sample == "probes" || x.GetProperty("kind").GetString() == "subtitle")
            .Select(x => x.GetProperty("text").GetString()!).ToArray();
        await Check(frame.Key, bitmap, expected, allowMenu: sample == "multi");
    }
}

using var scene = new Bitmap(1920, 1080, PixelFormat.Format32bppRgb);
using var canvas = Graphics.FromImage(scene);
using var font = new Font("Segoe UI", 36f, GraphicsUnit.Pixel);
using var color = new LinearGradientBrush(new Rectangle(Point.Empty, scene.Size),
    Color.FromArgb(34, 67, 89), Color.FromArgb(182, 168, 149), 45f);
canvas.SmoothingMode = SmoothingMode.AntiAlias;
canvas.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
const string quote = "Wait for me on the bridge.";
foreach (string theme in new[] { "empty", "light", "dark", "outline", "shade" })
{
    canvas.FillRectangle(color, 0, 0, scene.Width, scene.Height);
    for (int x = 0; x < scene.Width; x += 130)
        canvas.FillEllipse(Brushes.PeachPuff, x, 520 + x % 61, 80, 80);
    if (theme == "outline")
    {
        using var path = new GraphicsPath();
        path.AddString(quote, font.FontFamily, (int)font.Style, font.Size, new Point(710, 331), StringFormat.GenericDefault);
        using var black = new Pen(Color.Black, 5) { LineJoin = LineJoin.Round };
        canvas.DrawPath(black, path);
        canvas.FillPath(Brushes.White, path);
    }
    else if (theme != "empty")
    {
        bool dark = theme == "dark";
        using var panel = new SolidBrush(dark ? Color.WhiteSmoke : Color.FromArgb(theme == "shade" ? 130 : 255, 12, 28, 31));
        canvas.FillRectangle(panel, 692, 318, 470, 80);
        canvas.DrawString(quote, font, dark ? Brushes.Black : Brushes.White, 710, 331);
    }
    await Check(theme, scene, theme == "empty" ? [] : [quote]);
}

// Render to an offscreen WPF bitmap, without a desktop capture or a live window.
foreach (double scale in new[] { 1.0, 1.25, 1.5, 2.0 })
{
    var cases = new[]
    {
        ("Meet me at the station.", 480, 454),
        ("もうすぐ電車が来ます。", 480, 86),
        ("The last train", 250, 259),
        ("The last train", 710, 140),
        ("", 480, 270)
    };
    int step = 0;
    foreach (var (text, x, y) in cases)
    {
        using var image = MakeFrame(text, x, y, scale, step++);
        await Check($"WPF {scale:P0} #{step}", image, text == "" ? [] : [text],
            center: new Point((int)(x * scale), (int)(y * scale)));
    }
}

// Repetitive high-frequency textures can look like dozens of full-width rows.
canvas.Clear(Color.Black);
canvas.SmoothingMode = SmoothingMode.None;
for (int y = 0; y < scene.Height; y += 16)
    for (int x = 0; x < scene.Width; x += 14)
    {
        canvas.FillRectangle(Brushes.White, x, y, 5, 5);
        canvas.FillRectangle(Brushes.White, x + 2, y + 5, 5, 5);
    }
await Check("busy texture", scene, []);

try
{
    await MotionOcr.ReadAsync(scene, new Rectangle(Point.Empty, scene.Size), new CancellationToken(true));
    throw new Exception("Cancellation ignored");
}
catch (OperationCanceledException) { Console.WriteLine("PASS pre-cancelled"); }
Console.WriteLine($"Frames passed: {frames - failures}/{frames} (mixed pages score subtitle lines only).");
return failures;

async Task Check(string name, Bitmap bitmap, string[] expected, bool allowMenu = false, Point? center = null)
{
    frames++;
    var area = new Rectangle(new Point(-500, 103), bitmap.Size);
    var timer = Stopwatch.StartNew();
    var lines = await MotionOcr.ReadAsync(bitmap, area, default);
    timer.Stop();
    bool ok = expected.All(t => lines.Any(l => l.Text.Replace('?', '？') == t)) &&
        (allowMenu || lines.Count == expected.Length);
    if (center.HasValue && expected.Length > 0 && lines.Count == 1)
    {
        var b = lines.Single().Bounds;
        ok &= Math.Abs(b.X + b.Width / 2 - area.X - center.Value.X) < b.Height
            && Math.Abs(b.Y + b.Height / 2 - area.Y - center.Value.Y) < b.Height / 2;
    }
    if (!ok) failures++;
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name} {timer.ElapsedMilliseconds} ms " +
        string.Join(" | ", lines.Select(l => l.Text + " @ " + l.Bounds)));
}

static Bitmap MakeFrame(string text, int x, int y, double scale, int step)
{
    var image = new Bitmap((int)(960 * scale), (int)(540 * scale), PixelFormat.Format32bppRgb);
    var thread = new Thread(() =>
    {
        var visual = new Media.DrawingVisual();
        using (var g = visual.RenderOpen())
        {
            g.PushTransform(new Media.ScaleTransform(scale, scale));
            var sky = new Media.LinearGradientBrush(Media.Colors.MidnightBlue, Media.Colors.DarkSlateGray, 30);
            g.DrawRectangle(sky, null, new Wpf.Rect(0, 0, 960, 540));
            for (int i = 0; i < 16; i++)
            {
                int px = (i * 139 + step * 119) % 960;
                int py = (i * 79 + step * 47) % 540;
                g.DrawEllipse(Media.Brushes.PeachPuff, null, new Wpf.Point(px, py), 20 + i, 20 + i);
            }
            // Train windows should not be interpreted as repeated characters.
            for (int n = 0; n < 8; n++)
                g.DrawRectangle(Media.Brushes.LightGoldenrodYellow, null,
                    new Wpf.Rect((step * 63) + n * 24, 325, 19, 14));
            if (text.Length > 0)
            {
                var label = new Media.FormattedText(text, CultureInfo.GetCultureInfo("en-US"),
                    Wpf.FlowDirection.LeftToRight, new Media.Typeface("Segoe UI, Yu Gothic UI"), 28,
                    Media.Brushes.White, scale);
                var start = new Wpf.Point(x - label.Width / 2, y - label.Height / 2);
                var paper = new Media.SolidColorBrush(Media.Color.FromArgb(227, 9, 20, 33));
                g.DrawRoundedRectangle(paper, null, new Wpf.Rect(start.X - 19, start.Y - 7,
                    label.Width + 38, label.Height + 14), 7, 7);
                g.DrawText(label, start);
            }
            g.Pop();
        }
        var pixels = new Imaging.RenderTargetBitmap(image.Width, image.Height, 96, 96, Media.PixelFormats.Pbgra32);
        pixels.Render(visual);
        var data = image.LockBits(new Rectangle(Point.Empty, image.Size), ImageLockMode.WriteOnly, image.PixelFormat);
        try { pixels.CopyPixels(Wpf.Int32Rect.Empty, data.Scan0, data.Stride * data.Height, data.Stride); }
        finally { image.UnlockBits(data); }
    });
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
    return image;
}
