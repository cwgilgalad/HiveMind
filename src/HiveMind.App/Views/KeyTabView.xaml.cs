using HiveMind.ViewModels.Shell;
using Microsoft.UI.Xaml.Controls;

namespace HiveMind.App.Views;

/// <summary>What the window shows below its menu bar: the navigation pane, and the active tab's key.</summary>
public sealed partial class KeyTabView : UserControl
{
    /// <summary>Makes an empty view.</summary>
    public KeyTabView() => InitializeComponent();

    /// <summary>Shows the shell's favorites and its active tab.</summary>
    /// <param name="shell">The window's shell.</param>
    internal void Attach(ShellViewModel shell) => Navigation.Attach(shell);
}
