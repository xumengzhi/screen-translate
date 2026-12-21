using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using ScreenTranslate.WindowLab;
using Color = System.Drawing.Color;
using Rectangle = System.Drawing.Rectangle;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["fixture"] && Console.IsInputRedirected)
            return RunFixture();
        if (args.Length != 0) return 2;

        try
        {
            CheckAsync().GetAwaiter().GetResult();
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static int RunFixture()
    {
        var client = new Grid { Background = Brushes.White };
        client.Children.Add(new Border
        {
            Background = Brushes.Lime, Margin = new Thickness(20),
            Child = new TextBlock { Text = "Sample text", FontSize = 20 }
        });
        var target = new Window
        {
            Title = "Capture test", Left = 30, Top = 30, Width = 340, Height = 190,
            ShowActivated = false, ShowInTaskbar = false, Content = client
        };
        var app = new Application();
        target.ContentRendered += Ready;
        return app.Run(target);

        async void Ready(object? sender, EventArgs args)
        {
            target.ContentRendered -= Ready;
            var hwnd = new WindowInteropHelper(target).Handle;
            var origin = client.PointToScreen(new Point(0, 0));
            var dpi = VisualTreeHelper.GetDpi(client);
            var area = new Rectangle((int)Math.Round(origin.X), (int)Math.Round(origin.Y),
                (int)Math.Round(client.ActualWidth * dpi.DpiScaleX),
                (int)Math.Round(client.ActualHeight * dpi.DpiScaleY));
            if (WindowCapture.ClientArea(hwnd) != area)
            {
                Console.Error.WriteLine($"Expected client bounds {area}, got {WindowCapture.ClientArea(hwnd)}");
                app.Shutdown(1);
                return;
            }
            var cover = new Window
            {
                Owner = target, Topmost = true, ShowActivated = false, ShowInTaskbar = false,
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                Left = target.Left - 5, Top = target.Top - 5, Width = 350, Height = 200,
                Background = Brushes.Magenta
            };

            Console.WriteLine(hwnd);
            while (await Task.Run(Console.ReadLine) is string command)
            {
                switch (command)
                {
                    case "cover":
                        cover.Show();
                        await Task.Delay(150);
                        Console.WriteLine(new WindowInteropHelper(cover).Handle);
                        continue;
                    case "uncover": cover.Close(); break;
                    case "pause":
                        // Stop pumping messages on purpose, only until the parent resumes us.
                        Console.WriteLine("paused");
                        if (Console.ReadLine() != "resume") { app.Shutdown(); return; }
                        break;
                    case "change":
                        ((Border)client.Children[0]).Background = Brushes.Blue;
                        target.Left += 10;
                        target.Width = 160;
                        break;
                    case "blank": client.Children.Clear(); break;
                    case "minimize": target.WindowState = WindowState.Minimized; break;
                    case "hide": target.WindowState = WindowState.Normal; target.Hide(); break;
                    default: app.Shutdown(1); return;
                }
                await Task.Delay(150);
                Console.WriteLine("ready");
            }
            app.Shutdown();
        }
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        Console.WriteLine($"PASS {message}");
    }

    private static async Task CheckAsync()
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardInput = true, RedirectStandardOutput = true
        };
        if (System.IO.Path.GetFileName(start.FileName).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(Program).Assembly.Location);
        start.ArgumentList.Add("fixture");
        using var child = Process.Start(start)!;

        async Task<string> Reply(string? command = null)
        {
            if (command != null) child.StandardInput.WriteLine(command);
            return await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8))
                ?? throw new InvalidOperationException("Fixture stopped unexpectedly");
        }

        try
        {
            nint hwnd = nint.Parse(await Reply());
            Check(GetWindowThreadProcessId(hwnd, out var pid) != 0 && pid == child.Id, "test window belongs to child");
            var bounds = WindowCapture.ClientArea(hwnd) ?? throw new InvalidOperationException("No client area");
            await CheckFrameAsync("visible client " + bounds, Color.Lime);
            nint cover = nint.Parse(await Reply("cover"));
            Check(WindowFromPoint(new System.Drawing.Point(bounds.X + bounds.Width / 2,
                bounds.Y + bounds.Height / 2)) == cover, "cover in front");
            await CheckFrameAsync("occluded client", Color.Lime);
            await Reply("uncover");
            Check(await WindowCapture.ReadAsync(hwnd, bounds, new CancellationToken(true)) == null, "pre-cancelled");
            Check(await WindowCapture.ReadAsync(hwnd, Rectangle.Inflate(bounds, 1, 1), default) == null, "stale size");

            foreach (var cancel in new[] { false, true })
            {
                Check(await Reply("pause") == "paused", "child paused");
                using var stop = new CancellationTokenSource();
                if (cancel) stop.CancelAfter(100);
                var clock = Stopwatch.StartNew();
                using var blocked = await WindowCapture.ReadAsync(hwnd, bounds, stop.Token);
                long waited = clock.ElapsedMilliseconds;
                Check(blocked == null && waited > (cancel ? 50 : 650) && waited < (cancel ? 500 : 1500),
                    $"{(cancel ? "cancelled" : "timed out")} at {waited} ms");
                for (int i = 0; i < 20; ++i)
                {
                    var retry = WindowCapture.ReadAsync(hwnd, bounds, default);
                    if (!retry.IsCompletedSuccessfully || retry.Result != null)
                        throw new InvalidOperationException("Queued a second capture while blocked");
                }
                await Reply("resume");
                await CheckFrameAsync("20 retries skipped while blocked, recovered after resuming", Color.Lime);
            }

            await Reply("change");
            Check(await WindowCapture.ReadAsync(hwnd, bounds, default) == null, "old bounds after resize");
            bounds = WindowCapture.ClientArea(hwnd) ?? throw new InvalidOperationException("No resized client area");
            await CheckFrameAsync($"10 reads after move, resize and color change {bounds}", Color.Blue, 10);

            await Reply("blank");
            using var blank = await WindowCapture.ReadAsync(hwnd, bounds, default);
            Check(blank == null, "blank white client");
            await Reply("minimize");
            Check(WindowCapture.ClientArea(hwnd) == null, "minimized");
            await Reply("hide");
            Check(WindowCapture.ClientArea(hwnd) == null, "hidden");
            child.StandardInput.Close();
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));
            Check(child.ExitCode == 0 && WindowCapture.ClientArea(hwnd) == null &&
                WindowCapture.ClientArea(0) == null, "closed and null handles");

            async Task CheckFrameAsync(string message, Color expected, int count = 1)
            {
                for (int i = 0; i < count; i++)
                {
                    using var frame = await WindowCapture.ReadAsync(hwnd, bounds, default);
                    if (frame == null || frame.Size != bounds.Size ||
                        frame.GetPixel(8, 8).ToArgb() != Color.White.ToArgb() ||
                        frame.GetPixel(bounds.Width / 2, bounds.Height / 2).ToArgb() != expected.ToArgb())
                        throw new InvalidOperationException(message);
                }
                Console.WriteLine($"PASS {message}");
            }
        }
        finally
        {
            child.StandardInput.Close();
            if (!child.WaitForExit(2000)) child.Kill();
        }
    }

    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(System.Drawing.Point point);
}
