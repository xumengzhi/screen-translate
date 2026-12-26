using System.Windows;

namespace ScreenTranslate.Prototype;

// One enabled window. Serialize capture events and completions on the owning dispatcher.
internal sealed class SubtitleSession(nint window)
{
    internal const int HistoryLimit = 128;
    internal const int TextLimit = 4096;

    // Reference identity survives neither a new page visit nor reuse of a window handle.
    // Workers only need the cue as a return address, without retaining any history.
    internal sealed class Visit { }
    internal sealed class Cue(Visit visit)
    {
        internal Visit Visit { get; } = visit;
    }
    internal sealed record Entry(Cue Id, string Source, string? Translation = null, bool Refined = false);

    private readonly List<Entry> history = [];
    private Visit? active;
    private Cue? current;
    private Int32Rect bounds;
    private bool closed;

    internal IReadOnlyList<Entry> History => history.AsReadOnly();
    internal (Int32Rect Bounds, string Text)? Visible =>
        current is not null && history[^1].Translation is string text ? (bounds, text) : null;

    // Call after checking privacy on entry, navigation or resume. Capture this visit before OCR.
    internal Visit? BeginPage(nint foreground)
    {
        Pause();
        if (closed || foreground == 0 || foreground != window) return null;
        return active = new Visit();
    }

    internal Cue? Appear(Visit visit, string source, Int32Rect position)
    {
        if (active is null || visit != active) return null;
        current = null;
        if (!Valid(source)) return null;

        if (history.Count == HistoryLimit) history.RemoveAt(0);
        current = new Cue(visit);
        history.Add(new Entry(current, source));
        bounds = position;
        return current;
    }

    internal void Move(Cue cue, Int32Rect position)
    {
        if (cue == current) bounds = position;
    }

    internal void Disappear(Cue cue)
    {
        if (cue == current) current = null;
    }

    // A longer reading revealed that this was a prefix, not a past line.
    // Its in-flight translation must not update the replacement entry.
    internal void Withdraw(Cue cue)
    {
        if (cue.Visit != active) return;
        Disappear(cue);
        history.RemoveAll(entry => entry.Id == cue);
    }

    internal void Complete(Cue cue, string translation, bool refined = false)
    {
        if (cue.Visit != active || !Valid(translation)) return;
        int index = history.FindIndex(entry => entry.Id == cue);
        if (index < 0) return;
        var entry = history[index];
        if (entry.Refined || (entry.Translation != null && !refined)) return;
        history[index] = entry with { Translation = translation, Refined = refined };
    }

    internal void Pause()
    {
        active = null;
        current = null;
        bounds = default;
    }

    internal void Close()
    {
        Pause();
        closed = true;
        history.Clear();
    }

    private static bool Valid(string text) => text.Length <= TextLimit && !string.IsNullOrWhiteSpace(text);
}
