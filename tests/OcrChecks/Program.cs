using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using ScreenTranslate.Prototype;
using Int32Rect = System.Windows.Int32Rect;

var root = Path.GetFullPath("../../../../../artifacts/benchmarks/bilingual", AppContext.BaseDirectory);
const string variable = "SCREEN_TRANSLATE_TESSERACT";
string executable = args.FirstOrDefault(a => a != "--mixed-frames") ?? Environment.GetEnvironmentVariable(variable)
    ?? Path.Combine(root, "ocr", "tesseract.exe");
Environment.SetEnvironmentVariable(variable, Path.GetFullPath(executable));

// Same TSV row, two distant controls. A block change separates even adjacent words.
const string tsv =
    "5\t1\t1\t1\t1\t1\t0\t0\t30\t20\t95\tチケ\n" +
    "5\t1\t1\t1\t1\t2\t31\t0\t30\t20\t95\tット\n" +
    "5\t1\t1\t1\t1\t3\t160\t0\t40\t20\t95\tえらぶ\n" +
    "5\t1\t2\t1\t1\t1\t201\t0\t40\t20\t95\thttps\n" +
    "5\t1\t2\t1\t1\t2\t242\t0\t20\t20\t95\t://\n" +
    "5\t1\t2\t1\t1\t3\t263\t0\t180\t20\t95\texample.net/a?ref=07\n" +
    "5\t1\t2\t1\t2\t1\t0\t30\t120\t20\t95\t12:40 | 75% | 08/16\n";
ScreenText[] expectedLines = [
    new("チケット", new Int32Rect(-10, 5, 61, 20)),
    new("えらぶ", new Int32Rect(150, 5, 40, 20)),
    new("https://example.net/a?ref=07", new Int32Rect(191, 5, 242, 20))
];
var parsed = ScreenOcr.ReadTextLines(tsv, new Rectangle(-10, 5, 500, 60));
int failures = 0;
Check(parsed.SequenceEqual(expectedLines), $"TSV: {string.Join(" | ", parsed)}");

// CJK word bounds can exceed their parent line. Keep separate buttons and
// do not introduce kana into a Han-only label based on weak evidence.
const string controls =
    "4\t1\t1\t1\t1\t0\t10\t12\t242\t20\t-1\t\n" +
    "5\t1\t1\t1\t1\t1\t10\t12\t98\t20\t95\t地図\n" +
    "5\t1\t1\t1\t1\t2\t50\t0\t18\t45\t0\tを\n" +
    "5\t1\t1\t1\t1\t3\t68\t0\t42\t45\t95\t開く\n" +
    "5\t1\t1\t1\t1\t4\t180\t12\t72\t20\t95\t設定\n" +
    "5\t1\t1\t1\t1\t5\t202\t0\t14\t45\t0\tの\n" +
    "5\t1\t1\t1\t1\t6\t216\t0\t42\t45\t95\t保存\n";
var buttons = ScreenOcr.ReadTextLines(controls, new Rectangle(-100, 30, 300, 50));
Check(buttons.SequenceEqual([
        new ScreenText("地図を開く", new Int32Rect(-90, 42, 100, 20)),
        new ScreenText("設定保存", new Int32Rect(80, 42, 72, 20))
    ]), $"TSV controls: {string.Join(" | ", buttons)}");

if (args.Contains("--mixed-frames"))
{
    await MeasureMixedFrames(Path.Combine(root, "multi"));
    return failures == 0 ? 0 : 1;
}

var results = new List<object>();
foreach (var (name, prefix, count) in new[] { ("ja", "JA", 12), ("en", "EN", 12), ("mixed", "MX", 8) })
{
    var path = Path.Combine(root, "samples", name);
    var labels = JsonSerializer.Deserialize<Label[]>(File.ReadAllText(path + ".json"))!;
    if (!labels.Select(r => r.id).SequenceEqual(Enumerable.Range(1, count).Select(i => $"{prefix}{i:D2}")))
        throw new InvalidDataException($"Invalid sample IDs in {path}.json");

    using var png = new MemoryStream(File.ReadAllBytes(path + ".png"));
    using var bitmap = new Bitmap(png);
    var lines = await ScreenOcr.ReadImageAsync(png, new Rectangle(Point.Empty, bitmap.Size),
        CancellationToken.None, japanese: true);

    // Duplicate sentences and missing rows require matching by the labelled vertical center.
    foreach (var line in lines)
        Check(labels.Count(r => Covers(line, r.centerY)) == 1, $"{name}: unmatched bounds {line}");
    foreach (var (id, expected, y) in labels)
    {
        string text = string.Join("\n", lines.Where(l => Covers(l, y)).Select(l => l.Text));
        results.Add(new { id, expected, text });
        if (id == "MX05") continue; // Chinese row retained for downstream language routing.
        string target = id == "MX06" ? "" : expected;
        bool exact = prefix == "EN" || id == "MX01";
        Check(exact ? text == target : Normalize(text) == Normalize(target),
            $"{id}: expected [{target}], got [{text}]");
    }
    Console.WriteLine($"{name}: {lines.Count} OCR lines for {count} labels");
    if (name == "en")
    {
        var previous = await ScreenOcr.ReadImageAsync(png, new Rectangle(Point.Empty, bitmap.Size),
            CancellationToken.None, japanese: false);
        foreach (var label in labels)
            Check(previous.Any(l => Covers(l, label.centerY) && l.Text == label.text),
                $"English-only regression: {label.id}");
    }
}
var probes = Path.Combine(root, "probes");
var frames = JsonSerializer.Deserialize<Probe[]>(File.ReadAllText(Path.Combine(probes, "labels.json")))!;
Check(frames.Length == 6, "Expected six independent frames.");
var frameResults = new List<object>();
foreach (var frame in frames)
{
    using var png = new MemoryStream(File.ReadAllBytes(Path.Combine(probes, frame.file)));
    using var bitmap = new Bitmap(png);
    var offset = new Point(-1280, 30);
    var lines = await ScreenOcr.ReadImageAsync(png, new Rectangle(offset, bitmap.Size), CancellationToken.None);
    var text = string.Join("\n", lines.Select(line => line.Text));
    var located = lines.Count == 1 && Covers(lines[0], frame.centerY + offset.Y)
        && lines[0].Bounds.X >= offset.X && lines[0].Bounds.X + lines[0].Bounds.Width <= offset.X + bitmap.Width;
    Check(located && Normalize(text) == Normalize(frame.text), $"{frame.file}: got [{text}]");
    frameResults.Add(new { frame.file, expected = frame.text, text, located });
}
File.WriteAllText(Path.Combine(root, "frames.json"), JsonSerializer.Serialize(frameResults));
var output = Path.Combine(root, "recognized.json");
File.WriteAllText(output, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"{failures} failure(s). {output}");
return failures == 0 ? 0 : 1;

