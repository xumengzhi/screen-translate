using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using ScreenTranslate.Prototype;
using Forms = System.Windows.Forms;

namespace ScreenTranslate.WindowLab;

public partial class ControlWindow : Window
{
    private sealed class Selection(WindowTarget id)
    {
        internal readonly WindowTarget Id = id;
        internal SubtitleSession History = new(id.Handle);
        internal void ClearHistory()
        {
            History.Close();
            History = new(Id.Handle);
        }
        internal string? Title;
        internal bool Paused;
        internal bool Override;
    }

    private const int ToggleId = 1;
    private readonly Dictionary<nint, Selection> enabled = [];
    private readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromMilliseconds(110) };
    private readonly Forms.NotifyIcon tray = new()
    {
        Icon = System.Drawing.SystemIcons.Application,
        Text = "屏幕翻译 · 对白语境 08", Visible = true
    };
    private HwndSource? source;
    private WindowLifetime? lifetime;
    private TranslationOverlay? overlay;
    private LiveReader? reader;
    private Task? loop;
    private bool hotkey;
    private bool closed;
    private bool changing;
    private Selection? lastSelection;

    private readonly IWindowFocus desktop;
    public ControlWindow() : this(new DesktopFocus()) { }

    internal ControlWindow(IWindowFocus desktop)
    {
        this.desktop = desktop;
        InitializeComponent();
        Activated += (_, _) => { if (Replay.IsExpanded) RefreshReplay(); };
        watch.Tick += (_, _) => Refresh();
        tray.DoubleClick += (_, _) => { WindowState = WindowState.Normal; Activate(); };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        source = (HwndSource)PresentationSource.FromVisual(this);
        source.AddHook(HandleMessage);
        lifetime = new WindowLifetime(hwnd =>
        {
            if (enabled.ContainsKey(hwnd)) Dispatcher.InvokeAsync(() => Forget(hwnd));
        });
        hotkey = lifetime.Available && NativeMethods.RegisterHotKey(source.Handle, ToggleId,
            NativeMethods.ModControl | NativeMethods.ModShift | NativeMethods.ModNoRepeat, NativeMethods.VirtualKeyF9);
        if (!hotkey)
        {
            TryMotion.IsEnabled = TrySample.IsEnabled = false;
            Status("未能启用", lifetime.Available
                ? "Ctrl + Shift + F9 已被占用。请退出旧版或其他占用程序，再重新打开。"
                : "无法确认窗口的关闭状态，请重新启动试用版。");
        }
    }

    private nint HandleMessage(nint hwnd, int message, nint id, nint data, ref bool handled)
    {
        if (hotkey && message == NativeMethods.HotkeyMessage && id == ToggleId)
        {
            handled = true;
            Toggle(WindowTarget.Identify(desktop.Foreground));
        }
        return 0;
    }

    private void Toggle(WindowTarget target)
    {
        if (closed || !hotkey || !target.Current || desktop.Foreground != target.Handle) return;
        if (target.ProcessId == Environment.ProcessId)
        {
            Status("请先切换窗口", "切到要翻译的应用，再按 Ctrl + Shift + F9。");
            return;
        }
        if (enabled.TryGetValue(target.Handle, out var existing) && existing.Id == target)
        {
            if (existing.Paused && existing.Title == target.Title())
            {
                var area = WindowCapture.ClientArea(target.Handle);
                if (area == null || desktop.Covered(target, area.Value, OverlayHandle))
                {
                    Status("仍在暂停", "请先移开遮挡，确认页面安全后再按 Ctrl + Shift + F9。");
                    return;
                }
                existing.Paused = false;
                existing.Override = true;
                Refresh();
                return;
            }
            Forget(target.Handle);
            Status("已还原", "这个窗口已停止翻译。");
            return;
        }
        if (WindowCapture.ClientArea(target.Handle) == null)
        {
            Status("无法读取", "请选择普通桌面窗口，或先还原最小化窗口。", true);
            return;
        }
        Enable(target);
    }

    private void Enable(WindowTarget target)
    {
        enabled[target.Handle] = new Selection(target);
        UpdateCount();
        watch.Start();
        Refresh();
    }

    private void Refresh()
    {
        if (changing || closed) return;
        changing = true;
        try
        {
            foreach (var item in enabled.Values.Where(s => !s.Id.Current).ToArray()) Forget(item.Id.Handle);
            nint front = desktop.Foreground;
            // A paused destination also ends the previous visit. Revoke pending overrides
            // even when no reader could start (e.g. a notification covered the target).
            foreach (var other in enabled.Values)
            {
                if (other.Id.Handle == front || !other.Override) continue;
                other.Override = false;
                other.Paused = true;
            }
            if (!enabled.TryGetValue(front, out var selection))
            {
                if (reader != null)
                {
                    StopReader();
                    Status("已收起译文", "切回已开启的窗口会重新读取画面。");
                }
                return;
            }
            var target = selection.Id;
            if (lastSelection != selection) Replay.IsExpanded = false;
            lastSelection = selection;
            bool switched = reader != null && reader.Target != target;
            if (switched) StopReader();
            string title = target.Title();
            if (selection.Title != title)
            {
                StopReader();
                selection.ClearHistory();
                Recent.Text = "";
                selection.Title = title;
                selection.Paused = false;
                selection.Override = false;
            }
            if (selection.Paused)
            {
                if (switched) Status("可能是登录或支付页面", "已暂停翻译。确认安全后，按 Ctrl + Shift + F9 可在此页继续。");
                return;
            }
            if (!selection.Override && TextPolicy.SensitiveTitle(title))
            {
                Pause(selection);
                return;
            }
            var rect = WindowCapture.ClientArea(front);
            if (reader != null && reader.Target == target && reader.Area == rect
                && loop is { IsCompleted: false } && reader.StillHere)
            {
                if (desktop.Covered(target, reader.Area, OverlayHandle))
                {
                    StopReader();
                    Status("暂时收起", "窗口被遮挡，移开遮挡后继续。");
                }
                return;
            }
            StopReader();
            if (rect == null || !target.Current || desktop.Foreground != target.Handle) return;
            if (desktop.Covered(target, rect.Value, OverlayHandle))
            {
                if (State.Text != "暂时收起") Status("暂时收起", "窗口被遮挡，移开遮挡后继续。");
                return;
            }
            if (rect.Value.Width * (long)rect.Value.Height > 9_000_000)
            {
                Forget(front);
                Status("窗口过大", "请缩小窗口后再按翻译键。", true);
                return;
            }
            if (!selection.Override && TextPolicy.SensitiveTitle(title))
            {
                Pause(selection);
                return;
            }
            reader = new LiveReader(desktop, target, rect.Value, title, selection.Override, selection.History, OnUpdate);
            loop = reader.RunAsync();
        }
        finally { changing = false; }
    }

    private nint OverlayHandle => overlay == null ? 0 : new WindowInteropHelper(overlay).Handle;

    private void OnUpdate(LiveReader sender, LiveReader.Update result)
    {
        if (reader != sender || !sender.StillHere || !enabled.TryGetValue(sender.Target.Handle, out var selection))
            return;
        if (result.Phase != LiveReader.Phase.Display) HideOverlay();
        switch (result.Phase)
        {
            case LiveReader.Phase.Reading:
                Status("正在识别", "仅处理当前窗口的内容区。");
                break;
            case LiveReader.Phase.Moving:
                Status("正在跟随画面", "寻找英文或日文字幕，出现时会自动翻译。");
                break;
            case LiveReader.Phase.Working:
                Status("正在本机翻译", "首次载入模型需要几秒钟。");
                break;
            case LiveReader.Phase.Display:
                var bounds = sender.Area;
                if (desktop.Covered(sender.Target, bounds, OverlayHandle))
                {
                    StopReader();
                    return;
                }
                overlay ??= new TranslationOverlay();
                overlay.ShowTranslations(new Int32Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height),
                    result.Lines!, result.Output!, result.Styles);
                Status("持续翻译中", "再按 Ctrl + Shift + F9 可还原当前窗口。");
                break;
            case LiveReader.Phase.Empty:
                Status("正在等待新内容", "这页没有可显示的译文，翻页后会自动识别。");
                break;
            case LiveReader.Phase.Private:
                Pause(selection);
                break;
            case LiveReader.Phase.Unavailable:
            case LiveReader.Phase.Error:
                Forget(sender.Target.Handle);
                Status("已停止翻译", result.Phase == LiveReader.Phase.Unavailable
                    ? "没有读到有效画面。请换一个普通窗口，或等内容出现后再按翻译键。"
                    : "本机识别或翻译失败。请检查是否完整解压，再按翻译键重试。", true);
                break;
        }
    }

    private void Pause(Selection selection)
    {
        StopReader();
        selection.ClearHistory();
        Replay.IsExpanded = false;
        selection.Paused = true;
        Status("可能是登录或支付页面", "已暂停翻译。确认安全后，按 Ctrl + Shift + F9 可在此页继续。", true);
    }

    private void StopReader()
    {
        HideOverlay();
        if (reader == null) return;
        if (enabled.TryGetValue(reader.Target.Handle, out var selected)) selected.Override = false;
        var old = reader;
        reader = null;
        loop = null;
        old.Dispose();
    }

    private void HideOverlay()
    {
        if (overlay == null) return;
        overlay.Hide();
        overlay.Content = null;
    }

    private void Forget(nint hwnd)
    {
        if (!enabled.Remove(hwnd, out var removed)) return;
        removed.History.Close();
        if (removed == lastSelection)
        {
            lastSelection = null;
            Replay.IsExpanded = false;
        }
        if (reader?.Target.Handle == hwnd) StopReader();
        if (enabled.Count == 0)
        {
            watch.Stop();
            Status("已停止", "没有正在翻译的窗口。");
        }
        else UpdateCount();
    }

    private void UpdateCount()
    {
        Count.Text = $"已开启 {enabled.Count} 个窗口";
        StopAll.IsEnabled = enabled.Count > 0;
    }

    private void Status(string state, string message, bool notify = false)
    {
        State.Text = state;
        Message.Text = message;
        UpdateCount();
        if (notify && !closed) tray.ShowBalloonTip(3500, state, message, Forms.ToolTipIcon.Info);
    }

    private void ClearSelections()
    {
        foreach (var item in enabled.Values) item.History.Close();
        lastSelection = null;
        Replay.IsExpanded = false;
        Recent.Text = "";
        enabled.Clear();
    }

    private void ClearReplay(object sender, RoutedEventArgs e) => Recent.Text = "";

    private void ShowReplay(object sender, RoutedEventArgs e) => RefreshReplay();

    private void RefreshReplay()
    {
        var rows = lastSelection?.History.History;
        Recent.Text = rows is { Count: > 0 }
            ? string.Join("\n\n", rows.Select(row => row.Source + "\n" + (row.Translation ?? "暂无译文")))
            : "还没有字幕记录。停止翻译或关闭窗口后，记录会清空。";
        ReplayScroll.ScrollToEnd();
    }

    private void StopAllWindows(object sender, RoutedEventArgs e)
    {
        watch.Stop();
        StopReader();
        ClearSelections();
        Status("已全部停止", "已清空所有窗口的翻译状态。");
    }

    private async void OpenSample(object sender, RoutedEventArgs e)
    {
        TryMotion.IsEnabled = TrySample.IsEnabled = false;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, sender == TryMotion ? "--motion --showcase" : "--sample")
                { UseShellExecute = false }) ?? throw new InvalidOperationException();
            for (int i = 0; i < 40 && !closed; i++)
            {
                await Task.Delay(100);
                process.Refresh();
                if (process.HasExited) return;
                var target = WindowTarget.Identify(process.MainWindowHandle);
                if (target.ProcessId != process.Id || !target.Current || closed) continue;
                if (!enabled.ContainsKey(target.Handle)) Enable(target);
                if (desktop.Foreground != target.Handle)
                    Status("示例已准备好", "切到示例窗口，窗口会自动开始翻译。");
                return;
            }
            if (!closed) Status("示例已打开", "请切到示例，按 Ctrl + Shift + F9。");
        }
        catch (Exception) { if (!closed) Status("无法打开示例", "请确认程序文件完整。"); }
        finally { TryMotion.IsEnabled = TrySample.IsEnabled = hotkey; }
    }

    protected override void OnClosed(EventArgs e)
    {
        closed = true;
        watch.Stop();
        StopReader();
        ClearSelections();
        lifetime?.Dispose();
        if (hotkey && source != null) NativeMethods.UnregisterHotKey(source.Handle, ToggleId);
        source?.RemoveHook(HandleMessage);
        overlay?.Close();
        tray.Dispose();
        base.OnClosed(e);
    }
}
