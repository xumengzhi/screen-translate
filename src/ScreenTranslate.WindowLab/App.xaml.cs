using System.IO;
using System.Windows;

namespace ScreenTranslate.WindowLab;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // A desktop override or a missing bundle must never redirect window data to another executable.
        Environment.SetEnvironmentVariable("SCREEN_TRANSLATE_TESSERACT",
            Path.Combine(AppContext.BaseDirectory, "ocr", "tesseract.exe"));
        MainWindow = e.Args.Contains("--motion") ? new MotionWindow() : e.Args.Contains("--sample") ? new PracticeWindow() : new ControlWindow();
        MainWindow.Show();
    }
}
