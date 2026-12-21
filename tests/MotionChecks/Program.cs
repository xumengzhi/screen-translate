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
            try { await Run(control, focus, Path.GetFullPath(args[0]), int.Parse(args[1]), args.Contains("--preview"), args.Contains("--fast-cues")); }
            catch (Exception error) { Console.Error.WriteLine(error); result = 1; }
            finally { control.Close(); app.Shutdown(result); }
        }
    }

    private static async Task Run(ControlWindow control, Focus focus, string exe, int seconds, bool preview, bool fast)
    {
        if (!control.TryMotion.IsEnabled) throw new InvalidOperationException(control.Message.Text);
        using var sample = Process.Start(new ProcessStartInfo(exe, "--motion --motion-check" + (fast ? " --fast-cues" : ""))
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
            var fixture = root.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, "Subtitle"))
                ?? throw new Exception("Cannot inspect the sample timeline");
            Console.WriteLine($"Sample {area.Width}x{area.Height}");
            var clock = Stopwatch.StartNew();
            void Log(string message) => Console.WriteLine($"{clock.ElapsedMilliseconds,6} ms {message}");
            focus.Foreground = handle;
            if (!PostMessage(new WindowInteropHelper(control).Handle, NativeMethods.HotkeyMessage, 1, 0))
                throw new InvalidOperationException("Toggle failed");
            var passes = new HashSet<string>();
            string previous = "", last = "";
            long started = 0, staleSince = -1, worst = 0;
            int gaps = 0;
            bool visible = false;

            while (clock.Elapsed.TotalSeconds < seconds)
            {
                var source = fixture.Current.Name;
                var box = fixture.Current.BoundingRectangle;
                string key = source switch
                {
                    "We need to leave now." => "leave",
                    "もうすぐ船が出るよ。" => "boat",
                    "ここで少し休もう。" => "rest",
                    "Meet me at the station." => "station",
                    "もうすぐ電車が来ます。" => "train",
                    "The last train" => box.Left + box.Width / 2 < area.Left + area.Width / 2 ? "left" : "right",
                    _ => "blank"
                };
                long now = clock.ElapsedMilliseconds;
                if (previous != key)
                {
                    started = now;
                    previous = key;
                    visible = false;
                    Log($"Source {key} {box}");
                }
                var surface = Application.Current.Windows.OfType<TranslationOverlay>().FirstOrDefault(o => o.IsVisible);
                string labels = "";
                bool matched = false;
                if (surface?.Content is Canvas canvas)
                {
                    foreach (Border label in canvas.Children.OfType<Border>())
                    {
                        string text = ((TextBlock)((Viewbox)label.Child).Child).Text;
                        var point = label.PointToScreen(new Point(label.ActualWidth / 2, label.ActualHeight / 2));
                        labels += $" {text} ({point.X - area.Left:0},{point.Y - area.Top:0})";
                        bool correct = key switch
                        {
                            "leave" => text.Contains("离开") || text.Contains("走") || text.Contains("出发"),
                            "boat" => text.Contains("船"),
                            "rest" => text.Contains("休息") || text.Contains("歇"),
                            "station" => text.Contains("站"),
                            "train" => text.Contains("车") && (text.Contains("来") || text.Contains("到")),
                            "left" or "right" => text.Contains("车") && (text.Contains("末") || text.Contains("最后")),
                            _ => false
                        };
                        matched |= correct && !box.IsEmpty && box.Contains(point);
                    }
                }
                string state = control.State.Text + labels;
                if (state != last) Log(last = state);
                if (key == "blank") matched = labels.Length == 0;
                if (matched && !visible)
                {
                    visible = true;
                    Log($"PASS {key} in {now - started} ms");
                    if (passes.Add(key) && preview && surface != null) await SaveSampleAsync(handle, surface, key);
                }
                if (visible && !matched) { gaps++; visible = false; }
                if (!matched && labels.Length > 0)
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
            Log($"Matched {passes.Count}/5. Longest stale interval {worst} ms. Gaps {gaps}.");
            if (seconds >= (fast ? 11 : 17) && (passes.Count < 5 || gaps != 0 || worst > 600))
                throw new Exception("Timeline missed, interrupted or stale.");
            if (!fast && seconds is >= 17 and <= 20 && history.Split("The last train").Length != 2)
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
        var rect = WindowCapture.ClientArea(sample)!.Value;
        using var source = await WindowCapture.ReadAsync(sample, rect, default);
        if (source == null) return;
        using var stream = new MemoryStream();
        source.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
        stream.Position = 0;
        var bitmap = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var view = (FrameworkElement)surface.Content;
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
        var folder = Path.GetFullPath("../../../../../artifacts/benchmarks/motion04", AppContext.BaseDirectory);
        Directory.CreateDirectory(folder);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(preview));
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        png.Save(file);
    }

    [DllImport("user32.dll")] private static extern bool PostMessage(nint hwnd, int message, nint id, nint data);
}
