using System.Windows;
using ScreenTranslate.Prototype;

var bottom = new Int32Rect(150, 700, 220, 40);
var above = new Int32Rect(450, 160, 220, 40);
var session = new SubtitleSession(1);
var page = session.BeginPage(1)!;
int checks = 0;

void Check(bool passed, string step)
{
    if (!passed) throw new InvalidOperationException(step);
    checks++;
}

// Synthetic times from docs/testing/ACCEPTANCE.md. No wall-clock delays or model calls.
void At(int ms, (Int32Rect, string)? visible, params string?[] history)
{
    Check(session.Visible == visible, $"T08 display at {ms} ms");
    Check(session.History.Select(x => x.Translation).SequenceEqual(history), $"T08 history at {ms} ms");
}

var a = session.Appear(page, "A", bottom)!;
At(0, null, [null]);
session.Complete(a, "A1");
At(300, (bottom, "A1"), "A1");
session.Move(a, above);
At(700, (above, "A1"), "A1");
session.Complete(a, "A2", refined: true);
At(1100, (above, "A2"), "A2");
session.Complete(a, "A3", refined: true);
At(1250, (above, "A2"), "A2");
session.Disappear(a);
At(2000, null, "A2");
var b = session.Appear(page, "B", bottom)!;
session.Complete(b, "B1");
At(2400, (bottom, "B1"), "A2", "B1");
var c = session.Appear(page, "C", above)!;
At(3500, null, "A2", "B1", null);
session.Complete(c, "C2", refined: true);
At(3700, (above, "C2"), "A2", "B1", "C2");
session.Complete(c, "C1");
At(3800, (above, "C2"), "A2", "B1", "C2");
session.Complete(b, "B2", refined: true);
At(4100, (above, "C2"), "A2", "B2", "C2");
var again = session.Appear(page, "A", bottom)!;
At(5000, null, "A2", "B2", "C2", null);
Check(a != again && session.History.Select(x => x.Source).SequenceEqual(["A", "B", "C", "A"]), "Occurrence order");
session.Complete(again, "A4");
At(5200, (bottom, "A4"), "A2", "B2", "C2", "A4");
var previousHistory = session.History;
session.Close();
At(5500, null);
session.Complete(again, "A5", refined: true);
At(5800, null);
Check(previousHistory.Count == 0 && session.BeginPage(1) == null
    && session.Appear(page, "A", bottom) == null, "Closed session");

// Reuse the same HWND and source. Old results must not attach to the new session.
var reopened = new SubtitleSession(1);
Check(reopened.History.Count == 0 && reopened.BeginPage(2) == null, "Window scope");
var fresh = reopened.BeginPage(1)!;
var first = reopened.Appear(fresh, "A", bottom)!;
reopened.Complete(again, "stale", refined: true);
Check(reopened.Appear(page, "A", bottom) == null && reopened.History.Single().Translation == null, "Reused HWND");
var other = new SubtitleSession(2);
var otherPage = other.BeginPage(2)!;
var foreign = other.Appear(otherPage, "A", bottom)!;
reopened.Complete(foreign, "foreign");
Check(reopened.Appear(otherPage, "B", above) == null && reopened.History.Single().Translation == null, "Foreign task");
reopened.Disappear(first);
reopened.Complete(first, "late");
Check(reopened.Visible == null && reopened.History.Single().Translation == "late", "Late after disappearance");
var second = reopened.Appear(fresh, "A", bottom)!;
reopened.Move(second, above);
reopened.Complete(second, "current");
reopened.Complete(second, "duplicate");
reopened.Complete(first, "old", refined: true);
reopened.Move(first, bottom);
reopened.Disappear(first);
Check(reopened.Visible == (above, "current") && reopened.History[0].Translation == "old", "Repeated dialogue");

reopened.Pause();
reopened.Complete(second, "private", refined: true);
Check(reopened.Visible == null && reopened.Appear(fresh, "B", bottom) == null, "Privacy pause");
var resumed = reopened.BeginPage(1)!;
reopened.Complete(second, "stale", refined: true);
Check(reopened.History.Count == 2 && reopened.History[1].Translation == "current", "Resume preserves accepted history");
var pending = reopened.Appear(resumed, "B", bottom)!;
var next = reopened.BeginPage(1)!;
reopened.Complete(pending, "stale");
Check(reopened.Appear(resumed, "B", above) == null && reopened.History[^1].Translation == null, "Page change");

var tooLong = new string('X', SubtitleSession.TextLimit + 1);
Check(reopened.Appear(next, tooLong, above) == null, "Bounded source");
for (int i = 0; i < SubtitleSession.HistoryLimit; i++)
    reopened.Appear(next, i.ToString(), bottom);
var evicted = reopened.History[0].Id;
var last = reopened.Appear(next, "last", bottom)!;
reopened.Complete(evicted, "late");
Check(reopened.History.Count == SubtitleSession.HistoryLimit && reopened.History[0].Source == "1"
    && reopened.History.All(x => x.Translation == null), "Eviction");
reopened.Complete(last, tooLong);
reopened.Complete(last, " ");
reopened.Complete(last, "ok");
Check(reopened.Visible == (bottom, "ok"), "Reject invalid completions");
reopened.Close();
other.Complete(foreign, "independent");
Check(other.Visible == (bottom, "independent") && other.History.Count == 1, "Closing one window preserves another");
Console.WriteLine($"PASS {checks} checks (T08 synthetic timeline, isolation, pause, lifecycle, limits)");
