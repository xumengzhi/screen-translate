using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using ScreenTranslate.Prototype;
using ScreenTranslate.WindowLab;
using Int32Rect = System.Windows.Int32Rect;

// A tiny fixed-width game font keeps every comparison independent of system fonts and DPI.
var font = new Dictionary<char, string>
{
    [' '] = "...../...../...../...../...../...../.....",
    ['A'] = ".###./#...#/#...#/#####/#...#/#...#/#...#",
    ['E'] = "#####/#..../#..../####./#..../#..../#####",
    ['F'] = "#####/#..../#..../####./#..../#..../#....",
    ['G'] = ".###./#...#/#..../#.###/#...#/#...#/.###.",
    ['T'] = "#####/..#../..#../..#../..#../..#../..#..",
    ['0'] = ".###./#...#/#..##/#.#.#/##..#/#...#/.###.",
    ['1'] = "..#../.##../..#../..#../..#../..#../.###.",
    ['8'] = ".###./#...#/#...#/.###./#...#/#...#/.###.",
    ['9'] = ".###./#...#/#...#/.####/....#/....#/.###.",
    ['日'] = "#####/#...#/#...#/#####/#...#/#...#/#####",
    ['目'] = "#####/#...#/#####/#...#/#####/#...#/#####"
};
const int scale = 4;
const string gate = "GATE 18";
var area = new Rectangle(-1700, 215, 320, 120);
int total = 0, failures = 0;

Bitmap Frame(string text, int x = 55, int y = 72, bool darkInk = false, bool pan = false)
{
    var frame = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppRgb);
    using var graphics = Graphics.FromImage(frame);
    var from = darkInk ? Color.WhiteSmoke : Color.MidnightBlue;
    var to = darkInk ? Color.LightYellow : Color.DarkSlateGray;
    using var sky = new LinearGradientBrush(new Rectangle(Point.Empty, frame.Size),
        pan ? to : from, pan ? from : to, 30f);
    graphics.FillRectangle(sky, 0, 0, area.Width, area.Height);
    // Bright objects can move outside the subtitle without invalidating it.
    graphics.FillEllipse(Brushes.White, pan ? 160 : 20, 30, 16, 16);
    DrawLine(graphics, text, x, y, darkInk);
    return frame;
}

void DrawLine(Graphics graphics, string text, int x, int y, bool darkInk = false)
{
    foreach (char ch in text)
    {
        var rows = font[ch].Split('/');
        for (int row = 0; row < rows.Length; row++)
            for (int col = 0; col < rows[row].Length; col++)
                if (rows[row][col] == '#')
                    graphics.FillRectangle(darkInk ? Brushes.Black : Brushes.White,
                        x + col * scale, y + row * scale, scale, scale);
        x += 6 * scale;
    }
}

Int32Rect Bounds(string text, int x, int y) =>
    new(area.X + x, area.Y + y, (text.Length * 6 - 1) * scale, 7 * scale);

GlyphStamp Read(string text, int x = 55, int y = 72, bool darkInk = false)
{
    using var image = Frame(text, x, y, darkInk);
    return new GlyphStamp(image, area, Bounds(text, x, y));
}

void Check(string name, GlyphStamp stamp, Bitmap next, bool expected)
{
    total++;
    using (next)
    {
        if (stamp.Matches(next) == expected) return;
        failures++;
        Console.Error.WriteLine($"FAIL {name}: expected match={expected}");
    }
}

var first = Read(gate);
Check("negative monitor origin", first, Frame(gate), true);
Check("moving background", first, Frame(gate, pan: true), true);
var noisy = Frame(gate, pan: true);
noisy.SetPixel(86, 76, Color.White);
noisy.SetPixel(153, 80, Color.White);
Check("isolated bright pixels", first, noisy, true);
Check("changed Latin letter", first, Frame("FATE 18"), false);
Check("changed digit", first, Frame("GATE 10"), false);
Check("similar digit 8 to 9", first, Frame("GATE 19"), false);
Check("similar digit at start", Read("8 GATE 1"), Frame("9 GATE 1"), false);
Check("similar dark digit inside long line", Read("GATE 18 AT 1", 12, 65, true),
    Frame("GATE 19 AT 1", 12, 65, true), false);
