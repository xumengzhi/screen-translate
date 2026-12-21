using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using ScreenTranslate.Prototype;

namespace ScreenTranslate.DialogueLab;

public partial class MainWindow : Window
{
    // Only source lines ship in the demo. The local worker generates every translation.
    private static readonly string[] Lines =
    [
        "Took you long enough. The tea’s gone cold.",
        "ほら、猫まで寝ちゃったよ。",
        "Do you remember the first time we met?",
        "あの時も、こんな夕焼けだったね。",
        "We still have time before the last train.",
        "夜が明けたら、港で会おう。"
    ];

    private readonly DispatcherTimer playback = new() { Interval = TimeSpan.FromSeconds(4) };
    private int index;
    private SubtitleSession? session;
    private SubtitleSession.Visit? visit;
    private LocalTranslator? worker;
    private (SubtitleSession.Cue Cue, string Source)? waiting;
    private bool running;

    public MainWindow()
    {
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        playback.Tick += (_, _) => SelectLine(index + 1);
        SelectLine(0);
    }

    private void SelectLine(int next)
    {
        index = next;
        if (index == Lines.Length - 1) SetPlayback(false);
        Counter.Text = $"{index + 1:00}  /  {Lines.Length:00}";
        Previous.IsEnabled = index > 0;
        Next.IsEnabled = index < Lines.Length - 1;
        Speech.Text = Lines[index];
        Speaker.Text = "Mira";
        Status.Text = "仅试译这六句对白，屏幕内容不会被读取。";
        if (session == null || visit == null || worker == null) return;

        // The source and the translated line occupy the same WPF element.
        var cue = session.Appear(visit, Lines[index], Int32Rect.Empty)!;
        waiting = (cue, Lines[index]);
        Status.Text = "正在本机翻译…";
        UpdateHistory();
        if (!running) TranslatePending(worker, session);
    }

    private async void TranslatePending(LocalTranslator owner, SubtitleSession active)
    {
        running = true;
        try
        {
            // Coalesce rapid navigation. A late result can update history but not the new line.
            while (waiting is { } request)
            {
                waiting = null;
                var output = await owner.TranslateAsync(request.Source, "", CancellationToken.None);
                if (worker != owner) return;
                active.Complete(request.Cue, output, refined: true);
                if (active.Visible is { } current)
                {
                    Speech.Text = current.Text;
                    Speaker.Text = "米拉";
                    Status.Text = "本机生成 · 译文可能有误。看原文会清空本次回看。";
                }
                UpdateHistory();
            }
        }
        catch (Exception error)
        {
            if (worker != owner) return;
            StopTranslation();
            Status.Text = error.Message;
        }
        finally
        {
            if (worker == owner) running = false;
        }
    }

    private void ToggleTranslation(object sender, RoutedEventArgs e)
    {
        if (session != null)
        {
            StopTranslation();
            return;
        }
        var handle = new WindowInteropHelper(this).Handle;
        session = new SubtitleSession(handle);
        visit = session.BeginPage(handle);
        worker = new LocalTranslator();
        Translate.Content = "看原文";
        HistoryButton.IsEnabled = true;
        SelectLine(index);
    }

    private void StopTranslation()
    {
        SetPlayback(false);
        session?.Close();
        session = null;
        visit = null;
        waiting = null;
        running = false;
        var previous = worker;
        worker = null;
        previous?.Dispose();
        Entries.ItemsSource = null;
        HistoryPanel.Visibility = Visibility.Collapsed;
        HistoryButton.IsEnabled = false;
        HistoryButton.Content = "回看对白";
        Translate.Content = "翻成中文";
        Play.IsEnabled = true;
        SelectLine(index);
    }

    private void UpdateHistory()
    {
        if (session == null) return;
        HistoryButton.Content = HistoryPanel.IsVisible ? "返回对白" : $"回看对白  {session.History.Count}";
        if (HistoryPanel.IsVisible)
        {
            Entries.ItemsSource = session.History;
            HistoryScroll.ScrollToEnd();
        }
    }

    private void ToggleHistory(object sender, RoutedEventArgs e)
    {
        if (session == null) return;
        SetPlayback(false);
        var show = !HistoryPanel.IsVisible;
        HistoryPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Previous.IsEnabled = !show && index > 0;
        Next.IsEnabled = !show && index < Lines.Length - 1;
        Play.IsEnabled = !show;
        UpdateHistory();
    }

    private void SetPlayback(bool play)
    {
        playback.IsEnabled = play;
        Play.Content = play ? "暂停播放" : "自动播放";
    }

    private void TogglePlayback(object sender, RoutedEventArgs e)
    {
        if (index == Lines.Length - 1) SelectLine(0);
        SetPlayback(!playback.IsEnabled);
    }

    private void PreviousLine(object sender, RoutedEventArgs e)
    {
        SetPlayback(false);
        if (index > 0) SelectLine(index - 1);
    }

    private void NextLine(object sender, RoutedEventArgs e)
    {
        SetPlayback(false);
        if (index < Lines.Length - 1) SelectLine(index + 1);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.IsRepeat) return;
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
            ToggleTranslation(sender, e);
        else if (e.Key == Key.Escape && HistoryPanel.IsVisible) ToggleHistory(sender, e);
        else if (e.Key == Key.Left && Previous.IsEnabled) PreviousLine(sender, e);
        else if (e.Key == Key.Right && Next.IsEnabled) NextLine(sender, e);
        else return;
        e.Handled = true;
    }

    protected override void OnClosed(EventArgs e)
    {
        StopTranslation();
        base.OnClosed(e);
    }
}
