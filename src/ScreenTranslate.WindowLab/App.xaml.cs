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
        MainWindow = e.Args.Contains("--motion") ? new MotionWindow() : e.Args.Contains("--sample") ? new PracticeWindow() : new ControlWindow();
        if ((MainWindow is MotionWindow && e.Args.Contains("--motion-check")) ||
            (MainWindow is PracticeWindow && e.Args.Contains("--window-check")))
        {
            MainWindow.ShowActivated = false;
            MainWindow.WindowStartupLocation = WindowStartupLocation.Manual;
            MainWindow.Left = -12000;
            MainWindow.Top = -9000;
        }
        MainWindow.Show();
    }
}