Check("one changed CJK glyph", Read("日日"), Frame("日目"), false);
Check("disappeared", first, Frame(""), false);
Check("inverse colours", first, Frame(gate, darkInk: true), false);
Check("dark ink on moving light surface", Read(gate, darkInk: true), Frame(gate, darkInk: true, pan: true), true);
Check("moved off old position", first, Frame(gate, 125, 1), false);
Check("reacquired new position", Read(gate, 125, 1), Frame(gate, 125, 1), true);
foreach (var (x, y) in new[] { (-8, -3), (170, 99) })
{
    var clipped = Read(gate, x, y);
    Check($"clipped at {x},{y}", clipped, Frame(gate, x, y), true);
    Check($"removed at {x},{y}", clipped, Frame(""), false);
}
Check("outside client area", Read(gate, area.Width + 100), Frame(gate), false);
Check("empty rectangle of ink", Read("   "), Frame(""), false);

Console.WriteLine($"{total - failures}/{total} stroke checks passed");

// Supply synthetic OCR results in salience order (longer lower row first).
// Fit both rows inside the existing frame with only three pixels between them.
const int upper = 41, lower = 72;
int checks = 0;
void Require(bool condition, string reason)
{
    if (!condition) throw new InvalidOperationException(reason);
    checks++;
}

void Step(CaptionTracker tracker, long ms, string top, string bottom, bool duplicate = false)
{
    using var image = Frame(bottom, y: lower);
    using (var graphics = Graphics.FromImage(image)) DrawLine(graphics, top, 55, upper);
    Detection Detect(string text, int y, int x = 55)
    {
        var box = Bounds(text, x, y);
        return new(new ScreenText(text, box), new GlyphStamp(image, area, box));
    }
    var ranked = new List<Detection>();
    if (bottom.Length > 0) ranked.Add(Detect(bottom, lower));
    if (duplicate) ranked.Add(Detect(bottom, lower, 56));
    if (top.Length > 0) ranked.Add(Detect(top, upper));
    tracker.RemoveChanged(image, ms);
    tracker.Track(ranked, ms);
}

var session = new SubtitleSession(1);
var captions = new CaptionTracker(session, session.BeginPage(1)!);
Step(captions, 0, "日目", gate, duplicate: true);
Require(session.History.Select(c => c.Source).SequenceEqual(["日目", gate]), "Deduplicate and read top to bottom");
var topCue = captions.Pending!;
Require(topCue.Text == "日目", "Translate the shorter upper row first");
var topLine = topCue.Detection!.Line;
var bottomLine = captions.Visible[1].Detection!.Line;
var a = MotionReader.Pad(topLine, area, bottomLine).Bounds;
var b = MotionReader.Pad(bottomLine, area, topLine).Bounds;
Require(a.Y + a.Height <= b.Y, "Padded rows overlap");
Require(a.Y + a.Height >= topLine.Bounds.Y + topLine.Bounds.Height && b.Y <= bottomLine.Bounds.Y,
    "Splitting the gap clipped a glyph");
var leftLine = new ScreenText("ここ", new(area.Left + 32, area.Top + 12, 60, 24));
var rightLine = new ScreenText("Wait", new(area.Left + 96, area.Top + 12, 70, 24));
var leftBox = MotionReader.Pad(leftLine, area, rightLine).Bounds;
var rightBox = MotionReader.Pad(rightLine, area, leftLine).Bounds;
Require(leftBox.X + leftBox.Width <= rightBox.X && leftBox.Height >= 24 && rightBox.Height >= 24,
    "Extra padding for Japanese punctuation overlapped a neighbouring speaker");

