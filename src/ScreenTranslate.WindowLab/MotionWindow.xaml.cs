using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace ScreenTranslate.WindowLab;

// An independent playback fixture. No frame or caption data is shared with the reader.
public partial class MotionWindow : Window
{
    private readonly record struct Cue(int Start, string Text, int X = 480, int Y = 454, string Lower = "", string Continuation = "");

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

    private readonly Cue[] timeline;
    private readonly int period;
    private readonly Stopwatch clock = new();
    private readonly DispatcherTimer animation = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private int currentCue = -1;

    public MotionWindow()
    {
        InitializeComponent();
        var args = Environment.GetCommandLineArgs();
        (timeline, period) = args.Contains("--showcase")
            ? (WrapCues.Concat(DualCues.Select(c => c with { Start = c.Start + 20000 })).ToArray(), 40000)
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
        double seconds = elapsed / 1000.0;
        Train.X = 1090 - (540 + seconds * 84) % 1600;
        Clouds.X = 83 * Math.Sin(seconds * 0.12);
        Waves.X = 39 * Math.Sin(seconds * 0.58);
        Shimmer.X = 13 * Math.Sin(seconds * 1.49);

        int position = (int)(elapsed % period);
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
        Continuation.Visibility = cue.Continuation.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        LowerSubtitle.Text = cue.Lower;
        LowerCaption.Visibility = cue.Lower.Length == 0 ? Visibility.Hidden : Visibility.Visible;
    }
}
