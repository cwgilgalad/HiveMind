using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;

namespace HiveMind.App.Views;

/// <summary>
/// The automation peer of a view. A user control has none by itself, so assistive technology and the
/// UI tests wouldn't find it by its name or its AutomationId.
/// </summary>
/// <param name="owner">The view.</param>
/// <param name="type">What it is.</param>
internal sealed partial class ViewAutomationPeer(FrameworkElement owner, AutomationControlType type)
    : FrameworkElementAutomationPeer(owner)
{
    /// <inheritdoc/>
    protected override AutomationControlType GetAutomationControlTypeCore() => type;
}