captions.Complete(topCue, "上行");
var late = captions.Pending!;
late.Started = true;
Step(captions, 200, "日目", "GATE 19");
captions.Complete(late, "旧下行");
Require(captions.Visible is [var kept, { Text: "GATE 19", Output: null }] && kept == topCue && kept.Output == "上行",
    "A late result interrupted the unchanged row or overwrote the replacement");
Require(session.History.Count == 3 && session.History[1].Translation == "旧下行", "Late result lost in replay");
captions.Complete(captions.Pending!, "新下行");
Step(captions, 300, "日目", "");
Require(captions.Visible is [var only] && only == topCue, "Removing the lower row interrupted the upper row");
Step(captions, 450, "", "日目");
Require(captions.Visible.Single() == topCue && captions.Pending == null && session.History.Count == 3,
    "Moving a caption restarted translation or appended to replay");
Step(captions, 600, "", "");
Require(captions.VisibleCount == 0, "Blank frame retained a caption");
Step(captions, 800, "", "日目");
Require(captions.Pending?.Text == "日目" && captions.Pending != topCue && session.History.Count == 4,
    "Repeating a line after a confirmed blank reused its previous occurrence");

var twins = new SubtitleSession(2);
var pair = new CaptionTracker(twins, twins.BeginPage(2)!);
Step(pair, 0, gate, gate);
var both = pair.Visible;
Require(both.Length == 2 && both[0].Id != both[1].Id, "Identical text at two positions needs two tracks");
pair.Complete(pair.Pending!, "一起");
Require(pair.Pending == null && both.All(c => c.Output == "一起") &&
    twins.History.Count == 2 && twins.History.All(c => c.Translation == "一起"), "Share one translation across both rows");
Step(pair, 100, "", gate);
Require(pair.Visible.Single() == both[1], "Removing the first twin lost the second");
Step(pair, 200, gate, gate);
Require(pair.Visible is [{ Output: "一起" }, { Output: "一起" }] && pair.Pending == null, "Reuse a visible twin's translation");
Step(pair, 300, gate, "");
Require(pair.Visible is [var survivor] && survivor != both[1] && survivor.Output == "一起", "Removing the second twin lost the first");
var repeats = new SubtitleSession(3);
var repeated = new CaptionTracker(repeats, repeats.BeginPage(3)!);
Step(repeated, 0, gate, gate);
repeated.Complete(repeated.Pending!, "上次");
Step(repeated, 100, "", "");
Step(repeated, 200, gate, gate);
Require(repeats.History.Count == 4 && repeated.Visible.All(c => c.Output == null),
    "Two returning captions swapped old identities across a blank frame");
Step(repeated, 300, "", "");
Step(repeated, 400, "", gate);
Require(repeats.History.Count == 5 && repeated.Pending != null, "One returning caption borrowed an old twin's identity");
Console.WriteLine($"PASS {checks} two-row tracking and layout checks");
WrapChecks.Run();
checks = 0;
Require(TranslationOverlay.BreakAtPause("天亮后，在港口见面吧。") == "天亮后，\n在港口见面吧。", "Break at the Chinese comma");
Require(TranslationOverlay.BreakAtPause("好，我们在车站碰面吧。") == "好，我们在车站碰面吧。", "Avoid an orphan word");
Require(TranslationOverlay.BreakAtPause("日落前在车站见我。") == "日落前在车站见我。", "Preserve unpunctuated text");

// Synthetic pixels only stand for glyph identities. OCR provides the actual words.
var story = new SubtitleSession(4);
var wrapped = new CaptionTracker(story, story.BeginPage(4)!);
using var sunset = Frame(gate, y: lower);
using var sunrise = Frame("GATE 19", y: lower);
foreach (var image in new[] { sunset, sunrise })
{
    using var graphics = Graphics.FromImage(image);
    DrawLine(graphics, "GATE", 55, upper);
}
Detection[] DetectPair(Bitmap image, string ending)
{
    var a = Bounds("GATE", 55, upper);
    var b = Bounds(gate, 55, lower);
    // The longer, lower row ranks first in the OCR output.
    return [new(new ScreenText(ending, b), new GlyphStamp(image, area, b)),
        new(new ScreenText("Meet me at the", a), new GlyphStamp(image, area, a))];
}
var original = DetectPair(sunset, "station before sunset.");
Require(!wrapped.Acquire(sunrise, original, 0) && story.History.Count == 0, "Do not acquire a stale first half");
Require(wrapped.Acquire(sunset, original, 100) && wrapped.VisibleCount == 2 && wrapped.Visible.Length == 1,
    "One sentence owns both source rows");
