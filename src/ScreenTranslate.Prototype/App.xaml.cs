using System.Windows;

namespace ScreenTranslate.Prototype;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        MainWindow = e.Args.Contains("--demo") ? new MainWindow() : new ControlWindow();
        MainWindow.Show();
    }
}
