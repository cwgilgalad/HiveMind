using HiveMind.Core;
using Microsoft.UI.Xaml;

namespace HiveMind.App;

/// <summary>The shell's main window. It is empty for now.</summary>
public sealed partial class MainWindow : Window
{
    /// <summary>Builds the window with its Mica title bar.</summary>
    public MainWindow()
    {
        InitializeComponent();

        Title = BuildInfo.ProductName;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppTitleText.Text = $"{BuildInfo.ProductName} {BuildInfo.InformationalVersion}";
    }
}
