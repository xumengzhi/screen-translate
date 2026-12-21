using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenTranslate.DialogueLab;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var window = new MainWindow
        {
            WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false,
            ShowInTaskbar = false, Left = -30000, Top = -30000
        };
        window.ContentRendered += RunOnce;
        return app.Run(window);

        async void RunOnce(object? sender, EventArgs args)
        {
            window.ContentRendered -= RunOnce;
            try
            {
                await CheckAsync(window);
                app.Shutdown(0);
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                app.Shutdown(1);
            }
        }
    }

    private static async Task CheckAsync(MainWindow window)
    {
        var output = Path.GetFullPath("../../../../../artifacts/benchmarks/hymt2/screens", AppContext.BaseDirectory);
        Directory.CreateDirectory(output);
        Button ButtonByName(string name) => (Button)window.FindName(name);
        string Read(string name) => ((TextBlock)window.FindName(name)).Text;
        void Click(string name)
        {
            var button = ButtonByName(name);
            if (!button.IsEnabled) throw new InvalidOperationException(name + " disabled");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        void Render(string name)
        {
            // Render this WPF visual only, even when the app is offscreen.
            window.UpdateLayout();
            var view = (FrameworkElement)window.Content;
            var image = new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth + 44),
                (int)Math.Ceiling(view.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            var drawing = new DrawingVisual();
            using (var dc = drawing.RenderOpen())
            {
                dc.DrawRectangle(window.Background, null, new Rect(0, 0, image.PixelWidth, image.PixelHeight));
                var brush = new VisualBrush(view)
                {
                    ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(new Point(22, 0), view.RenderSize)
                };
                dc.DrawRectangle(brush, null, new Rect(new Point(22, 0), view.RenderSize));
            }
            image.Render(drawing);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var file = File.Create(Path.Combine(output, name + ".png"));
            encoder.Save(file);
        }
        async Task WaitFor(Func<bool> ready)
        {
            for (var i = 0; i < 240; i++)
            {
                if (ready()) return;
                await Task.Delay(100);
            }
            throw new TimeoutException(Read("Status") + " / " + Read("Speech"));
        }
        bool Translated() => Read("Speaker") == "米拉" && !string.IsNullOrWhiteSpace(Read("Speech"));
        var original = Read("Speech");
        Render("original");
        Click("Translate");
        await WaitFor(Translated);
        Render("translated");
        Console.WriteLine(Read("Speech"));
        Click("Play");
        for (int i = 2; i <= 6; i++)
        {
            int expected = i;
            await WaitFor(() => Read("Counter").StartsWith($"{expected:00}") && Translated());
            Console.WriteLine(Read("Speech"));
        }
        Click("HistoryButton");
        var entries = (ItemsControl)window.FindName("Entries");
        if (entries.Items.Count != 6 || ButtonByName("Play").IsEnabled) throw new Exception("History");
        Render("history");
        Click("HistoryButton");
        Click("Previous");
        Click("Previous");
        Click("Previous");
        await WaitFor(Translated);
        if (!Read("Speech").Contains("第一次")) throw new Exception("Stale translation");
        Click("Translate");
        if (entries.Items.Count != 0 || Translated()) throw new Exception("History survives restore");
        Click("Previous");
        Click("Previous");
        if (Read("Speech") != original) throw new Exception("Restore failed");
        Click("Translate");
        await Task.Delay(90);
        Click("Translate");
        await Task.Delay(650);
        if (Read("Speech") != original || ButtonByName("HistoryButton").IsEnabled) throw new Exception("Cancel");
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        await Task.Delay(250);
        window.UpdateLayout();
        if (window.ActualWidth > window.MinWidth + 2) throw new Exception("Minimum size was not applied");
        Click("Translate");
        await WaitFor(Translated);
        Render("small");
        Click("Next");
        window.Close();
        Console.WriteLine("PASS playback, history, navigation, cancellation and close");
    }
}
