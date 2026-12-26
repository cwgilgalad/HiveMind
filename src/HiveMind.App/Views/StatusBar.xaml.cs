using System.ComponentModel;
using HiveMind.ViewModels.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace HiveMind.App.Views;

/// <summary>The line at the bottom of the window: how the session runs.</summary>
public sealed partial class StatusBar : UserControl
{
    /// <summary>Makes an empty status bar.</summary>
    public StatusBar() => InitializeComponent();

    /// <summary>Shows the shell's status, while the settings want a status bar.</summary>
    /// <param name="shell">The window's shell.</param>
    internal void Attach(ShellViewModel shell)
    {
        Session.Text = shell.StatusBar.SessionText;
        ToolTipService.SetToolTip(Session, shell.StatusBar.SessionTooltip);
        AutomationProperties.SetName(this, shell.StatusBar.SessionText);
        AutomationProperties.SetHelpText(this, shell.StatusBar.SessionTooltip);
        FollowSettings(shell);
        shell.PropertyChanged += OnShellChanged;
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new ViewAutomationPeer(this, AutomationControlType.StatusBar);

    private void OnShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is ShellViewModel shell && e.PropertyName == nameof(ShellViewModel.Settings))
        {
            FollowSettings(shell);
        }
    }

    private void FollowSettings(ShellViewModel shell) =>
        Visibility = shell.Settings.ShowStatusBar ? Visibility.Visible : Visibility.Collapsed;
}
