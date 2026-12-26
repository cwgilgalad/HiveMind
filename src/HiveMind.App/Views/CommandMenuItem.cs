using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace HiveMind.App.Views;

/// <summary>
/// A menu item that says why it is disabled (R172). WinUI shows no tooltip on a disabled control and
/// the keyboard skips it, so this one stays enabled for input, and only looks and reads as disabled.
/// </summary>
internal sealed partial class CommandMenuItem : MenuFlyoutItem
{
    private readonly string _tooltip;
    private string? _disabledReason;

    /// <summary>Makes an item that can run.</summary>
    /// <param name="text">Its text.</param>
    /// <param name="tooltip">Its tooltip while it can run.</param>
    /// <param name="shortcut">Its shortcut, as text; empty for none.</param>
    public CommandMenuItem(string text, string tooltip, string shortcut = "")
    {
        _tooltip = tooltip;
        Text = text;
        KeyboardAcceleratorTextOverride = shortcut;
        ToolTipService.SetToolTip(this, tooltip);
        Loaded += (_, _) => KeepLook();
    }

    /// <summary>Why the item can't run now; null when it can.</summary>
    public string? DisabledReason
    {
        get => _disabledReason;
        set
        {
            _disabledReason = value;
            AutomationProperties.SetHelpText(this, value ?? string.Empty);
            ToolTipService.SetToolTip(this, value ?? _tooltip);
            VisualStateManager.GoToState(this, value is null ? "Normal" : "Disabled", useTransitions: false);
        }
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    // Each of these picks a visual state for an enabled item, so the disabled one goes over it.

    /// <inheritdoc/>
    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        KeepLook();
    }

    /// <inheritdoc/>
    protected override void OnPointerEntered(PointerRoutedEventArgs e)
    {
        base.OnPointerEntered(e);
        KeepLook();
    }

    /// <inheritdoc/>
    protected override void OnPointerExited(PointerRoutedEventArgs e)
    {
        base.OnPointerExited(e);
        KeepLook();
    }

    /// <inheritdoc/>
    protected override void OnPointerPressed(PointerRoutedEventArgs e)
    {
        base.OnPointerPressed(e);
        KeepLook();
    }

    /// <inheritdoc/>
    protected override void OnPointerReleased(PointerRoutedEventArgs e)
    {
        base.OnPointerReleased(e);
        KeepLook();
    }

    /// <inheritdoc/>
    protected override void OnPointerCaptureLost(PointerRoutedEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        KeepLook();
    }

    /// <inheritdoc/>
    protected override void OnGotFocus(RoutedEventArgs e)
    {
        base.OnGotFocus(e);
        KeepLook();
    }

    /// <inheritdoc/>
    protected override void OnLostFocus(RoutedEventArgs e)
    {
        base.OnLostFocus(e);
        KeepLook();
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        base.OnKeyDown(e);
        KeepLook();
    }

    /// <inheritdoc/>
    protected override void OnKeyUp(KeyRoutedEventArgs e)
    {
        base.OnKeyUp(e);
        KeepLook();
    }

    private void KeepLook()
    {
        if (_disabledReason is not null)
        {
            VisualStateManager.GoToState(this, "Disabled", useTransitions: false);
        }
    }

    private sealed partial class Peer(CommandMenuItem owner) : MenuFlyoutItemAutomationPeer(owner)
    {
        protected override bool IsEnabledCore() => owner.DisabledReason is null && base.IsEnabledCore();
    }
}
