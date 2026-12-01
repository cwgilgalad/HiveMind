using Microsoft.UI.Xaml;

namespace HiveMind.App;

/// <summary>The WinUI application: it opens the main window.</summary>
public partial class App : Application
{
    private Window? _window;

    /// <summary>Loads the application's XAML resources.</summary>
    public App() => InitializeComponent();

    /// <inheritdoc/>
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Activate();
    }
}