var before = wrapped.Pending!;
Require(before.Text == "Meet me at the station before sunset." &&
    before.LastBounds.Height == lower - upper + scale * 7, "Unite the rows in reading order");
Require(wrapped.RemoveChanged(sunrise, 200) && wrapped.VisibleCount == 0, "Changed ending invalidates the whole sentence");
wrapped.Acquire(sunrise, DetectPair(sunrise, "bridge before sunrise."), 220);
wrapped.Complete(before, "日落前在车站见我。");
Require(wrapped.Pending?.Text == "Meet me at the bridge before sunrise." && story.History.Count == 2 &&
    story.History[0].Translation == "日落前在车站见我。" && story.History[1].Translation == null,
    "Late result belongs only to the previous sentence");
using var gone = Frame("GATE 19", y: lower);
Require(wrapped.RemoveChanged(gone, 300) && wrapped.VisibleCount == 0, "Removing the upper row also invalidates the sentence");
Console.WriteLine($"PASS {checks} wrapped-caption lifecycle and display checks");

// Exercise the same acquisition path as the live reader. The timestamps are
// simulated; an elapsed timeout alone can never commit an unconfirmed draft.
checks = 0;
var typedHistory = new SubtitleSession(5);
var typing = new CaptionTracker(typedHistory, typedHistory.BeginPage(5)!);
using var firstRow = Frame("GATE", y: upper);
using var blank = Frame("");
Detection FirstRow(string source) =>
    new(new ScreenText(source, Bounds("GATE", 55, upper)), new GlyphStamp(firstRow, area, Bounds("GATE", 55, upper)));
bool Scan(long ms, Bitmap image, params Detection[] rows)
{
    typing.RemoveChanged(image, ms);
    return typing.Acquire(image, rows, ms);
}

Require(!Scan(0, firstRow, FirstRow("Meet")) && typing.Waiting, "Do not translate the first word");
Require(!Scan(390, firstRow, FirstRow("Meet me at the")), "Changing a prefix must restart its timer");
Require(!Scan(1140, firstRow, FirstRow("Meet me at the")) &&
    typing.Pending == null && typedHistory.History.Count == 0, "A pause before the next row leaked a prefix");
Require(!Scan(1300, sunrise, DetectPair(sunset, "station before sunset.")), "Ignore a stale ending");
Require(Scan(1440, sunset, DetectPair(sunset, "station before sunset.")) &&
    typing.Pending?.Text == "Meet me at the station before sunset." &&
    typing.KeepWhenStill && typedHistory.History.Count == 1, "Commit only a complete wrapped sentence");
Scan(1600, blank);
Require(!typing.Waiting && !typing.KeepWhenStill, "A blank must release the still scene");
Require(!Scan(1700, firstRow, FirstRow("夜が明けたら、")) &&
    !Scan(2640, firstRow, FirstRow("夜が明けたら、")), "A Japanese comma needs a longer pause");
var harbor = DetectPair(sunset, "港で会おう。");
harbor[1] = FirstRow("夜が明けたら、");
Require(Scan(2800, sunset, harbor) && typing.Pending?.Text == "夜が明けたら、港で会おう。" &&
    typedHistory.History.Count == 2, "Commit Japanese without an inserted space");
Scan(3000, blank);
Require(!Scan(3300, firstRow, FirstRow("The last train")), "Wait for unpunctuated text to settle");
typing.RemoveChanged(blank, 3550);
Require(!Scan(3950, firstRow, FirstRow("The last train")), "A brief blank must reset the timer");
Require(Scan(4550, firstRow, FirstRow("The last train")) && !typing.Waiting,
    "Unpunctuated dialogue must eventually get a translation");
