using HiveMind.App.Automation;
using HiveMind.ViewModels.Tree;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace HiveMind.App.Views;

/// <summary>The list in a <see cref="RegistryTreeView"/>, which tells screen readers that it is a tree.</summary>
public sealed partial class TreeList : ListView
{
    /// <summary>The view this list is in.</summary>
    internal RegistryTreeView? Tree { get; set; }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed partial class Peer(TreeList owner) : ListViewAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Tree;

        protected override ItemAutomationPeer OnCreateItemAutomationPeer(object item) =>
            item is TreeRowViewModel row && owner.Tree is { } tree
                ? new TreeRowAutomationPeer(row, this, tree)
                : base.OnCreateItemAutomationPeer(item);
    }
}
