using System.Drawing;
using System.Windows;
using ScreenTranslate.DialogueLab;
using ScreenTranslate.Prototype;
using MediaColor = System.Windows.Media.Color;

namespace ScreenTranslate.WindowLab;

// The dispatcher owns the timeline. Only Step (with a fresh frame) may request a paint.
internal sealed class MotionReader : IDisposable
{
    private sealed record Detection(ScreenText Line, GlyphStamp Stamp);
    private sealed record Scan(bool Sensitive, Detection[] Lines);
    private sealed class Caption(string text, SubtitleSession.Cue id)
    {
        internal readonly string Text = text;
        internal readonly SubtitleSession.Cue Id = id;
        internal Detection? Detection;
        internal long LastSeen;
        internal bool Started;
        internal string? Output;
    }

    private readonly LocalTranslator model;
    private readonly Rectangle area;
    private readonly SubtitleSession history;
    private readonly SubtitleSession.Visit visit;
    private readonly CancellationToken lifetime;
    private readonly CancellationTokenSource scanning;
    private readonly List<Caption> captions = [];
    private Task<Scan>? scan;
    private Task? translating;
    private long nextScan;
    private bool disposed;
    private bool dirty = true;
    private static readonly LineStyle Subtitle = new(MediaColor.FromRgb(12, 23, 36), MediaColor.FromRgb(255, 252, 240), true);

    internal MotionReader(LocalTranslator model, Rectangle area, SubtitleSession history,
        SubtitleSession.Visit visit, CancellationToken lifetime)
    {
        this.model = model;
        this.area = area;
        this.history = history;
        this.visit = visit;
        this.lifetime = lifetime;
        scanning = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        translating = model.WarmAsync(lifetime);
    }

    internal LiveReader.Update? Step(Bitmap frame)
    {
        long now = Environment.TickCount64;
        if (translating?.IsCompleted == true) translating.GetAwaiter().GetResult();
        foreach (var cue in captions)
        {
            if (cue.Detection == null) continue;
            if (cue.Detection.Stamp.Matches(frame)) cue.LastSeen = now;
            else
            {
                cue.Detection = null;
                dirty = true;
                nextScan = now;
            }
        }
        // A jump to a new position should not duplicate the entry or start another inference.
        foreach (var old in captions.Where(c => c.Detection == null && now - c.LastSeen > 1250).ToArray())
        {
            history.Disappear(old.Id);
            captions.Remove(old);
        }

        if (scan is { IsCompleted: true })
        {
            var result = scan.GetAwaiter().GetResult();
            scan = null;
            if (result.Sensitive) return new(LiveReader.Phase.Private);
            foreach (var found in result.Lines)
            {
                if (!found.Stamp.Matches(frame)) continue;
                var cue = captions.Find(c => c.Text == found.Line.Text);
                if (cue?.Detection != null || captions.Count(c => c.Detection != null) >= 2) continue;
                if (cue == null)
                {
                    var id = history.Appear(visit, found.Line.Text, found.Line.Bounds);
                    if (id == null) continue;
                    captions.Add(cue = new Caption(found.Line.Text, id));
                }
                else history.Move(cue.Id, found.Line.Bounds);
                cue.Detection = found;
                cue.LastSeen = now;
                dirty = true;
            }
        }

        if (scan == null && now >= nextScan)
        {
            scan = ScanAsync((Bitmap)frame.Clone(), scanning.Token);
            nextScan = now + (captions.Any(c => c.Detection != null) ? 950 : 320);
        }
        // Only still-visible lines are eligible. No queue of expired sentences.
        if (translating == null || translating.IsCompleted)
        {
            var cue = captions.FirstOrDefault(c => c.Detection != null && !c.Started);
            if (cue != null) translating = TranslateAsync(cue);
        }
        if (!dirty) return null;
        dirty = false;
        var ready = captions.Where(c => c.Detection != null && c.Output != null).ToArray();
        if (ready.Length == 0) return new(LiveReader.Phase.Moving);
        return new(LiveReader.Phase.Display,
            ready.Select(c => Pad(c.Detection!.Line)).ToArray(),
            ready.Select(c => c.Output!).ToArray(),
            ready.Select(_ => (LineStyle?)Subtitle).ToArray());
    }

    private ScreenText Pad(ScreenText line)
    {
        var box = line.Bounds;
        int gap = Math.Clamp(box.Height / 7, 2, 8);
        // Tesseract sometimes omits a trailing Japanese full stop from its box.
        int right = line.Text.Any(c => c is >= 'ぁ' and <= 'ヿ') && !line.Text.EndsWith('。')
            ? box.Height / 2 : 0;
        var rect = Rectangle.Intersect(area, new Rectangle(box.X - gap, box.Y - gap,
            box.Width + 2 * gap + right, box.Height + 2 * gap));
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

    private async Task TranslateAsync(Caption cue)
    {
        cue.Started = true;
        string result = await model.TranslateAsync(cue.Text, "", lifetime);
        if (disposed || lifetime.IsCancellationRequested) return;
        cue.Output = TextPolicy.Guard(cue.Text, result);
        if (cue.Output == null) return;
        history.Complete(cue.Id, cue.Output);
        dirty = true;
    }

    public void Dispose()
    {
        disposed = true;
        scanning.Cancel();
        scanning.Dispose();
        foreach (var task in new Task?[] { scan, translating })
            if (task != null) _ = task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        captions.Clear();
    }
}
