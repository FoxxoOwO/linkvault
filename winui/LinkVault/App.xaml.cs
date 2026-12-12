using Microsoft.UI.Xaml;

namespace LinkVault;

public partial class App : Application
{
    public static Window? Main { get; private set; }

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Main = new MainWindow();
        Main.Activate();
    }
}
