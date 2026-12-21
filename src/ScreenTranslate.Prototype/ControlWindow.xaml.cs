using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace ScreenTranslate.Prototype;

public partial class ControlWindow : Window
{
    private const int TranslateKey = 1;
    private const int ClearKey = 2;
    private readonly DispatcherTimer watchTarget;
    private readonly Forms.NotifyIcon tray;
    private HwndSource? source;
    private MainWindow? sample;
    private TranslationOverlay? overlay;
    private CancellationTokenSource? pending;
    private nint target;
    private NativeMethods.WindowRect targetRect;
    private System.Drawing.Rectangle screen;

    public ControlWindow()
    {
        InitializeComponent();
        if (Translator.SupportsJapanese)
        {
            Languages.Text = "双语测试版 · 主显示器 · 英语、日语 → 简体中文";
            Instructions.Text = "在本机翻译整个主屏。翻页后请再按一次。测试版可能误译，请避开敏感页面，重要操作以原文为准。";
            EnglishExample.Visibility = Visibility.Collapsed;
            BilingualExample.Visibility = Visibility.Visible;
        }
        watchTarget = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        watchTarget.Tick += (_, _) => CheckTarget();
        tray = new Forms.NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Application,
            Text = "Screen Translate · 屏幕翻译",
            Visible = true
        };
        tray.DoubleClick += (_, _) => { WindowState = WindowState.Normal; Activate(); };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        source = (HwndSource)PresentationSource.FromVisual(this);
        source.AddHook(OnMessage);
        const uint modifiers = NativeMethods.ModControl | NativeMethods.ModShift | NativeMethods.ModNoRepeat;
        bool translate = NativeMethods.RegisterHotKey(source.Handle, TranslateKey, modifiers, NativeMethods.VirtualKeyF9);
        bool clear = NativeMethods.RegisterHotKey(source.Handle, ClearKey, modifiers, NativeMethods.VirtualKeyF8);
        if (!translate || !clear)
        {
            NativeMethods.UnregisterHotKey(source.Handle, TranslateKey);
            NativeMethods.UnregisterHotKey(source.Handle, ClearKey);
            Status.Text = "快捷键注册失败。请关闭重复运行的翻译工具，或释放 Ctrl + Shift + F8/F9 后重开。";
        }
    }

    private nint OnMessage(nint hwnd, int message, nint id, nint data, ref bool handled)
    {
        if (message != NativeMethods.HotkeyMessage) return 0;
        if (id == TranslateKey)
        {
            handled = true;
            _ = TranslateScreenAsync();
        }
        else if (id == ClearKey)
        {
            handled = true;
            Clear("已清除译文");
        }
        return 0;
    }

    private async Task TranslateScreenAsync()
    {
        Clear("正在识别主屏文字…");
        target = NativeMethods.GetForegroundWindow();
        if (target == 0 || !NativeMethods.GetWindowRect(target, out targetRect) || Forms.Screen.PrimaryScreen is not { } primary)
        {
            Clear("无法读取当前桌面，请切到目标窗口后重试。");
            return;
        }
        screen = primary.Bounds;
        watchTarget.Start();
        using var request = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        pending = request;
        var elapsed = Stopwatch.StartNew();

        try
        {
            // Allow the compositor to remove the previous overlay before sampling the desktop.
            NativeMethods.DwmFlush();
            var lines = await ScreenOcr.ReadAsync(request.Token, Translator.SupportsJapanese);
            request.Token.ThrowIfCancellationRequested();
            if (!CheckTarget()) return;
            if (lines.Count == 0)
            {
                Clear("未找到可翻译的文字。可以放大后重试。");
                Notify(Status.Text);
                return;
            }

            Status.Text = $"正在本机翻译 {lines.Count} 行文字…";
            var unique = lines.Select(line => line.Text).Distinct(StringComparer.Ordinal).ToArray();
            var translated = await Translator.TranslateAsync(unique, request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (!CheckTarget()) return;
            if (translated.Count != unique.Length || translated.Any(string.IsNullOrWhiteSpace))
                throw new InvalidOperationException("翻译引擎返回了不完整的结果。");

            var byText = unique.Zip(translated).ToDictionary(pair => pair.First, pair => pair.Second, StringComparer.Ordinal);
            int count = lines.Count(line => line.Text != byText[line.Text]);
            if (count == 0)
            {
                Clear("没有可显示的译文，已保留原画面。");
                return;
            }
            var bounds = new Int32Rect(screen.X, screen.Y, screen.Width, screen.Height);
            overlay ??= new TranslationOverlay();
            overlay.ShowTranslations(bounds, lines, lines.Select(line => byText[line.Text]).ToArray());
            Status.Text = $"已显示 {count} 行译文，用时 {elapsed.Elapsed.TotalSeconds:F1} 秒。";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            if (ReferenceEquals(pending, request))
            {
                Clear("本次翻译超时，可按快捷键重试。");
                Notify(Status.Text);
            }
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(pending, request))
            {
                Clear($"翻译失败。{ex.Message}");
                Notify(Status.Text);
            }
        }
        finally
        {
            if (ReferenceEquals(pending, request)) pending = null;
        }
    }

    private bool CheckTarget()
    {
        if (target != 0 && NativeMethods.GetForegroundWindow() == target
            && NativeMethods.GetWindowRect(target, out var current) && current.Equals(targetRect)
            && Forms.Screen.PrimaryScreen?.Bounds == screen)
            return true;

        Clear("当前窗口已变化，按 Ctrl + Shift + F9 翻译新画面。");
        return false;
    }

    private void Clear(string message)
    {
        watchTarget.Stop();
        target = 0;
        SampleResult.Visibility = Visibility.Collapsed;
        SampleResult.Text = "";
        TryExample.Content = "试译这两句";
        TryExample.IsEnabled = true;
        var previous = pending;
        pending = null;
        previous?.Cancel();
        if (overlay != null)
        {
            overlay.Hide();
            overlay.Content = null;
        }
        Status.Text = message;
    }

    // Render only the built-in example. Never sample the desktop on this path.
    private async void TranslateExample(object sender, RoutedEventArgs e)
    {
        if (SampleResult.IsVisible)
        {
            Clear("已还原例句");
            return;
        }
        Clear("正在本机识别并翻译例句…");
        TryExample.IsEnabled = false;
        using var request = new CancellationTokenSource();
        pending = request;
        try
        {
            var size = SourceLines.RenderSize;
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen())
                drawing.DrawRectangle(new VisualBrush(SourceLines), null, new Rect(size));
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size.Width * 2),
                (int)Math.Ceiling(size.Height * 2), 192, 192, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            using var image = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            encoder.Save(image);
            var bounds = new System.Drawing.Rectangle(0, 0, bitmap.PixelWidth, bitmap.PixelHeight);
            var lines = await ScreenOcr.ReadImageAsync(image, bounds, request.Token);
            if (lines.Count != 2)
                throw new InvalidOperationException("没有完整识别这两条例句。");
            var texts = lines.Select(line => line.Text).ToArray();
            var results = await Translator.TranslateAsync(texts, request.Token);
            request.Token.ThrowIfCancellationRequested();
            SampleResult.Text = string.Join(Environment.NewLine, results);
            SampleResult.Visibility = Visibility.Visible;
            TryExample.Content = "看原文";
            Status.Text = "例句试译完成，未读取桌面。";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (ReferenceEquals(pending, request)) Status.Text = $"试译失败。{ex.Message}";
        }
        finally
        {
            if (ReferenceEquals(pending, request))
            {
                pending = null;
                TryExample.IsEnabled = true;
            }
        }
    }

    private void Notify(string message) =>
        tray.ShowBalloonTip(4000, "Screen Translate", message, Forms.ToolTipIcon.Info);

    private void OpenSample(object sender, RoutedEventArgs e)
    {
        if (sample == null)
        {
            sample = new MainWindow(false);
            sample.Closed += (_, _) => sample = null;
            sample.Show();
        }
        else
        {
            sample.WindowState = WindowState.Normal;
            sample.Activate();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        Clear("已退出");
        overlay?.Close();
        tray.Dispose();
        if (source is { IsDisposed: false })
        {
            NativeMethods.UnregisterHotKey(source.Handle, TranslateKey);
            NativeMethods.UnregisterHotKey(source.Handle, ClearKey);
            source.RemoveHook(OnMessage);
        }
        base.OnClosed(e);
    }
}