void Check(bool success, string message)
{
    if (success) return;
    failures++;
    Console.Error.WriteLine(message);
}

async Task MeasureMixedFrames(string folder)
{
    var labels = JsonSerializer.Deserialize<ControlLabel[]>(File.ReadAllText(Path.Combine(folder, "labels.json")))!;
    if (labels.Length != 18 || labels.GroupBy(l => l.file).Count(g => g.Count() == 9) != 2)
        throw new InvalidDataException("Expected two mixed frames of nine controls each.");
    int located = 0, tight = 0, exact = 0, normalized = 0, extra = 0;
    var results = new List<object>();
    foreach (var group in labels.GroupBy(l => l.file))
    {
        using var png = new MemoryStream(File.ReadAllBytes(Path.Combine(folder, group.Key)));
        using var bitmap = new Bitmap(png);
        var offset = new Point(-1280, 30);
        var lines = (await ScreenOcr.ReadImageAsync(png, new Rectangle(offset, bitmap.Size),
            CancellationToken.None, japanese: true)).ToList();
        foreach (var label in group)
        {
            var target = new Rectangle(label.x, label.y, label.width, label.height);
            // Match by geometry alone. Never give one OCR line credit for two buttons.
            var best = lines.Select(l =>
            {
                var b = l.Bounds;
                var box = new Rectangle(b.X - offset.X, b.Y - offset.Y, b.Width, b.Height);
                var overlap = Rectangle.Intersect(target, box);
                double area = overlap.Width * overlap.Height;
                double iou = area / (target.Width * target.Height + box.Width * box.Height - area);
                return (line: l, box, iou);
            }).Where(m => m.box.Contains(target.X + target.Width / 2, target.Y + target.Height / 2))
              .OrderByDescending(m => m.iou).FirstOrDefault();
            if (best.line != null)
            {
                lines.Remove(best.line);
                located++;
            }
            var text = best.line?.Text ?? "";
            if (best.iou >= 0.5) tight++;
            if (text == label.text) exact++;
            if (Normalize(text) == Normalize(label.text)) normalized++;
            Console.WriteLine($"{group.Key} {label.kind} IoU {best.iou:F2} [{label.text}] -> [{text}]");
            results.Add(new { label, text, best.box, best.iou });
        }
        foreach (var line in lines)
        {
            Console.WriteLine($"{group.Key} unmatched: {line}");
            extra++;
        }
    }
    var summary = new { total = labels.Length, located, tight, exact, normalized, extra };
    Console.WriteLine(JsonSerializer.Serialize(summary));
    File.WriteAllText(Path.Combine(folder, "results.json"), JsonSerializer.Serialize(new { summary, results },
        new JsonSerializerOptions { WriteIndented = true }));
    Check(tight == labels.Length && extra == 0, "Mixed-frame localization regressed (center + IoU >= 0.5).");
    Check(exact >= 14 && normalized >= 16, "Mixed-frame transcription regressed.");
}

static bool Covers(ScreenText line, int y) => line.Bounds.Y <= y && y < line.Bounds.Y + line.Bounds.Height;

static string Normalize(string text)
{
    // Preserve Latin spelling, word spacing, URLs, codes and all kana.
    const string cjk = @"[\u3040-\u30ff\u3400-\u9fff]";
    const string wide = "？：（）｡､";
    text = Regex.Replace(text, $@"(?<={cjk})[{wide}]|[{wide}](?={cjk}|。)",
        m => "?:()。、"[wide.IndexOf(m.Value[0])].ToString());
    return Regex.Replace(text, $@"(?<={cjk})[ 　]+(?=[a-zA-Z0-9])|(?<=[a-zA-Z0-9:])[ 　]+(?={cjk})", "");
}

record Label(string id, string text, int centerY);
record Probe(string file, string text, int centerY);
record ControlLabel(string file, string kind, string text, int x, int y, int width, int height);
