using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ScreenTranslate.Prototype;

public partial class MainWindow : Window
{
    private const int ToggleHotkey = 1;

    private HwndSource? windowSource;
    private TranslationOverlay? overlay;
    private bool hotkeyRegistered;
    private bool overlayEnabled;
    private int clickCount;
    private readonly bool useFixedTranslation;

    public MainWindow() : this(true) { }

    internal MainWindow(bool useFixedTranslation)
    {
        this.useFixedTranslation = useFixedTranslation;
        InitializeComponent();
        if (!useFixedTranslation)
        {
            Title = "Screen Translate / English sample";
            SampleShortcutCaption.Text = "Translate screen";
            OverlayStatus.Text = "Press Ctrl + Shift + F8 to clear the translation.";
        }
        Loaded += (_, _) => NameInput.Focus();
        LocationChanged += (_, _) => UpdateOverlay();
        SizeChanged += (_, _) => UpdateOverlay();
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(UpdateOverlay, DispatcherPriority.Loaded);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (!useFixedTranslation)
        {
            return;
        }

        windowSource = (HwndSource)PresentationSource.FromVisual(this);
        windowSource.AddHook(HandleWindowMessage);

        hotkeyRegistered = NativeMethods.RegisterHotKey(
            windowSource.Handle,
            ToggleHotkey,
            NativeMethods.ModControl | NativeMethods.ModShift | NativeMethods.ModNoRepeat,
            NativeMethods.VirtualKeyF9);

        if (!hotkeyRegistered)
        {
            OverlayStatus.Text = $"Could not register Ctrl + Shift + F9 (Windows error {Marshal.GetLastPInvokeError()}). "
                + "Release the shortcut and reopen the prototype.";
        }
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        if (overlayEnabled)
        {
            DisableOverlay();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        if (hotkeyRegistered && windowSource is { IsDisposed: false })
        {
            NativeMethods.UnregisterHotKey(windowSource.Handle, ToggleHotkey);
            windowSource.RemoveHook(HandleWindowMessage);
        }

        base.OnClosed(e);
    }

    private nint HandleWindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != NativeMethods.HotkeyMessage || wParam != ToggleHotkey)
        {
            return 0;
        }

        handled = true;
        if (overlayEnabled)
        {
            DisableOverlay();
        }
        else if (IsActive)
        {
            overlayEnabled = true;
            OverlayStatus.Text = "Overlay on";
            UpdateOverlay();
        }

        return 0;
    }

    private void UpdateOverlay()
    {
        if (!overlayEnabled || !ApplyButton.IsVisible)
        {
            return;
        }

        var buttonRect = ApplyButton.TransformToAncestor(DemoScroll)
            .TransformBounds(new Rect(ApplyButton.RenderSize));

        var viewport = new Rect(0, 0, DemoScroll.ViewportWidth, DemoScroll.ViewportHeight);
        if (!viewport.Contains(buttonRect))
        {
            overlay?.Hide();
            return;
        }

        // PointToScreen returns physical pixels. Keep native positioning in that coordinate space.
        var upperLeft = ApplyButton.PointToScreen(new Point(3, 3));
        var lowerRight = ApplyButton.PointToScreen(new Point(ApplyButton.ActualWidth - 3, ApplyButton.ActualHeight - 3));
        var bounds = new Int32Rect(
            (int)Math.Round(upperLeft.X),
            (int)Math.Round(upperLeft.Y),
            (int)Math.Round(lowerRight.X - upperLeft.X),
            (int)Math.Round(lowerRight.Y - upperLeft.Y));

        try
        {
            overlay ??= new TranslationOverlay { Owner = this };
            overlay.ShowAt(bounds);
        }
        catch (Win32Exception error)
        {
            DisableOverlay();
            OverlayStatus.Text = $"Could not display the overlay (Windows error {error.NativeErrorCode}).";
        }
    }

    private void DisableOverlay()
    {
        overlayEnabled = false;
        overlay?.Hide();
        OverlayStatus.Text = "Overlay off";
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e) => UpdateOverlay();

    private void OnApply(object sender, RoutedEventArgs e) => ClickCount.Text = $"Button clicks: {++clickCount}";
}
