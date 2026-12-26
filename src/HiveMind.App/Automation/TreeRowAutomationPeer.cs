using HiveMind.App.Views;
using HiveMind.ViewModels.Tree;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

namespace HiveMind.App.Automation;

/// <summary>
/// What a screen reader learns about a row of the registry tree: that it is a tree item, its level, its
/// place among its siblings, and whether it is expanded. The list it is in is flat and says none of that.
/// </summary>
internal sealed partial class TreeRowAutomationPeer : ListViewItemDataAutomationPeer, IExpandCollapseProvider
{
    private readonly TreeRowViewModel _row;
    private readonly RegistryTreeView _tree;

    /// <summary>Makes the peer of a row.</summary>
    /// <param name="row">The row.</param>
    /// <param name="parent">The tree's peer.</param>
    /// <param name="tree">The tree.</param>
    public TreeRowAutomationPeer(TreeRowViewModel row, ListViewBaseAutomationPeer parent, RegistryTreeView tree)
        : base(row, parent)
    {
        _row = row;
        _tree = tree;
    }

    /// <inheritdoc/>
    public ExpandCollapseState ExpandCollapseState =>
        _row.HasChildren == false ? ExpandCollapseState.LeafNode : StateOf(_row.IsExpanded);

    /// <inheritdoc/>
    public void Expand() => _tree.Expand(_row);

    /// <inheritdoc/>
    public void Collapse() => _tree.Collapse(_row);

    /// <summary>Tells UI Automation that the row has just been expanded or collapsed.</summary>
    internal void RaiseExpandedChanged() => RaisePropertyChangedEvent(
        ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty, StateOf(!_row.IsExpanded), StateOf(_row.IsExpanded));

    /// <inheritdoc/>
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.TreeItem;

    /// <inheritdoc/>
    protected override string GetNameCore() => _row.AutomationName;

    /// <inheritdoc/>
    protected override string GetHelpTextCore() => _row.AccessNote ?? string.Empty;

    /// <inheritdoc/>
    protected override int GetLevelCore() => _row.Depth + 1;

    /// <inheritdoc/>
    protected override int GetPositionInSetCore() => _tree.PositionOf(_row).Position;

    /// <inheritdoc/>
    protected override int GetSizeOfSetCore() => _tree.PositionOf(_row).Count;

    /// <inheritdoc/>
    protected override object GetPatternCore(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.ExpandCollapse ? this : base.GetPatternCore(patternInterface);

    private static ExpandCollapseState StateOf(bool isExpanded) =>
        isExpanded ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;
}
