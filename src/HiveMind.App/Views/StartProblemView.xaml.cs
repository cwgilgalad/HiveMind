using HiveMind.App.Composition;
using HiveMind.Core.Registry;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace HiveMind.App.Views;

/// <summary>Says why HiveMind can't start, in place of everything else in the window.</summary>
public sealed partial class StartProblemView : UserControl
{
    private readonly Action _close;

    /// <summary>Makes the view.</summary>
    /// <param name="title">What is wrong, ready to display.</param>
    /// <param name="message">What the user can do, ready to display.</param>
    /// <param name="details">What Windows or HiveMind reported, as it came; null for nothing.</param>
    /// <param name="close">Closes the window.</param>
    internal StartProblemView(string title, string message, string? details, Action close)
    {
        _close = close;
        InitializeComponent();
        AutomationProperties.SetName(this, title);
        Heading.Text = title;
        Explanation.Text = message;
        Details.Text = details is null ? string.Empty : RegistryNames.ForDisplay(details);
        Details.Visibility = details is null ? Visibility.Collapsed : Visibility.Visible;
        CloseButton.Content = Localized.Get("Start_Close");
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new ViewAutomationPeer(this, AutomationControlType.Group);

    private void OnClose(object sender, RoutedEventArgs e) => _close();

    private void OnCloseLoaded(object sender, RoutedEventArgs e) => CloseButton.Focus(FocusState.Programmatic);
}
