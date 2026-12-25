using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace ScreenTranslate.Prototype;

internal sealed record LineStyle(Color Paper, Color Ink, bool Centered, bool Wrap = false);

public partial class TranslationOverlay : Window
{
    private Int32Rect lastBounds;

    public TranslationOverlay() => InitializeComponent();

    internal void ShowTranslations(Int32Rect screen, IReadOnlyList<ScreenText> lines, IReadOnlyList<string> translations,
        IReadOnlyList<LineStyle?>? styles = null)
    {
        var canvas = new Canvas { ClipToBounds = true, IsHitTestVisible = false };
        Content = canvas;
        ShowAt(screen);
        var dpi = VisualTreeHelper.GetDpi(this);
        var fill = new SolidColorBrush(Color.FromRgb(23, 57, 56));
        fill.Freeze();

        for (int i = 0; i < lines.Count; i++)
        {
            // Keep untranslated labels as layout boundaries, without painting over them.
            if (lines[i].Text == translations[i]) continue;
            var box = lines[i].Bounds;
            var style = styles?[i];
            double height = box.Height / dpi.DpiScaleY;
            var text = new TextBlock
            {
                Text = translations[i],
                FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"),
                Foreground = style == null ? Brushes.White : new SolidColorBrush(style.Ink),
                FontSize = Math.Clamp(height * (style?.Wrap == true ? 0.36 : 0.81), 7, 30),
            };
            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

            // A longer translation may use empty space up to the next text block on this row.
            int right = screen.X + screen.Width;
            foreach (var other in lines)
            {
                var next = other.Bounds;
                if (next.X >= box.X + box.Width && next.Y < box.Y + box.Height && next.Y + next.Height > box.Y)
                    right = Math.Min(right, next.X);
            }
            // Cover antialiased edge pixels, stopping at the next label.
            double width = style != null
                ? Math.Min(right - box.X, box.Width + 2) / dpi.DpiScaleX
                : Math.Min((right - box.X) / dpi.DpiScaleX,
                    Math.Max(box.Width / dpi.DpiScaleX, text.DesiredSize.Width + 4));
            if (width < 1 || height < 1) continue;
            if (style?.Wrap == true)
            {
                text.TextAlignment = TextAlignment.Center;
                if (text.DesiredSize.Width > width - 2)
                {
                    // Prefer a natural pause to cutting a place name in half. Only the
                    // rendered copy gets a line break, never the history or model text.
                    string split = BreakAtPause(text.Text);
                    if (split != text.Text) text.Text = split;
                    else
                    {
                        text.MaxWidth = Math.Max(width - 2, text.DesiredSize.Width / 2 + text.FontSize);
                        text.TextWrapping = TextWrapping.Wrap;
                    }
                }
            }

            var label = new Border
            {
                Width = width, Height = height, Padding = new Thickness(1, 0, 1, 0),
                Background = style == null ? fill : new SolidColorBrush(style.Paper),
                Child = new Viewbox { StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = style?.Centered == true ? HorizontalAlignment.Center : HorizontalAlignment.Left, Child = text },
            };
            Canvas.SetLeft(label, (box.X - screen.X) / dpi.DpiScaleX);
            Canvas.SetTop(label, (box.Y - screen.Y) / dpi.DpiScaleY);
            canvas.Children.Add(label);
        }
    }

    internal static string BreakAtPause(string text)
    {
        int split = 0;
        for (int i = 1; i < text.Length; i++)
        {
            if (text[i - 1] is not ('，' or '。' or '！' or '？' or '；' or '：')) continue;
            if (Math.Min(i, text.Length - i) * 3 < text.Length) continue;
            if (Math.Abs(2 * i - text.Length) < Math.Abs(2 * split - text.Length)) split = i;
        }
        return split == 0 ? text : text.Insert(split, "\n");
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var handle = new WindowInteropHelper(this).Handle;
        int styles = NativeMethods.GetWindowLong(handle, NativeMethods.ExtendedWindowStyle);
        int error = Marshal.GetLastPInvokeError();
        if (styles == 0 && error != 0)
        {
            throw new Win32Exception(error);
        }

        // AllowsTransparency gives us a layered window. These two styles keep input in the app below it.
        int result = NativeMethods.SetWindowLong(handle, NativeMethods.ExtendedWindowStyle,
            styles | NativeMethods.WindowTransparent | NativeMethods.WindowNoActivate | NativeMethods.WindowTool);
        error = Marshal.GetLastPInvokeError();
        if (result == 0 && error != 0)
        {
            throw new Win32Exception(error);
        }
    }

    public void ShowAt(Int32Rect bounds)
    {
        if (IsVisible && bounds == lastBounds)
        {
            return;
        }

        var handle = new WindowInteropHelper(this).EnsureHandle();
        Position(handle, bounds);
        if (!IsVisible)
        {
            Show();
            Position(handle, bounds);
        }

        lastBounds = bounds;
    }

    private static void Position(nint handle, Int32Rect bounds)
    {
        if (!NativeMethods.SetWindowPos(handle, NativeMethods.TopmostWindow,
            bounds.X, bounds.Y, bounds.Width, bounds.Height,
            NativeMethods.PositionNoActivate | NativeMethods.PositionNoOwnerZOrder))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }
}
