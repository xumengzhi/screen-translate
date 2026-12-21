using System.Windows;

namespace ScreenTranslate.WindowLab;

// This separate process exposes ordinary WPF controls, with no channel to the translator.
public partial class PracticeWindow : Window
{
    private int page;
    private bool login;

    public PracticeWindow()
    {
        InitializeComponent();
        ShowPage();
        MouseWheel += (_, args) =>
        {
            if (!login)
            {
                page = args.Delta < 0 ? 1 : 0;
                ShowPage();
            }
        };
    }

    private void TurnPage(object sender, RoutedEventArgs e)
    {
        page = 1 - page;
        ShowPage();
    }

    private void ChangePrivacy(object sender, RoutedEventArgs e)
    {
        login = !login;
        ShowPage();
    }

    private void ShowPage()
    {
        Title = login ? "Sign in" : "Harbor notes";
        PageCount.Text = login ? "" : $"{page + 1} / 2";
        Flip.Visibility = login ? Visibility.Collapsed : Visibility.Visible;
        Flip.Content = page == 0 ? "Next page" : "Previous page";
        Login.Content = login ? "Go back" : "Sign in";
        Heading.Text = login ? "Sign in" : page == 0 ? "The last train" : "Morning market";
        First.Text = login ? "This is a practice page." : page == 0
            ? "Meet me at the station." : "The market opens at six.";
        Second.Text = login ? "Password" : page == 0
            ? "もうすぐ電車が来ます。" : "夜が明けたら、港で会おう。";
    }
}
