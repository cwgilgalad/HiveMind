using System.ComponentModel;
using HiveMind.App.Automation;
using HiveMind.App.Composition;
using HiveMind.Core.Registry;
using HiveMind.Core.Storage;
using HiveMind.ViewModels.Commands;
using HiveMind.ViewModels.Shell;
using HiveMind.ViewModels.Tree;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace HiveMind.App.Views;

/// <summary>
/// The tree of registry keys: a flat list of the rows that show, each indented by its depth. The user's
/// moves go to the tab's <see cref="TreeSelection"/>, and the list follows the tree's selection.
/// </summary>
public sealed partial class RegistryTreeView : ListView
{
    private const double IndentPerLevel = 16;

    // Which row each container shows, for the changes that UI Automation is told about.
    private readonly Dictionary<SelectorItem, TreeRowViewModel> _shown = [];
    private ShellViewModel? _shell;
    private KeyTabViewModel? _tab;
    private TreeSelection? _selection;
    private TreeViewModel? _tree;
    private double _minHeight = ListRows.MinHeightFor(Density.Compact);
    private bool _changingTree;

    /// <summary>Makes an empty tree.</summary>
    public RegistryTreeView()
    {
        InitializeComponent();
        AutomationProperties.SetName(this, Localized.Get("Tree_Name"));
        SelectionChanged += OnSelectionChanged;
        ItemClick += OnItemClick;
        ContainerContentChanging += OnContainerContentChanging;
    }

    /// <summary>What keeps the row's parts to the right of its parents'.</summary>
    /// <param name="depth">The row's depth, 0 for a root key.</param>
    public static Thickness Indent(int depth) => new(depth * IndentPerLevel, 0, 0, 0);

    /// <summary>Whether the row has an arrow: until the key is known to have no subkeys, it may have some.</summary>
    /// <param name="hasChildren">Whether the key has subkeys, when known.</param>
    /// <param name="isLoading">Whether the row shows a progress ring there instead.</param>
    public static Visibility ShowsChevron(bool? hasChildren, bool isLoading) =>
        hasChildren == false || isLoading ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>The row's arrow.</summary>
    /// <param name="isExpanded">Whether the key's subkeys show.</param>
    public static string ChevronOf(bool isExpanded) => Glyph(isExpanded ? "ChevronDownGlyph" : "ChevronRightGlyph");

    /// <summary>The row's badges, as symbols. The row's accessible name has them in words.</summary>
    /// <param name="flags">What kind of key it is.</param>
    /// <param name="access">What the user may do with it.</param>
    /// <param name="changedExternally">Whether another program changed it.</param>
    public static string BadgesOf(KeyAttributes flags, KeyAccess access, bool changedExternally) => string.Concat(
        flags.HasFlag(KeyAttributes.Volatile) ? Glyph("VolatileGlyph") : null,
        flags.HasFlag(KeyAttributes.SymbolicLink) ? Glyph("LinkGlyph") : null,
        flags.HasFlag(KeyAttributes.HiveRoot) ? Glyph("HiveGlyph") : null,
        string.Concat(
            access is KeyAccess.Denied or KeyAccess.Locked ? Glyph("LockGlyph") : null,
            changedExternally ? Glyph("ChangedGlyph") : null));

    /// <summary>What the badges mean, in words.</summary>
    /// <param name="name">The row's accessible name, which has the badges in it.</param>
    /// <param name="accessNote">Why there is a lock, or null.</param>
    public static string BadgeTooltip(string name, string? accessNote) =>
        accessNote is null ? name : name + Environment.NewLine + accessNote;

    /// <summary>Connects the tree to the window's shell.</summary>
    /// <param name="shell">The window's shell.</param>
    internal void Attach(ShellViewModel shell)
    {
        _shell = shell;
        ShowDensity(shell.Settings.Density);
    }

    /// <summary>Shows a tab's tree, with its selected row in view.</summary>
    /// <param name="tab">The tab.</param>
    /// <param name="selection">What the user's moves in the tab's tree go to.</param>
    internal void Show(KeyTabViewModel tab, TreeSelection selection)
    {
        Leave();
        _tab = tab;
        _selection = selection;
        tab.PropertyChanged += OnTabChanged;
        ShowTree(tab.Tree);
    }

    /// <summary>Stops following the tab, as the window closes.</summary>
    internal void Leave()
    {
        if (_tab is { } tab)
        {
            tab.PropertyChanged -= OnTabChanged;
        }

        if (_tree is { } tree)
        {
            tree.PropertyChanged -= OnTreeChanged;
        }

        _tab = null;
        _tree = null;
        _selection = null;
    }

    /// <summary>Gives every row the height of a density.</summary>
    /// <param name="density">The density.</param>
    internal void ShowDensity(Density density)
    {
        _minHeight = ListRows.MinHeightFor(density);
        ListRows.SetMinHeight(this, _minHeight);
    }

    /// <summary>The position of a row among its siblings, for UI Automation.</summary>
    /// <param name="row">The row.</param>
    internal (int Position, int Count) PositionOf(TreeRowViewModel row) => _tree?.PositionOf(row) ?? (0, 0);

    /// <summary>Expands a row; one that is expanded stays as it is.</summary>
    /// <param name="row">The row.</param>
    internal void Expand(TreeRowViewModel row)
    {
        if (!row.IsExpanded)
        {
            _selection?.Expand(row);
        }
    }

