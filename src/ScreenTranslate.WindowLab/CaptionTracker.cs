using System.Drawing;
using System.Windows;
using ScreenTranslate.Prototype;

namespace ScreenTranslate.WindowLab;

internal sealed record Detection(ScreenText Line, GlyphStamp Stamp, GlyphStamp? Continuation = null)
{
    internal int RowCount => Continuation == null ? 1 : 2;

    // A small change to either half invalidates the whole sentence. Never include
    // background pixels between the rows in the comparison.
    internal bool Matches(Bitmap frame) => Stamp.Matches(frame) && (Continuation?.Matches(frame) ?? true);

    internal static Detection? Join(Detection first, Detection second)
    {
        var (top, bottom) = first.Line.Bounds.Y < second.Line.Bounds.Y ? (first, second) : (second, first);
        var text = CaptionWrap.Join(top.Line, bottom.Line);
        if (text == null) return null;
        var a = top.Line.Bounds;
        var b = bottom.Line.Bounds;
        int left = Math.Min(a.X, b.X);
        var box = new Int32Rect(left, a.Y, Math.Max(a.X + a.Width, b.X + b.Width) - left, b.Y + b.Height - a.Y);
        return new(new ScreenText(text, box), top.Stamp, bottom.Stamp);
    }
}

// One foreground visit. Each position has its own lifetime, even when two speakers
// say the same words. Only the dispatcher mutates tracks and the replay history.
internal sealed class CaptionTracker(SubtitleSession history, SubtitleSession.Visit visit)
{
    internal sealed class Caption(string text, SubtitleSession.Cue id)
    {
        internal readonly string Text = text;
        internal readonly SubtitleSession.Cue Id = id;
        internal Detection? Detection;
        internal Int32Rect LastBounds;
        internal bool Interrupted;
        internal long LastSeen;
        internal bool Started;
        internal string? Output;
    }

    private const int MaxVisible = 2;
    private const int MoveGraceMs = 1250;
    private readonly List<Caption> tracks = [];
    internal int VisibleCount => tracks.Sum(c => c.Detection?.RowCount ?? 0);
    internal Caption? Pending => tracks.Find(c => c.Detection != null && !c.Started);
    internal Caption[] Visible => tracks.Where(c => c.Detection != null)
        .OrderBy(c => c.Detection!.Line.Bounds.Y).ThenBy(c => c.Detection!.Line.Bounds.X).ToArray();

    internal bool RemoveChanged(Bitmap frame, long now)
    {
        bool changed = false;
        for (int i = tracks.Count - 1; i >= 0; i--)
        {
            var cue = tracks[i];
            if (cue.Detection != null)
            {
                if (cue.Detection.Matches(frame)) cue.LastSeen = now;
                else
                {
                    cue.Detection = null;
                    history.Disappear(cue.Id);
                    changed = true;
                }
            }
            if (cue.Detection == null && now - cue.LastSeen > MoveGraceMs)
                tracks.RemoveAt(i);
        }
        return changed;
    }

    internal bool Acquire(Bitmap frame, Detection[] ranked, long now)
    {
        // Salience decides which rows fit. Reading order decides which one is translated first.
        int available = MaxVisible - VisibleCount;
        if (available == 0) return false;
        // Group only simultaneously detected rows, before checking freshness. If the
        // ending changed during OCR, the old first half must not appear by itself.
        if (available == 2 && ranked.Length >= 2 && Detection.Join(ranked[0], ranked[1]) is { } sentence)
            ranked = [sentence];
        var selected = new List<Detection>(available);
        foreach (var found in ranked)
        {
            var box = found.Line.Bounds;
            if (tracks.Any(c => c.Detection != null && SamePlace(c.Detection.Line.Bounds, box))
                || selected.Any(d => SamePlace(d.Line.Bounds, box)) || !found.Matches(frame)) continue;
            selected.Add(found);
            if (selected.Count == available) break;
        }

        foreach (var found in selected.OrderBy(d => d.Line.Bounds.Y).ThenBy(d => d.Line.Bounds.X))
        {
            var line = found.Line;
            // A repeat after a blank must not borrow a second speaker's old ID.
            bool repeated = tracks.Any(c => c.Interrupted && c.Text == line.Text &&
                SamePlace(c.LastBounds, line.Bounds));
            var cue = repeated ? null : tracks.FindLast(c => c.Detection == null && c.Text == line.Text);
            if (cue == null)
            {
                var id = history.Appear(visit, line.Text, line.Bounds);
                if (id == null) continue;
                cue = new Caption(line.Text, id);
                // A second copy may have appeared while the first one was still on screen.
                var twin = tracks.Find(c => c.Detection != null && c.Text == line.Text);
                if (twin?.Output != null) Save(cue, twin.Output);
                tracks.Add(cue);
            }
            else history.Move(cue.Id, line.Bounds);
            cue.Detection = found;
            cue.LastBounds = line.Bounds;
            cue.Interrupted = false;
            cue.LastSeen = now;
        }
        // A fresh scan saw the position vacant or occupied by another line. A repeat at
        // the same spot is a new occurrence, while a jump elsewhere can still reuse it.
        foreach (var cue in tracks)
            if (cue.Detection == null) cue.Interrupted = true;
        return selected.Count > 0;
    }

    internal void Complete(Caption cue, string output)
    {
        Save(cue, output);
        if (cue.Detection == null) return; // A late answer belongs only to its original cue.
        foreach (var other in tracks)
            if (other.Detection != null && !other.Started && other.Text == cue.Text)
                Save(other, output);
    }

    private void Save(Caption cue, string output)
    {
        cue.Started = true;
        cue.Output = output;
        history.Complete(cue.Id, output);
    }

    private static bool SamePlace(Int32Rect a, Int32Rect b)
    {
        int width = Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X);
        int height = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y);
        return width * 2 >= Math.Min(a.Width, b.Width) && height * 2 >= Math.Min(a.Height, b.Height);
    }
}
