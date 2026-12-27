using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenTranslate.Prototype;
using ScreenTranslate.WindowLab;

internal static class Program
{
    // Only this test double selects the foreground. The target is a separate process.
    private sealed class Focus : IWindowFocus
    {
        public nint Foreground { get; set; }
        public bool Cover { get; set; }
        public bool Covered(WindowTarget target, System.Drawing.Rectangle area, nint overlay) => Cover;
    }

    [STAThread]
    public static int Main(string[] args)
    {
        App.UseBundledOcr();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var focus = new Focus();
        var control = new ControlWindow(focus)
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -16000, Top = -10000,
            ShowInTaskbar = false, ShowActivated = false
        };
        control.ContentRendered += Once;
        return app.Run(control);

        async void Once(object? sender, EventArgs e)
        {
            control.ContentRendered -= Once;
            int result = 0;
            try
            {
                string? mode = args.SingleOrDefault(a => a is "--fast-cues" or "--dual-cues" or "--wrap-cues"
                    or "--typewriter-cues" or "--slow-typing-cues" or "--context-cues" or "--showcase");
                await Run(control, focus, Path.GetFullPath(args[0]), int.Parse(args[1]), args.Contains("--preview"), mode);
            }
            catch (Exception error) { Console.Error.WriteLine(error); result = 1; }
            finally { control.Close(); app.Shutdown(result); }
        }
    }

    private const string Sunset = "Meet me at the station before sunset.";
    private const string Sunrise = "Meet me at the bridge before sunrise.";
    private const string Harbor = "夜が明けたら、港で会おう。";
    private const string BoatQuestion = "Where did you leave the boat?";
    private const string CashQuestion = "Where did you park near the cash machine?";
    private const string BankAnswer = "It's by the bank.";

    private static bool Shore(string text) => text.Contains('岸') || text.Contains("河边") ||
        text.Contains("河畔") || text.Contains("水边") || text.Contains("江边") || text.Contains("湖边");

    private static bool Matches(string source, string text, string? previous = null) => source switch
    {
        BoatQuestion => text.Contains('船') || text.Contains('艇') || text.Contains('舟'),
        CashQuestion => text.Contains('停') && (text.Contains("取款") || text.Contains("提款") ||
            text.Contains("现金") || text.Contains("ATM", StringComparison.OrdinalIgnoreCase)),
        BankAnswer when previous == BoatQuestion => Shore(text) && !text.Contains("银行"),
        BankAnswer when previous == CashQuestion => text.Contains("银行") && !Shore(text),
        Sunset => text.Contains("站") && (text.Contains("落") || text.Contains("黄昏") || text.Contains("下山") || text.Contains("天黑")),
        Sunrise => text.Contains("桥") && (text.Contains("日出") || text.Contains("升") || text.Contains("天亮") || text.Contains("黎明") || text.Contains("破晓")),
        Harbor => (text.Contains("港") || text.Contains("码头")) && (text.Contains("见") || text.Contains("会") || text.Contains("碰头")),
        "Wait here." => text.Contains("等") || text.Contains("候"),
        "We need to leave now." => text.Contains("离开") || text.Contains("走") || text.Contains("出发"),
        "もうすぐ船が出るよ。" => text.Contains("船"),
        "ここで少し休もう。" => text.Contains("休息") || text.Contains("歇"),
        "Meet me at the station." => text.Contains("站"),
        "もうすぐ電車が来ます。" => text.Contains("车") && (text.Contains("来") || text.Contains("到")),
        "The last train" => text.Contains("车") && (text.Contains("末") || text.Contains("最后")),
        _ => false
    };

    private static bool CoversBothRows(Border label, Point center, Rect upper, Rect lower)
    {
        if (upper.IsEmpty || lower.IsEmpty) return false;
        static Point Middle(Rect box) => new(box.X + box.Width / 2, box.Y + box.Height / 2);
        var bounds = new Rect(label.PointToScreen(new Point()), label.PointToScreen(new Point(label.ActualWidth, label.ActualHeight)));
        var expected = Middle(Rect.Union(upper, lower));
        return bounds.Contains(Middle(upper)) && bounds.Contains(Middle(lower))
            && (center - expected).Length < Math.Min(upper.Height, lower.Height) / 2;
    }

    private static void CheckHistory(string history, string[] expected)
    {
        var entries = history.Split("\n\n");
        if (entries.Length != expected.Length)
            throw new Exception($"Expected one history item per sentence, got {entries.Length} instead of {expected.Length}.");
        for (int i = 0; i < expected.Length; i++)
        {
            var pair = entries[i].Split('\n');
            if (pair.Length != 2 || pair[0] != expected[i] || !Matches(expected[i], pair[1], i > 0 ? expected[i - 1] : null))
                throw new Exception($"Missing, misordered or incorrect history item {i + 1}.");
        }
    }

    private static async Task Run(ControlWindow control, Focus focus, string exe, int seconds, bool preview, string? mode)
    {
        if (!control.TryMotion.IsEnabled) throw new InvalidOperationException(control.Message.Text);
        bool slow = mode == "--slow-typing-cues";
        bool showcase = mode == "--showcase";
        bool context = mode == "--context-cues";
        bool typewriter = slow || mode == "--typewriter-cues";
        bool dual = mode == "--dual-cues", wrap = mode == "--wrap-cues" || typewriter, fast = mode == "--fast-cues";
        using var sample = Process.Start(new ProcessStartInfo(exe, "--motion --motion-check " + mode)
            { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden })!;
        try
        {
            for (int i = 0; i < 100; i++)
            {
                sample.Refresh();
                if (sample.HasExited) throw new Exception($"Sample exited {sample.ExitCode}");
                if (sample.MainWindowHandle != 0) break;
                await Task.Delay(70);
            }
            var handle = sample.MainWindowHandle;
            if (handle == 0 || WindowTarget.Identify(handle).ProcessId != sample.Id)
                throw new InvalidOperationException("Test window unavailable");
            var area = WindowCapture.ClientArea(handle)!.Value;
            var root = AutomationElement.FromHandle(handle);
            AutomationElement Find(string id) => root.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, id))
                ?? throw new Exception($"Cannot inspect {id}. Rebuild the animation with this version of the tests.");
            var fixture = Find("Subtitle");
            var continuation = wrap || showcase ? Find("Continuation") : null;
            var speaker = dual ? Find("LowerSubtitle") : null;
            Console.WriteLine($"Sample {area.Width}x{area.Height}");
            var clock = Stopwatch.StartNew();
            void Log(string message) => Console.WriteLine($"{clock.ElapsedMilliseconds,6} ms {message}");
            focus.Foreground = handle;
            if (!PostMessage(new WindowInteropHelper(control).Handle, NativeMethods.HotkeyMessage, 1, 0))
                throw new InvalidOperationException("Toggle failed");
            var passes = new List<string>();
            var prefixes = new HashSet<string>();
            var pauses = new Dictionary<string, (long Start, long End)>();
            int partialFrames = 0;
            string previous = "", last = "";
            string? question = null;
            long started = 0, staleSince = -1, worst = 0;
            int gaps = 0;
            bool visible = false, held = false;

            while (clock.Elapsed.TotalSeconds < seconds)
            {
                if (!control.StopAll.IsEnabled && clock.ElapsedMilliseconds >= 2000)
                    throw new Exception($"Translation stopped during the fixture. {control.State.Text} {control.Message.Text}");
                if (WindowCapture.ClientArea(handle) != area)
                    throw new Exception("Animation moved, resized or minimized during the test. Retry on an idle desktop.");
                var source = fixture.Current.Name;
                var box = fixture.Current.BoundingRectangle;
                // Hidden WPF panels can be absent from the automation tree
                // until their first appearance in the combined animation.
                if (showcase && source == "Wait here.") speaker ??= Find("LowerSubtitle");
                string nextRow = continuation?.Current.Name ?? "";
                bool joined = wrap || nextRow.Length > 0;
                var second = joined ? continuation : speaker;
                string lower = joined ? nextRow : speaker?.Current.Name ?? "";
                var lowerBox = second?.Current.BoundingRectangle ?? Rect.Empty;
                if (joined)
                {
                    // UI Automation properties are separate reads. Retry a transition
                    // caught between two frames instead of inventing a partial sentence.
                    if (source != fixture.Current.Name || lower != second!.Current.Name) continue;
                    if (lower.Length > 0) source += (source.EndsWith('、') ? "" : " ") + lower;
                }
                // The test oracle reads the visible prompt, never the model's output
                // or replay. A blank must separate the two exchanges.
                if ((context || showcase) && source != BankAnswer)
                    question = source.Length == 0 ? null : source;
                bool writing = typewriter || (showcase && passes.Count < 4);
                string key = source switch
                {
                    BoatQuestion => "boat-question",
                    CashQuestion => "cash-question",
                    BankAnswer when question == BoatQuestion => "river-bank",
                    BankAnswer when question == CashQuestion => "financial-bank",
                    Sunset => writing ? "typewriter-sunset" : "wrap-sunset",
                    Sunrise => "wrap-sunrise",
                    Harbor => writing ? "typewriter-harbor" : "wrap-harbor",
                    "Wait here." when lower == "もうすぐ電車が来ます。" => "dual-train",
                    "Wait here." when lower == "ここで少し休もう。" => "dual-rest",
                    "Wait here." when lower.Length == 0 => "dual-single",
                    "We need to leave now." => "leave",
                    "もうすぐ船が出るよ。" => "boat",
                    "ここで少し休もう。" => "rest",
                    "Meet me at the station." => "station",
                    "もうすぐ電車が来ます。" => "train",
                    "The last train" => box.Left + box.Width / 2 < area.Left + area.Width / 2 ? "left" : "right",
                    "" => "blank",
                    _ when writing && Sunset.StartsWith(source, StringComparison.Ordinal) => "typing-en",
                    _ when writing && Harbor.StartsWith(source, StringComparison.Ordinal) => "typing-ja",
                    _ => throw new Exception($"Unexpected fixture text: {source} / {lower}")
                };
                bool typing = key is "typing-en" or "typing-ja";
                if (typing) prefixes.Add(source);
                long now = clock.ElapsedMilliseconds;
                if (slow && source is "Meet me at the" or "夜が明けたら、")
                {
                    long firstSeen = pauses.TryGetValue(source, out var span) ? span.Start : now;
                    pauses[source] = (firstSeen, now);
                }
                if (previous != key)
                {
                    started = now;
                    previous = key;
                    visible = false;
                    Log($"Source {key} {box}" + (lower.Length > 0 ? $" / {lowerBox}" : ""));
                }
                var surface = Application.Current.Windows.OfType<TranslationOverlay>().FirstOrDefault(o => o.IsVisible);
                string labels = "";
                bool firstFound = false, secondFound = false, stale = false;
                if (surface?.Content is Canvas canvas)
                {
                    foreach (Border label in canvas.Children.OfType<Border>())
                    {
                        string text = ((TextBlock)((Viewbox)label.Child).Child).Text;
                        var point = label.PointToScreen(new Point(label.ActualWidth / 2, label.ActualHeight / 2));
                        labels += $" {text} ({point.X - area.Left:0},{point.Y - area.Top:0})";
                        // Each sentence accepts exactly one translation. A missing result can be
                        // warming up, but an extra or misplaced result is already stale.
                        if (joined)
                        {
                            if (!firstFound && CoversBothRows(label, point, box, lowerBox) && Matches(source, text))
                                firstFound = secondFound = true;
                            else stale = true;
                        }
                        else if (!firstFound && box.Contains(point) && Matches(source, text, question)) firstFound = true;
                        else if (!secondFound && lowerBox.Contains(point) && Matches(lower, text)) secondFound = true;
                        else stale = true;
                    }
                }
                string state = control.State.Text + labels;
                if (state != last) Log(last = state);
                // There is a blank interval before each typewriter sentence.
                // Any label while letters are still appearing is a premature translation.
                if (typing && labels.Length != 0) partialFrames++;
                if (held && source == "Wait here." && !firstFound)
                    throw new Exception("Changing the lower line interrupted the upper one.");
                held = source == "Wait here." && firstFound;
                bool matched = !stale && (source.Length == 0 || firstFound) && (lower.Length == 0 || secondFound);
                if (matched && !visible)
                {
                    visible = true;
                    Log($"PASS {key} in {now - started} ms");
                    if (preview && surface != null && !passes.Contains(key))
                        await SaveSampleAsync(handle, surface, slow ? "slow-" + key : key);
                    passes.Add(key);
                }
                if (visible && !matched) { gaps++; visible = false; }
                if (stale)
                {
                    if (staleSince < 0) staleSince = now;
                    worst = Math.Max(worst, now - staleSince);
                }
                else if (staleSince >= 0)
                {
                    worst = Math.Max(worst, now - staleSince);
                    staleSince = -1;
                }
                await Task.Delay(60);
            }
            control.Replay.IsExpanded = true;
            string history = control.Recent.Text;
            Log("History " + history.Replace("\n", " | "));
            int passed = dual || wrap || context || showcase ? passes.Count : passes.Distinct().Count();
            int expected = showcase ? 21 : typewriter ? 4 : dual || context ? 6 : 5;
            Log($"Matched {passed}/{expected}. Longest stale interval {worst} ms. Gaps {gaps}.");
            if (showcase)
            {
                Log($"Observed {prefixes.Count} distinct prefixes, {partialFrames} premature overlay frames.");
                if (partialFrames != 0 || prefixes.Count == 0 || !passes.SequenceEqual([
                    "typewriter-sunset", "blank", "typewriter-harbor", "blank",
                    "dual-train", "dual-rest", "dual-single", "blank", "boat", "blank",
                    "wrap-sunset", "wrap-sunrise", "blank", "wrap-harbor", "blank",
                    "boat-question", "river-bank", "blank", "cash-question", "financial-bank", "blank"]))
                    throw new Exception("Unexpected sequence in the continuous showcase.");
                CheckHistory(history, [Sunset, Harbor, "Wait here.", "もうすぐ電車が来ます。", "ここで少し休もう。",
                    "もうすぐ船が出るよ。", Sunset, Sunrise, Harbor, BoatQuestion, BankAnswer, CashQuestion, BankAnswer]);
            }
            if (context)
            {
                if (!passes.SequenceEqual(["boat-question", "river-bank", "blank", "cash-question", "financial-bank", "blank"]))
                    throw new Exception("Expected different bank meanings after the boat and cash-machine questions.");
                CheckHistory(history, [BoatQuestion, BankAnswer, CashQuestion, BankAnswer]);
            }
            if (dual)
            {
                if (!passes.SequenceEqual(["dual-train", "dual-rest", "dual-single", "blank", "boat", "blank"]))
                    throw new Exception("Expected two lines, replacement, one line, blank, new line and blank.");
                CheckHistory(history, ["Wait here.", "もうすぐ電車が来ます。", "ここで少し休もう。", "もうすぐ船が出るよ。"]);
            }
            if (typewriter)
            {
                Log($"Observed {prefixes.Count} distinct prefixes, {partialFrames} premature overlay frames.");
                foreach (var first in new[] { "Meet me at the", "夜が明けたら、" })
                {
                    if (!prefixes.Contains(first) ||
                        !prefixes.Any(s => s.Length < first.Length && first.StartsWith(s, StringComparison.Ordinal)) ||
                        !prefixes.Any(s => s.Length > first.Length && s.StartsWith(first, StringComparison.Ordinal)))
                        throw new Exception("Did not observe both rows being typed and the pause between them.");
                    if (slow)
                    {
                        var pause = pauses[first];
                        Log($"Observed first row '{first}' for {pause.End - pause.Start} ms.");
                        if (pause.End - pause.Start < 1500)
                            throw new Exception("The inter-row pause did not exercise the long wait.");
                    }
                }
                if (partialFrames != 0 || !passes.SequenceEqual(["typewriter-sunset", "blank", "typewriter-harbor", "blank"]))
                    throw new Exception("Expected only complete English and Japanese sentences separated by blanks.");
                CheckHistory(history, [Sunset, Harbor]);
            }
            else if (wrap)
            {
                if (!passes.SequenceEqual(["wrap-sunset", "wrap-sunrise", "blank", "wrap-harbor", "blank"]))
                    throw new Exception("Expected two English sentences, blank, one Japanese sentence and blank.");
                CheckHistory(history, [Sunset, Sunrise, Harbor]);
            }
            if (seconds >= (fast ? 11 : 17) && (passed < expected || gaps != 0 || worst > 600))
                throw new Exception("Timeline missed, interrupted or stale.");
            if (mode == null && seconds is >= 17 and <= 20 && history.Split("The last train").Length != 2)
                throw new Exception("Moving a line should keep one history entry.");
            sample.CloseMainWindow();
            await Task.Delay(500);
            if (control.StopAll.IsEnabled || !string.IsNullOrEmpty(control.Recent.Text)) throw new Exception("History survived closing");
            Log("PASS closed, history cleared");
        }
        finally
        {
            if (!sample.HasExited)
            {
                sample.CloseMainWindow();
                if (!sample.WaitForExit(2500)) sample.Kill();
            }
        }
    }

    private static async Task SaveSampleAsync(nint sample, TranslationOverlay surface, string name)
    {
        // A deterministic UI preview, composed entirely from the synthetic test process.
        if (WindowCapture.ClientArea(sample) is not { } rect || surface.Content is not FrameworkElement view) return;
        using var source = await WindowCapture.ReadAsync(sample, rect, default);
        if (source == null || surface.Content != view || !surface.IsVisible) return;
        using var stream = new MemoryStream();
        source.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
        stream.Position = 0;
        var bitmap = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        view.UpdateLayout();
        var size = new Rect(0, 0, rect.Width, rect.Height);
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen())
        {
            dc.DrawImage(bitmap, size);
            dc.DrawRectangle(new VisualBrush(view)
            {
                ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(view.RenderSize),
                Stretch = Stretch.Fill
            }, null, size);
        }
        var preview = new RenderTargetBitmap(rect.Width, rect.Height, 96, 96, PixelFormats.Pbgra32);
        preview.Render(drawing);
        var folder = Path.GetFullPath("../../../../../artifacts/benchmarks/motion08", AppContext.BaseDirectory);
        Directory.CreateDirectory(folder);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(preview));
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        png.Save(file);
    }

    [DllImport("user32.dll")] private static extern bool PostMessage(nint hwnd, int message, nint id, nint data);
}