Scan(4700, blank);
Require(!Scan(5000, firstRow, FirstRow("Meet me at the")) &&
    !Scan(6800, firstRow, FirstRow("Meet me at the")) && typing.Typing,
    "A dangling article should survive a long pause even without earlier typing samples");
Require(Scan(7900, firstRow, FirstRow("Meet me at the")), "Even an open phrase needs a bounded wait");
var unfinished = typing.Pending!;
unfinished.Started = true;
Require(Scan(8700, sunset, DetectPair(sunset, "station before sunset.")) &&
    typing.Pending?.Detection?.RowCount == 2, "A late second line must replace the first row");
typing.Complete(unfinished, "半句");
Require(typedHistory.History.Count == 4 && typedHistory.History.All(c => c.Translation != "半句") &&
    typing.Visible.Single().Output == null, "A superseded prefix leaked into replay or overlay");
Scan(9000, blank);
Scan(9200, firstRow, FirstRow("Take"));
Scan(9800, firstRow, FirstRow("Take"));
using var longer = Frame(gate, y: upper);
var whole = Bounds(gate, 55, upper);
Require(typing.Pending!.Detection!.Matches(longer), "Fixture must grow beyond the old stamp");
Require(Scan(10050, longer, new Detection(new ScreenText("Take care.", whole), new GlyphStamp(longer, area, whole))) &&
    typing.Visible is [{ Text: "Take care." }] && typing.KeepWhenStill &&
    typedHistory.History.All(c => c.Source != "Take"), "A space outside the stamp hid a single-row extension");
Scan(10300, blank);
var speaker = DetectPair(sunset, "Wait here.");
Require(Scan(10500, sunset, speaker) && typing.Waiting && typing.Pending?.Text == "Wait here." &&
    typing.VisibleCount == 1, "An unfinished line must not block an independent speaker");
Require(!Scan(12300, sunset, speaker) && typing.Visible is [{ Text: "Wait here." }],
    "The second speaker must not shorten a long pause");
Require(Scan(13500, sunset, speaker) && typing.VisibleCount == 2, "The other speaker should still settle");
Require(!typing.KeepWhenStill, "Several unrelated rows must allow the static reader to resume");
Scan(14000, blank);
Scan(14100, firstRow, FirstRow("Wait"));
Scan(14600, firstRow, FirstRow("Wait"));
var oldWait = typing.Pending!;
typing.RemoveChanged(blank, 14700);
Scan(14900, longer, new Detection(new ScreenText("Wait for me.", whole), new GlyphStamp(longer, area, whole)));
typing.Complete(oldWait, "等一下");
Require(typedHistory.History.Any(e => e.Id == oldWait.Id && e.Translation == "等一下"),
    "A later sentence following a blank must not erase an earlier cue with the same beginning");
Scan(15000, blank);
Scan(15100, firstRow, FirstRow("Wait."));
var firstSentence = typing.Pending!;
Require(Scan(15500, longer, new Detection(new ScreenText("Wait. Stay here.", whole),
    new GlyphStamp(longer, area, whole))) && typing.Pending?.Text == "Wait. Stay here.",
    "Text following a full stop and space must still refresh the overlay");
typing.Complete(firstSentence, "等等。");
Require(typedHistory.History.Any(e => e.Id == firstSentence.Id && e.Translation == "等等。") &&
    typing.Visible.Single().Output == null, "Keep a previously completed sentence in replay only");
Scan(15600, blank);
Scan(16100, sunset, original);
Require(!typing.KeepWhenStill, "A wrapped page with no observed typing must return to page recognition");
typedHistory.Close();
Require(typedHistory.History.Count == 0 && !Scan(16500, blank), "Closing the session must clear replay");
Console.WriteLine($"PASS {checks} typewriter checks");
DialogueContextChecks.Run();
return failures == 0 ? 0 : 1;