    /// <summary>Collapses a row; one that is collapsed stays as it is.</summary>
    /// <param name="row">The row.</param>
    internal void Collapse(TreeRowViewModel row)
    {
        if (row.IsExpanded)
        {
            // The row with the keyboard may be one of those that go away.
            var hadFocus = ListRows.HasFocus(this);
            _selection?.Collapse(row);
            if (hadFocus)
            {
                ShowSelected(focus: true);
            }
        }
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <inheritdoc/>
    protected override void OnPreviewKeyDown(KeyRoutedEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled || _selection is not { } selection || e.Key is not (VirtualKey.Left or VirtualKey.Right)
            || Keys.AnyModifier() || RowOf(e.OriginalSource) is not { } row)
        {
            return;
        }

        // Never to the list, which would scroll sideways.
        e.Handled = true;
        if (e.Key == VirtualKey.Right)
        {
            selection.Expand(row);
        }
        else
        {
            selection.Collapse(row);
        }
    }

    /// <inheritdoc/>
    protected override void OnCharacterReceived(CharacterReceivedRoutedEventArgs e)
    {
        // The characters, not the keys: which key types a plus depends on the keyboard's layout.
        base.OnCharacterReceived(e);
        if (e.Handled || _selection is not { } selection || _shell is not { } shell
            || Keys.IsDown(VirtualKey.Control) != Keys.IsDown(VirtualKey.Menu) || RowOf(e.OriginalSource) is not { } row)
        {
            return;
        }

        switch (e.Character)
        {
            case '+':
                e.Handled = true;
                selection.Expand(row);
                break;
            case '-':
                e.Handled = true;
                selection.Collapse(row);
                break;
            case '*':
                e.Handled = true;
                App.Run(shell.ExecuteAsync(CommandId.ExpandAllBelow));
                break;
        }
    }

    private static string Glyph(string key) => (string)Application.Current.Resources[key];

    private TreeRowViewModel? RowOf(object source) =>
        source is SelectorItem container ? ItemFromContainer(container) as TreeRowViewModel : null;

    private void ShowTree(TreeViewModel tree)
    {
        if (_tree is { } old)
        {
            old.PropertyChanged -= OnTreeChanged;
        }

        _tree = tree;
        tree.PropertyChanged += OnTreeChanged;
        _changingTree = true;
        ItemsSource = tree.Rows;
        _changingTree = false;

        // The list scrolls only to rows it has laid out.
        UpdateLayout();
        ShowSelected(focus: false);
    }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(KeyTabViewModel.Tree) && _tab is { } tab && tab.Tree != _tree)
        {
            ShowTree(tab.Tree);
        }
    }

    private void OnTreeChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(TreeViewModel.Selected):
                ShowSelected(ListRows.HasFocus(this));
                break;
            case nameof(TreeViewModel.ShowTimestamps):
                foreach (var container in ListRows.Realized(this))
                {
                    ShowTimestamp(container);
                }

                break;
        }
    }

    private void ShowSelected(bool focus)
    {
        if (_tree?.Selected is not { } row)
        {
            SelectedItem = null;
        }
        else if (SelectedItem != row || focus)
        {
            ListRows.Select(this, row, focus);
        }
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_changingTree || _tree is not { } tree)
        {
            return;
        }

        if (SelectedItem is TreeRowViewModel row)
        {
            // Otherwise the tree moved its selection, and the list follows.
            if (row != tree.Selected)
            {
                _selection?.Select(row);
            }
        }
        else if (tree.Selected is not null)
        {
            // Ctrl+click on the selected row clears it, and so does a row that goes away. The tree always
            // has a selected key, but the list can't be told so from inside its own event.
            DispatcherQueue.TryEnqueue(() => ShowSelected(focus: false));
        }
    }

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is TreeRowViewModel row)
        {
            _selection?.Open(row);
        }
    }

    // A click on the arrow doesn't select the row, and doesn't take the keyboard.
    private void OnChevronClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TreeRowViewModel row })
        {
            if (row.IsExpanded)
            {
                Collapse(row);
            }
            else
            {
                Expand(row);
            }
        }
    }

    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (_shown.Remove(args.ItemContainer, out var old))
        {
            old.PropertyChanged -= OnRowChanged;
        }

        if (args.InRecycleQueue || args.Item is not TreeRowViewModel row)
        {
            return;
        }

        _shown.Add(args.ItemContainer, row);
        row.PropertyChanged += OnRowChanged;
        args.ItemContainer.MinHeight = _minHeight;
        ShowTimestamp(args.ItemContainer);
        _tree?.OnRowRealized(row);
    }

    private void ShowTimestamp(SelectorItem container)
    {
        if ((container.ContentTemplateRoot as FrameworkElement)?.FindName("LastWrite") is TextBlock text)
        {
            text.Visibility = _tree?.ShowTimestamps == true ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    // The bindings draw the row; this tells screen readers that it opened or closed.
    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TreeRowViewModel.IsExpanded)
            && sender is TreeRowViewModel row
            && AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged)
            && FrameworkElementAutomationPeer.FromElement(this) is Peer peer)
        {
            (peer.CreateItemAutomationPeer(row) as TreeRowAutomationPeer)?.RaiseExpandedChanged();
        }
    }

    private sealed partial class Peer(RegistryTreeView owner) : ListViewAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Tree;

        protected override ItemAutomationPeer OnCreateItemAutomationPeer(object item) =>
            item is TreeRowViewModel row ? new TreeRowAutomationPeer(row, this, owner) : base.OnCreateItemAutomationPeer(item);
    }
}
