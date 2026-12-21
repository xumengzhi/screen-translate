using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace ScreenTranslate.WindowLab;

// An independent playback fixture. No frame or caption data is shared with the reader.
public partial class MotionWindow : Window
{
    private static readonly (int Start, string Text, int X, int Y)[] Cues =
    [
        (0,     "Meet me at the station.", 480, 454),
        (5000,  "もうすぐ電車が来ます。",   480,  86),
        (8000,  "",                      480, 270),
        (11000, "The last train",        250, 259),
        (14000, "The last train",        710, 140)
    ];
    private static readonly (int Start, string Text, int X, int Y)[] FastCues =
    [
        (0, "We need to leave now.", 480, 454),
        (3000, "もうすぐ船が出るよ。", 480, 454),
        (5000, "Meet me at the station.", 480, 454),
        (7000, "ここで少し休もう。", 480, 454),
        (9000, "", 480, 454)
    ];
    private readonly bool fast = Environment.GetCommandLineArgs().Contains("--fast-cues");
    private readonly Stopwatch clock = new();
    private readonly DispatcherTimer animation = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private int currentCue = -1;

    public MotionWindow()
    {
        InitializeComponent();
        if (Environment.GetCommandLineArgs().Contains("--motion-check"))
        {
            ShowActivated = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -12000;
            Top = -9000;
        }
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

        var timeline = fast ? FastCues : Cues;
        int position = (int)(elapsed % (fast ? 11000 : 17000));
        int index = 0;
        while (index + 1 < timeline.Length && timeline[index + 1].Start <= position) index++;
        if (currentCue == index) return;
        currentCue = index;
        var cue = timeline[index];
        Subtitle.Text = cue.Text;
        Caption.Visibility = cue.Text.Length == 0 ? Visibility.Hidden : Visibility.Visible;
        CaptionOffset.X = cue.X - 480;
        CaptionOffset.Y = cue.Y - 270;
    }
}
