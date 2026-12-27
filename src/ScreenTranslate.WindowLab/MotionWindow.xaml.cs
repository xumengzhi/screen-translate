using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace ScreenTranslate.WindowLab;

// An independent playback fixture. No frame or caption data is shared with the reader.
public partial class MotionWindow : Window
{
    private readonly record struct Cue(int Start, string Text, int X = 480, int Y = 454,
        string Lower = "", string Continuation = "", bool ReserveContinuation = false);

    private static readonly Cue[] Cues =
    [
        new(0,     "Meet me at the station."),
        new(5000,  "もうすぐ電車が来ます。", Y: 86),
        new(8000,  ""),
        new(11000, "The last train", 250, 259),
        new(14000, "The last train", 710, 140)
    ];
    private static readonly Cue[] FastCues =
    [
        new(0, "We need to leave now."),
        new(3000, "もうすぐ船が出るよ。"),
        new(5000, "Meet me at the station."),
        new(7000, "ここで少し休もう。"),
        new(9000, "")
    ];
    private static readonly Cue[] DualCues =
    [
        new(0, "Wait here.", Y: 394, Lower: "もうすぐ電車が来ます。"),
        new(6000, "Wait here.", Y: 394, Lower: "ここで少し休もう。"),
        new(10000, "Wait here.", Y: 394),
        new(13000, ""),
        new(15000, "もうすぐ船が出るよ。", Y: 86),
        new(18000, "")
    ];
    // One caption panel, with the two line centres at 416 and 450.
    private static readonly Cue[] WrapCues =
    [
        new(0, "Meet me at the", Y: 433, Continuation: "station before sunset."),
        new(6000, "Meet me at the", Y: 433, Continuation: "bridge before sunrise."),
        new(11000, ""),
        new(13000, "夜が明けたら、", Y: 433, Continuation: "港で会おう。"),
        new(18000, "")
    ];

    // Reserve the second row from the first letter. The upper row stays put
    // while the lower one grows, just like a game dialogue box.
    private static IEnumerable<Cue> Type(Cue sentence, int start, int step, int pause = 600)
    {
        for (int i = 1; i <= sentence.Text.Length; i++)
            yield return sentence with
            {
                Start = start + (i - 1) * step, Text = sentence.Text[..i], Continuation = "", ReserveContinuation = true
            };
        int resume = start + (sentence.Text.Length - 1) * step + pause;
        for (int i = 1; i <= sentence.Continuation.Length; i++)
            yield return sentence with { Start = resume + (i - 1) * step, Continuation = sentence.Continuation[..i] };
    }

    private static readonly Cue[] TypewriterCues =
    [
        .. Type(WrapCues[0], 0, 100),
        new(8000, ""),
        .. Type(WrapCues[3], 10000, 180),
        new(18000, "")
    ];

    // The pause exceeds both the ordinary line-break wait and the page idle timeout.
    private static readonly Cue[] SlowTypingCues =
    [
        .. Type(WrapCues[0], 0, 200, pause: 1800),
        new(13000, ""),
        .. Type(WrapCues[3], 16000, 300, pause: 1800),
        new(26000, "")
    ];

    // Identical answers, placement and punctuation. Only the question changes.
    private static readonly Cue[] ContextCues =
    [
        new(0, "Where did you leave the boat?"),
        new(4000, "It's by the bank."),
        new(8000, ""),
        new(10000, "Where did you park near the cash machine?"),
        new(14000, "It's by the bank."),
        new(18000, "")
    ];

    private static readonly Cue[] Showcase =
    [
        .. TypewriterCues,
        .. DualCues.Select(c => c with { Start = c.Start + 20000 }),
        .. WrapCues.Select(c => c with { Start = c.Start + 40000 }),
        .. ContextCues.Select(c => c with { Start = c.Start + 60000 })
    ];

    private readonly Cue[] timeline;
    private readonly int period;
    private readonly Stopwatch clock = new();
    private readonly DispatcherTimer animation = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private int currentCue = -1;

    public MotionWindow()
    {
        InitializeComponent();
        var args = Environment.GetCommandLineArgs();
        (timeline, period) = args.Contains("--showcase") ? (Showcase, 80000)
            : args.Contains("--context-cues") ? (ContextCues, 20000)
            : args.Contains("--typewriter-cues") ? (TypewriterCues, 20000)
            : args.Contains("--slow-typing-cues") ? (SlowTypingCues, 29000)
            : args.Contains("--wrap-cues") ? (WrapCues, 20000)
            : args.Contains("--dual-cues") ? (DualCues, 20000)
            : args.Contains("--fast-cues") ? (FastCues, 11000) : (Cues, 17000);
        DrawFrame();
        animation.Tick += (_, _) => DrawFrame();
        ContentRendered += (_, _) =>
        {
            clock.Start();
            animation.Start();
        };
        Closed += (_, _) => animation.Stop();
    }

    private void DrawFrame()
    {
        // Use elapsed time so a slow machine drops frames without stretching the dialogue.
        long elapsed = clock.ElapsedMilliseconds;
        int position = (int)(elapsed % period);
        // The second typed line has a still backdrop, as in a visual novel.
        int sceneTime = position;
        if ((timeline == TypewriterCues || timeline == Showcase) && position is >= 10000 and < 18000)
            sceneTime = 10000;
        // Three quiet seconds before the first Japanese glyph let the reader
        // switch to page mode. Only the letters change until the cycle ends.
        if (timeline == SlowTypingCues && position >= 13000)
            sceneTime = 13000;
        double seconds = (elapsed - position + sceneTime) / 1000.0;
        Train.X = 1090 - (540 + seconds * 84) % 1600;
        Clouds.X = 83 * Math.Sin(seconds * 0.12);
        Waves.X = 39 * Math.Sin(seconds * 0.58);
        Shimmer.X = 13 * Math.Sin(seconds * 1.49);

        int index = 0;
        while (index + 1 < timeline.Length && timeline[index + 1].Start <= position) index++;
        if (currentCue == index) return;
        currentCue = index;
        var cue = timeline[index];
        Subtitle.Text = cue.Text;
        Caption.Visibility = cue.Text.Length == 0 ? Visibility.Hidden : Visibility.Visible;
        CaptionOffset.X = cue.X - 480;
        CaptionOffset.Y = cue.Y - 270;
        Continuation.Text = cue.Continuation;
        Continuation.Visibility = cue.Continuation.Length != 0 || cue.ReserveContinuation
            ? Visibility.Visible : Visibility.Collapsed;
        LowerSubtitle.Text = cue.Lower;
        LowerCaption.Visibility = cue.Lower.Length == 0 ? Visibility.Hidden : Visibility.Visible;
    }
}
