using System.Collections.Specialized;
using System.ComponentModel;
using HiveMind.App.Composition;
using HiveMind.Core.Storage;
using HiveMind.ViewModels.Services;
using HiveMind.ViewModels.Shell;
using HiveMind.ViewModels.Tree;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace HiveMind.App.Views;

/// <summary>
/// What the window shows below its menu bar: the address bar, the navigation pane, and the active tab's
/// tree, values and inspector. One view serves every tab.
/// </summary>
public sealed partial class KeyTabView : UserControl
{
    private readonly Dictionary<KeyTabViewModel, TreeSelection> _selections = [];
    private ShellViewModel? _shell;
    private IUiDispatcher? _dispatcher;

    /// <summary>Makes an empty view.</summary>
    public KeyTabView()
    {
        InitializeComponent();
        AutomationProperties.SetName(TreeSplitter, Localized.Get("Splitter_Tree"));
        AutomationProperties.SetName(InspectorSplitter, Localized.Get("Splitter_Inspector"));
        InspectorSplitter.IsPaneOnRight = true;

        TreeSplitter.Resizing += width => ShowTreeWidth(width);
        TreeSplitter.Resized += SaveTreeWidth;
        TreeSplitter.ResetRequested += () => SaveTreeWidth(PaneWidths.Default);
        InspectorSplitter.Resizing += width => ShowInspectorWidth(width);
        InspectorSplitter.Resized += SaveInspectorWidth;
        InspectorSplitter.ResetRequested += () => SaveInspectorWidth(PaneWidths.Default);
        Panes.SizeChanged += (_, _) => FitPanes();
        Address.Finished += Tree.TakeFocus;
    }

    /// <summary>Shows the shell's favorites and its active tab.</summary>
    /// <param name="shell">The window's shell.</param>
    /// <param name="dispatcher">The UI thread.</param>
    internal void Attach(ShellViewModel shell, IUiDispatcher dispatcher)
    {
        _shell = shell;
        _dispatcher = dispatcher;
        Address.Attach(shell);
        Navigation.Attach(shell);
        Tree.Attach(shell);
        Values.Attach(shell);
        shell.PropertyChanged += OnShellChanged;
        shell.Tabs.CollectionChanged += OnTabsChanged;
        FitPanes();
        ShowTab();
    }

    /// <summary>Gives the address box the keyboard.</summary>
    internal void FocusAddress() => Address.FocusBox();

    /// <summary>Opens the menu with the value list's sort order and columns.</summary>
    internal void ShowColumns() => Values.ShowColumns();

    /// <summary>Stops following the shell, as the window closes.</summary>
    internal void Close()
    {
        if (_shell is not { } shell)
        {
            return;
        }

        _shell = null;
        shell.PropertyChanged -= OnShellChanged;
        shell.Tabs.CollectionChanged -= OnTabsChanged;
        Address.Leave();
        Tree.Leave();
        Values.Leave();
        Inspector.Leave();
        foreach (var selection in _selections.Values)
        {
            selection.Dispose();
        }

        _selections.Clear();
    }

    private void OnShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ShellViewModel.ActiveTab):
                ShowTab();
                break;
            case nameof(ShellViewModel.Layout):
                FitPanes();
                break;
            case nameof(ShellViewModel.Settings) when _shell is { } shell:
                Address.ShowSettings();
                Tree.ShowDensity(shell.Settings.Density);
                Values.ShowSettings(shell.Settings);
                FitPanes();
                break;
        }
    }

    private void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Not from the event's items: a reset doesn't list them.
        foreach (var tab in _selections.Keys.Except(_shell!.Tabs).ToList())
        {
            _selections[tab].Dispose();
            _selections.Remove(tab);
        }
    }

    private void ShowTab()
    {
        if (_shell?.ActiveTab is not { } tab)
        {
            return;
        }

        if (!_selections.TryGetValue(tab, out var selection))
        {
            selection = new TreeSelection(tab, TimeProvider.System, _dispatcher!, _shell.GuardAsync);
            _selections.Add(tab, selection);
        }

        Address.Show(tab);
        Tree.Show(tab, selection);
        Values.Show(tab.Values);
        Inspector.Show(tab);
    }

    private void SaveTreeWidth(double width) => Save(layout => layout with { TreeWidth = width });

    private void SaveInspectorWidth(double width) => Save(layout => layout with { InspectorWidth = width });

    private void Save(Func<WindowLayout, WindowLayout> change)
    {
        if (_shell is { } shell)
        {
            shell.Layout = change(shell.Layout);

            // The layout doesn't change when a pane goes back to the width it is saved with.
            FitPanes();
        }
    }

    private void FitPanes()
    {
        if (_shell is not { } shell || Panes.ActualWidth <= 0)
        {
            return;
        }

        var showInspector = shell.Settings.ShowInspector;
        var (tree, inspector) = PaneWidths.Fit(Panes.ActualWidth, shell.Layout.TreeWidth, shell.Layout.InspectorWidth, showInspector);
        Inspector.Visibility = showInspector ? Visibility.Visible : Visibility.Collapsed;
        InspectorSplitter.Visibility = Inspector.Visibility;

        TreeSplitter.Minimum = PaneWidths.MinTree;
        TreeSplitter.Maximum = PaneWidths.Limit(Panes.ActualWidth, double.MaxValue, PaneWidths.MinTree, inspector, showInspector);
        InspectorSplitter.Minimum = PaneWidths.MinInspector;
        InspectorSplitter.Maximum = PaneWidths.Limit(Panes.ActualWidth, double.MaxValue, PaneWidths.MinInspector, tree, showInspector);
        ShowTreeWidth(tree);
        ShowInspectorWidth(inspector);

        // Favorites leave the tree at least half the height.
        Navigation.MaxHeight = Panes.ActualHeight / 2;
    }

    private void ShowTreeWidth(double width)
    {
        TreeColumn.Width = new GridLength(width);
        TreeSplitter.Value = width;
    }

    private void ShowInspectorWidth(double width)
    {
        InspectorColumn.Width = new GridLength(width);
        InspectorSplitter.Value = width;
    }
}
