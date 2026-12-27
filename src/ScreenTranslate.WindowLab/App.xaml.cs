using System.IO;
using System.Windows;

namespace ScreenTranslate.WindowLab;

public partial class App : Application
{
    // A desktop override or a missing bundle must never redirect window data to another executable.
    internal static void UseBundledOcr() =>
        Environment.SetEnvironmentVariable("SCREEN_TRANSLATE_TESSERACT",
            Path.Combine(AppContext.BaseDirectory, "ocr", "tesseract.exe"));

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        UseBundledOcr();
        bool motion = e.Args.Contains("--motion"), sample = e.Args.Contains("--sample");
        bool offscreen = motion ? e.Args.Contains("--motion-check") : sample && e.Args.Contains("--window-check");
        // GPU composition can stop updating offscreen WPF windows while
        // their text keeps changing. Only the synthetic child uses software.
        if (offscreen)
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        MainWindow = motion ? new MotionWindow() : sample ? new PracticeWindow() : new ControlWindow();
        if (offscreen)
        {
            MainWindow.ShowActivated = false;
            MainWindow.WindowStartupLocation = WindowStartupLocation.Manual;
            MainWindow.Left = -12000;
            MainWindow.Top = -9000;
        }
        MainWindow.Show();
    }
}
