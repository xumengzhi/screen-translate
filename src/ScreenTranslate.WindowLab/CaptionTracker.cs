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
    internal sealed class Caption(string text, SubtitleSession.Cue id, string context)
    {
        internal readonly string Text = text;
        internal readonly SubtitleSession.Cue Id = id;
        internal readonly string Context = context;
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
    // This slot belongs to one foreground visit. Never derive context from replay:
    // a late translation can finish after several subsequent utterances.
    private sealed record Exchange(Caption Question, ScreenText? Prefix = null)
    {
        internal bool Fits(ScreenText line, long now) =>
            Question.Detection == null && now - Question.LastSeen <= (Prefix == null ? 1100 : 4000) &&
            SamePlace(Question.LastBounds, line.Bounds) &&
            (Prefix == null ? !Question.Interrupted : line.Text.StartsWith(Prefix.Text, StringComparison.Ordinal));
    }
    private Exchange? exchange;
    private sealed record Draft(Detection Found, long Since, bool LongPause);
    private List<Draft> drafts = [];
    private readonly record struct Reading(ScreenText Line, bool Typed, bool Alone);
    private List<Reading> previous = [];
    private static bool Continues(Reading before, ScreenText after)
    {
        var prior = before.Line;
        if (!SamePlace(prior.Bounds, after.Bounds)) return false;
        if (prior.Text == after.Text) return before.Typed;
        if (after.Text.Length <= prior.Text.Length) return false;
        if (after.Text.StartsWith(prior.Text, StringComparison.Ordinal)) return true;
        // The last partially drawn letter and its adjacent space are often
        // misread. Tolerate that only for a growing line already seen typing.
        return before.Typed && prior.Text.Length >= 4 && after.Bounds.Width > prior.Bounds.Width &&
            after.Text.AsSpan().StartsWith(prior.Text.AsSpan(0, prior.Text.Length - 1), StringComparison.Ordinal);
    }
    internal bool Waiting => drafts.Count > 0;
    internal bool Typing => drafts.Any(d => d.LongPause) || (previous.Any(p => p.Typed) && Waiting);
    internal bool KeepWhenStill => previous is [{ Alone: true } last] &&
        tracks.Any(c => c.Detection != null && (last.Typed || c.Context.Length > 0) &&
            c.Text == last.Line.Text && SamePlace(c.LastBounds, last.Line.Bounds));
    internal int VisibleCount => tracks.Sum(c => c.Detection?.RowCount ?? 0);
    internal Caption? Pending => tracks.Find(c => c.Detection != null && !c.Started);
    internal Caption[] Visible => tracks.Where(c => c.Detection != null)
        .OrderBy(c => c.Detection!.Line.Bounds.Y).ThenBy(c => c.Detection!.Line.Bounds.X).ToArray();

    internal bool RemoveChanged(Bitmap frame, long now)
    {
        // A blank between OCR scans breaks the quiet interval, even for identical text.
        drafts.RemoveAll(d => !d.Found.Matches(frame));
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
            {
                tracks.RemoveAt(i);
            }
        }
        if (exchange is { Question.Detection: null } turn && now - turn.Question.LastSeen > 4000)
            exchange = null;
        return changed;
    }

    internal bool Acquire(Bitmap frame, Detection[] ranked, long now)
    {
        int sourceRows = ranked.Length;
        // Group before checking freshness. An ending that changes during OCR must
        // never leave the first half eligible for translation on its own.
        if (ranked.Length >= 2 && Detection.Join(ranked[0], ranked[1]) is { } sentence)
            ranked = [sentence];
        var next = new List<Draft>();
        var ready = new List<Detection>();
        var readings = new List<Reading>(ranked.Length);
        bool withdrawn = false;
        // OCR may finish after the next character appears. Such a reading is
        // useful evidence of typing but must never be displayed or translated.
        foreach (var found in ranked)
        {
            var line = found.Line;
            bool typed = previous.Any(p => Continues(p, line));
            readings.Add(new(line, typed, sourceRows == found.RowCount));
            // A space can put new letters outside the old stamp. A longer OCR
            // reading in the same place is evidence that typing has resumed.
            var occupied = tracks.Find(c => c.Detection != null && SamePlace(c.LastBounds, line.Bounds));
            if (occupied != null)
            {
                if (line.Text.Length <= occupied.Text.Length ||
                    !line.Text.StartsWith(occupied.Text, StringComparison.Ordinal) ||
                    (line.Bounds.Width <= occupied.LastBounds.Width && line.Bounds.Height <= occupied.LastBounds.Height) ||
                    !found.Matches(frame)) continue;
                tracks.Remove(occupied);
                occupied.Detection = null;
                if (CaptionWrap.SettleMs(occupied.Text) == 0) history.Disappear(occupied.Id);
                else history.Withdraw(occupied.Id);
                withdrawn = true;
            }
            else if (VisibleCount + found.RowCount > MaxVisible || !found.Matches(frame)) continue;
            int wait = CaptionWrap.SettleMs(line.Text, typed);
            // A previously translated line can move before the next scan.
            if (tracks.Any(c => c.Detection == null && c.Text == line.Text &&
                !SamePlace(c.LastBounds, line.Bounds))) wait = 0;
            var prior = drafts.Find(d => d.Found.Line.Text == line.Text &&
                SamePlace(d.Found.Line.Bounds, line.Bounds));
            long since = prior?.Since ?? now;
            if (now - since >= wait)
                ready.Add(found);
            else
                next.Add(new(found, since, wait == CaptionWrap.LongPauseMs));
        }
        previous = readings;
        drafts = next;
        if (sourceRows != 1 || withdrawn) exchange = null;
        else if (exchange is { Question.Detection: null } turn && ready.Count == 0)
        {
            var line = ranked[0].Line;
            // OCR of the question itself can return just after its pixels
            // disappear. That old scan says nothing about the next speaker.
            if (turn.Prefix == null && line.Text == turn.Question.Text && turn.Fits(line, now)) return false;
            // A partial glyph can change during OCR. It may extend a reply
            // prefix, but an unrelated stale reading still breaks continuity.
            exchange = turn.Fits(line, now) && TextPolicy.IsReplyStart(line.Text)
                ? turn with { Prefix = line } : null;
        }
        return Track(ready, now, sourceRows == 1) || withdrawn;
    }

    // Only settled readings get history entries or consume a translation slot.
    internal bool Track(IEnumerable<Detection> ready, long now, bool singleSource = true)
    {
        int available = MaxVisible - VisibleCount;
        if (available == 0) return false;
        var selected = new List<Detection>(available);
        foreach (var found in ready)
        {
            var box = found.Line.Bounds;
            if (tracks.Any(c => c.Detection != null && SamePlace(c.Detection.Line.Bounds, box))
                || selected.Any(d => SamePlace(d.Line.Bounds, box)) || found.RowCount > available) continue;
            selected.Add(found);
            available -= found.RowCount;
            if (available == 0) break;
        }

        bool solo = singleSource && VisibleCount == 0 && selected is [{ RowCount: 1 }];
        foreach (var found in selected.OrderBy(d => d.Line.Bounds.Y).ThenBy(d => d.Line.Bounds.X))
        {
            var line = found.Line;
            var context = solo && exchange is { } turn && turn.Fits(line, now) &&
                TextPolicy.IsContextReply(line.Text) ? turn.Question.Text : "";
            // A direct position jump is still the same answer, with the same
            // meaning. A blank or another speaker ends that continuity.
            if (solo && exchange == null && tracks.FindLast(c => c.Detection == null &&
                !c.Interrupted && c.Text == line.Text && !SamePlace(c.LastBounds, line.Bounds)) is { } moved)
                context = moved.Context;
            exchange = null;
            // A repeat after a blank must not borrow a second speaker's old ID.
            bool repeated = tracks.Any(c => c.Interrupted && c.Text == line.Text &&
                SamePlace(c.LastBounds, line.Bounds));
            var cue = repeated ? null : tracks.FindLast(c => c.Detection == null && c.Text == line.Text &&
                c.Context == context);
            if (cue == null)
            {
                var id = history.Appear(visit, line.Text, line.Bounds);
                if (id == null) continue;
                cue = new Caption(line.Text, id, context);
                // A second copy may have appeared while the first one was still on screen.
                var twin = tracks.Find(c => c.Detection != null && c.Text == line.Text && c.Context == context);
                if (twin?.Output != null) Save(cue, twin.Output);
                tracks.Add(cue);
            }
            else history.Move(cue.Id, line.Bounds);
            cue.Detection = found;
            cue.LastBounds = line.Bounds;
            cue.Interrupted = false;
            cue.LastSeen = now;
            if (solo && TextPolicy.IsContextQuestion(cue.Text)) exchange = new(cue);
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
            if (other.Detection != null && !other.Started && other.Text == cue.Text && other.Context == cue.Context)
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
