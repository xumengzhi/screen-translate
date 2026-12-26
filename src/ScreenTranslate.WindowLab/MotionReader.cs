using System.Drawing;
using System.Windows;
using ScreenTranslate.DialogueLab;
using ScreenTranslate.Prototype;
using MediaColor = System.Windows.Media.Color;

namespace ScreenTranslate.WindowLab;

// The dispatcher owns the timeline. Only Step (with a fresh frame) may request a paint.
internal sealed class MotionReader : IDisposable
{
    private sealed record Scan(bool Sensitive, Detection[] Lines);

    private readonly LocalTranslator model;
    private readonly Rectangle area;
    private readonly CaptionTracker captions;
    private readonly CancellationToken lifetime;
    private readonly CancellationTokenSource scanning;
    private Task<Scan>? scan;
    private Task? translating;
    private long nextScan;
    private bool disposed;
    private bool dirty = true;
    private static readonly LineStyle Subtitle = new(MediaColor.FromRgb(12, 23, 36), MediaColor.FromRgb(255, 252, 240), true);
    private static readonly LineStyle Wrapped = Subtitle with { Wrap = true };

    internal MotionReader(LocalTranslator model, Rectangle area, SubtitleSession history,
        SubtitleSession.Visit visit, CancellationToken lifetime)
    {
        this.model = model;
        this.area = area;
        captions = new CaptionTracker(history, visit);
        this.lifetime = lifetime;
        scanning = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        translating = model.WarmAsync(lifetime);
    }

    internal bool KeepWhenStill(long idleMs) => (idleMs < 3800 && captions.Typing) || captions.KeepWhenStill &&
        (translating is { IsCompleted: false } || captions.Pending != null || captions.Visible.Any(c => c.Output != null));

    internal LiveReader.Update? Step(Bitmap frame, bool still)
    {
        long now = Environment.TickCount64;
        if (translating?.IsCompleted == true) translating.GetAwaiter().GetResult();
        if (captions.RemoveChanged(frame, now))
        {
            dirty = true;
            nextScan = now;
        }

        if (scan is { IsCompleted: true })
        {
            var result = scan.GetAwaiter().GetResult();
            scan = null;
            if (result.Sensitive) return new(LiveReader.Phase.Private);
            dirty |= captions.Acquire(frame, result.Lines, now);
        }

        if (scan == null && now >= nextScan && (!still || captions.Waiting))
        {
            scan = ScanAsync((Bitmap)frame.Clone(), scanning.Token);
            // Keep looking for a second speaker while the first still has a line on screen.
            nextScan = now + (captions.Waiting ? 320 :
                captions.VisibleCount switch { 0 => 320, 1 => 550, _ => 950 });
        }
        // Only still-visible lines are eligible. No queue of expired sentences.
        if (translating == null || translating.IsCompleted)
        {
            var cue = captions.Pending;
            if (cue != null) translating = TranslateAsync(cue);
        }
        if (!dirty) return null;
        dirty = false;
        var visible = captions.Visible;
        if (visible.All(c => c.Output == null)) return new(LiveReader.Phase.Moving);
        // The overlay skips untranslated rows, but still uses them as layout boundaries.
        return new(LiveReader.Phase.Display,
            visible.Select(c => Pad(c.Detection!.Line, area, visible.FirstOrDefault(v => v != c)?.Detection?.Line)).ToArray(),
            visible.Select(c => c.Output ?? c.Text).ToArray(),
            visible.Select(c => (LineStyle?)(c.Detection!.RowCount == 2 ? Wrapped : Subtitle)).ToArray());
    }

    internal static ScreenText Pad(ScreenText line, Rectangle area, ScreenText? adjacent)
    {
        var box = line.Bounds;
        int gap = Math.Clamp(box.Height / 7, 2, 8);
        // Tesseract sometimes omits a trailing Japanese full stop from its box.
        int punctuation = line.Text.Any(c => c is >= 'ぁ' and <= 'ヿ') && !line.Text.EndsWith('。')
            ? box.Height / 2 : 0;
        int left = box.X - gap, right = box.X + box.Width + gap + punctuation;
        int top = box.Y - gap, bottom = box.Y + box.Height + gap;
        // Split the gap on the axis separating the captions. Two speakers may sit side by side.
        if (adjacent?.Bounds is { } other)
        {
            int overlap = Math.Min(box.Y + box.Height, other.Y + other.Height) - Math.Max(box.Y, other.Y);
            if (overlap * 2 >= Math.Min(box.Height, other.Height))
            {
                if (box.X < other.X) right = Math.Min(right, (box.X + box.Width + other.X) / 2);
                else left = Math.Max(left, (other.X + other.Width + box.X) / 2);
            }
            else if (box.Y < other.Y) bottom = Math.Min(bottom, (box.Y + box.Height + other.Y) / 2);
            else top = Math.Max(top, (other.Y + other.Height + box.Y) / 2);
        }
        var rect = Rectangle.Intersect(area, Rectangle.FromLTRB(left, top, right, bottom));
        return line with { Bounds = new Int32Rect(rect.X, rect.Y, rect.Width, rect.Height) };
    }

    private async Task<Scan> ScanAsync(Bitmap image, CancellationToken token)
    {
        using (image)
        {
            var lines = await MotionOcr.ReadAsync(image, area, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (TextPolicy.SensitivePage(lines.Select(l => l.Text))) return new(true, []);
            var candidates = lines.Where(line => line.Text.Length is >= 2 and <= 160
                    && line.Bounds.Height >= 10 && line.Bounds.Width >= line.Bounds.Height
                    && TextPolicy.CanTranslate(line.Text))
                .OrderByDescending(line => line.Bounds.Height * Math.Min(line.Text.Length, 18))
                .Take(6).Select(line => new Detection(line, new GlyphStamp(image, area, line.Bounds)));
            return new(false, candidates.ToArray());
        }
    }

    private async Task TranslateAsync(CaptionTracker.Caption cue)
    {
        cue.Started = true;
        string result = await model.TranslateAsync(cue.Text, cue.Context, lifetime, dialogue: TextPolicy.IsDialogue(cue.Text));
        if (disposed || lifetime.IsCancellationRequested) return;
        var output = TextPolicy.Guard(cue.Text, result);
        if (output == null) return;
        captions.Complete(cue, output);
        dirty = true;
    }

    public void Dispose()
    {
        disposed = true;
        scanning.Cancel();
        scanning.Dispose();
        foreach (var task in new Task?[] { scan, translating })
            if (task != null) _ = task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
    }
}
