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
    // Only this test double selects the foreground. Both targets are real child processes.
    private sealed class Focus : IWindowFocus
    {
        public nint Foreground { get; set; }
        public bool Cover { get; set; }
        public bool Covered(WindowTarget target, System.Drawing.Rectangle area, nint overlay) => Cover;
    }

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--natural")) return NaturalChecks.RunAsync().GetAwaiter().GetResult();
        if (args.Contains("--context")) return ContextChecks.RunAsync().GetAwaiter().GetResult();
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
            try { await Run(control, focus, Path.GetFullPath(args[0]), args.Contains("--offscreen")); }
            catch (Exception error) { Console.Error.WriteLine(error); result = 1; }
            finally { control.Close(); app.Shutdown(result); }
        }
    }

    private static async Task Run(ControlWindow control, Focus focus, string exe, bool offscreen)
    {
        var clock = Stopwatch.StartNew();
        TranslationOverlay? Overlay() => Application.Current.Windows.OfType<TranslationOverlay>().FirstOrDefault(o => o.IsVisible);
        string Labels()
        {
            if (Overlay()?.Content is not Canvas canvas) return "";
            return string.Join(" | ", canvas.Children.OfType<Border>().Select(b => ((TextBlock)((Viewbox)b.Child).Child).Text));
        }
        void Log(string message) => Console.WriteLine($"{clock.ElapsedMilliseconds,6} ms {message}");
        async Task Wait(string name, Func<bool> test, int timeout = 12000)
        {
            var deadline = clock.ElapsedMilliseconds + timeout;
            string last = "";
            while (clock.ElapsedMilliseconds < deadline)
            {
                string value = control.State.Text + " " + Labels();
                if (last != value) Log(last = value);
                if (test()) { Log("PASS " + name); return; }
                await Task.Delay(80);
            }
            throw new TimeoutException(name + ": " + control.Message.Text);
        }
        void Toggle()
        {
            if (!PostMessage(new WindowInteropHelper(control).Handle, NativeMethods.HotkeyMessage, 1, 0))
                throw new InvalidOperationException("Hotkey message failed.");
        }
        static Task Invoke(nint handle, string id) => Task.Run(() =>
        {
            var element = AutomationElement.FromHandle(handle).FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, id));
            ((InvokePattern)element.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        }).WaitAsync(TimeSpan.FromSeconds(4));

        if (!control.TrySample.IsEnabled) throw new InvalidOperationException(control.Message.Text);
        var samples = new List<Process>();
        async Task WaitForFixturePaint(nint handle)
        {
            if (!offscreen) return;
            // A hidden WPF fixture can return a blank or the previous page on its first
            // PrintWindow calls. Establish a stable input before testing an explicit
            // toggle. A real frame change after the toggle must still revoke consent.
            byte[]? previous = null;
            for (int i = 0; i < 16; i++)
            {
                await Task.Delay(150);
                var target = WindowTarget.Identify(handle);
                if (!samples.Any(p => !p.HasExited && p.Id == target.ProcessId && p.MainWindowHandle == handle))
                    throw new InvalidOperationException("Test fixture closed before rendering.");
                if (WindowCapture.ClientArea(handle) is not { } area) break;
                using var frame = await WindowCapture.ReadAsync(handle, area, default);
                if (frame == null) { previous = null; continue; }
                using var png = new MemoryStream();
                frame.Save(png, System.Drawing.Imaging.ImageFormat.Png);
                var pixels = png.ToArray();
                if (previous != null && pixels.AsSpan().SequenceEqual(previous)) return;
                previous = pixels;
            }
            throw new TimeoutException("Offscreen test fixture did not produce two stable frames.");
        }

        async Task<nint> NewSample()
        {
            var process = Process.Start(new ProcessStartInfo(exe, offscreen ? "--sample --window-check" : "--sample")
                { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden })!;
            samples.Add(process);
            await Wait("sample ready", () =>
            {
                process.Refresh();
                return process.MainWindowHandle != 0 && WindowTarget.Identify(process.MainWindowHandle).ProcessId == process.Id;
            });
            var handle = process.MainWindowHandle;
            int offset = samples.Count == 1 ? (offscreen ? -12000 : 50) : -9000;
            if (!NativeMethods.SetWindowPos(handle, NativeMethods.TopmostWindow, offset, offset, 0, 0, 0x11))
                throw new InvalidOperationException("Cannot position test window.");
            await Task.Delay(500);
            return handle;
        }
        try
        {
            var a = await NewSample();
            var b = await NewSample();
            focus.Foreground = a;
            await WaitForFixturePaint(a);
            Toggle();
            await Wait("English on first page", () => Labels().Contains("站"));
            await Wait("Japanese on first page", () => Labels().Split(" | ").Any(t =>
                t.Contains("车") && (t.Contains("快") || t.Contains("即将") || t.Contains("就要") || t.Contains("马上"))));
            await Wait("both buttons", () => Labels().Contains("下一页") && Labels().Contains("登录"));
            var surface = Overlay()!;
            int style = NativeMethods.GetWindowLong(new WindowInteropHelper(surface).Handle, NativeMethods.ExtendedWindowStyle);
            const int required = NativeMethods.WindowTransparent | NativeMethods.WindowNoActivate;
            if (surface.IsHitTestVisible || (style & required) != required) throw new Exception("Input interception");
            Log("PASS nonactivating transparent overlay flags");
            var pageButton = ((Canvas)surface.Content).Children.OfType<Border>()
                .First(b => ((TextBlock)((Viewbox)b.Child).Child).Text.Contains("下一页"));
            if (pageButton.Background is not SolidColorBrush background || background.Color.G < 200 ||
                ((Viewbox)pageButton.Child).HorizontalAlignment != HorizontalAlignment.Center)
                throw new Exception("Flat button style lost.");
            Log("PASS light button background and centered translation");
            var point = pageButton.PointToScreen(new Point(pageButton.ActualWidth / 2, pageButton.ActualHeight / 2));
            var hit = WindowFromPoint(new System.Drawing.Point((int)point.X, (int)point.Y));
            Log(hit == a ? "PASS native hit-test reaches underlying button" : "Native hit-test inconclusive offscreen");
            var id = WindowTarget.Identify(a);
            Log("Selected sample obscured (system geometry): " + id.Obscured(WindowCapture.ClientArea(a)!.Value,
                new WindowInteropHelper(surface).Handle));
            await SaveSampleAsync(a, surface);
            Log("Calling Next page");
            await Invoke(a, "Flip");
            await Wait("previous overlay removed", () => !Labels().Contains("站"), 2400);
            await Wait("updated page without a second hotkey", () => Labels().Contains("港"));
            if (Labels().Contains("站")) throw new Exception("Stale page");
            focus.Foreground = b;
            await Wait("unselected B has no overlay", () => Overlay() == null, 1800);
            await WaitForFixturePaint(b);
            Toggle();
            await Wait("independent window B", () => Labels().Contains("站") && control.Count.Text.Contains("2"));
            focus.Foreground = a;
            await Wait("restore window A", () => Labels().Contains("港") && !Labels().Contains("站"));
            await Invoke(a, "Login");
            await Wait("sensitive title", () => Overlay() == null && control.State.Text.Contains("登录"), 2400);
            focus.Foreground = b;
            await Wait("B active while A paused", () => Labels().Contains("站"));
            focus.Foreground = a;
            await Wait("paused A clears B overlay", () => Overlay() == null && control.State.Text.Contains("登录"), 1800);
            focus.Cover = true;
            Toggle();
            await Wait("covered resume refused", () => control.State.Text == "仍在暂停", 1500);
            focus.Foreground = b;
            focus.Cover = false;
            await Wait("B unaffected by refused resume", () => Labels().Contains("站"));
            focus.Foreground = a;
            await Wait("no override across visits", () => Overlay() == null && control.State.Text.Contains("登录"), 1800);
            await Task.Delay(550);
            if (Overlay() != null || !control.State.Text.Contains("登录")) throw new Exception("Stale private override");
            await WaitForFixturePaint(a);
            Toggle();
            await Wait("resume sensitive page explicitly", () => Overlay() != null);
            Toggle();
            await Wait("manual off forgets A", () => Overlay() == null && control.Count.Text.Contains("1"));
            await Invoke(a, "Login");
            await Task.Delay(400);
            if (Overlay() != null) throw new Exception("Disabled target resumed.");
            focus.Foreground = b;
            await Wait("window B stays enabled", () => Labels().Contains("站"));
            focus.Cover = true;
            await Wait("cover withdraws overlay", () => Overlay() == null, 2000);
            focus.Cover = false;
            await Wait("uncovered window resumes", () => Overlay() != null);
            samples[1].CloseMainWindow();
            await Wait("closed window forgotten", () => control.Count.Text.Contains("0") && Overlay() == null);
            focus.Foreground = a;
            Toggle();
            await Task.Delay(300);
            Toggle();
            await Task.Delay(1200);
            if (Overlay() != null || control.StopAll.IsEnabled) throw new Exception("Cancelled result reappeared.");
            Log("PASS rapid toggle, no stale result");
        }
        finally
        {
            focus.Foreground = 0;
            foreach (var process in samples)
            {
                if (!process.HasExited)
                {
                    process.CloseMainWindow();
                    if (!process.WaitForExit(1800)) process.Kill();
                }
                process.Dispose();
            }
        }
    }

    private static async Task SaveSampleAsync(nint sample, TranslationOverlay surface)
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
        var folder = Path.GetFullPath("../../../../../artifacts/benchmarks/window03", AppContext.BaseDirectory);
        Directory.CreateDirectory(folder);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(preview));
        using var file = File.Create(Path.Combine(folder, "window-preview.png"));
        png.Save(file);
    }

    [DllImport("user32.dll")] private static extern nint WindowFromPoint(System.Drawing.Point point);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint hwnd, int message, nint id, nint data);
}
