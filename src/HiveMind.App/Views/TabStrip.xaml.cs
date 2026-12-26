using System.ComponentModel;
using HiveMind.App.Composition;
using HiveMind.Core.Registry;
using HiveMind.ViewModels.Commands;
using HiveMind.ViewModels.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace HiveMind.App.Views;

/// <summary>The window's tabs, in its title bar (NAV-13). It shows no content; that is below the menu bar.</summary>
public sealed partial class TabStrip : UserControl
{
    private ShellViewModel? _shell;

    /// <summary>Makes a strip without tabs.</summary>
    public TabStrip()
    {
        InitializeComponent();

        // TabView has Ctrl+Tab and Ctrl+F4 of its own. The window's shortcuts do both, and one key press
        // must not switch two tabs.
        Strip.KeyboardAccelerators.Clear();
    }

    /// <summary>The part of the strip that the user drags the window by.</summary>
    internal FrameworkElement DragRegion => DragArea;

    /// <summary>The tooltip of a tab: its key's full path.</summary>
    /// <param name="key">The key the tab shows; null for This PC.</param>
    /// <param name="title">The tab's title.</param>
    public static string TooltipOf(RegistryPath? key, string title) =>
        key is null ? title : RegistryNames.ForDisplay(PathFormatter.Format(key, PathFormat.Full));

    /// <summary>Shows the shell's tabs.</summary>
    /// <param name="shell">The window's shell.</param>
    /// <param name="canDrag">Whether tabs can be dragged. XAML's drag and drop is unreliable in an elevated process.</param>
    internal void Attach(ShellViewModel shell, bool canDrag)
    {
        _shell = shell;
        Strip.CanDragTabs = canDrag;
        Strip.CanReorderTabs = canDrag;
        Strip.AllowDropTabs = canDrag;
        Strip.IsAddTabButtonVisible = true;
        Strip.TabItemsSource = shell.Tabs;
        Strip.SelectedItem = shell.ActiveTab;
        shell.PropertyChanged += OnShellChanged;
    }

    private void OnShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.ActiveTab))
        {
            Strip.SelectedItem = _shell!.ActiveTab;
        }
    }

    // The strip selects nothing while a tab is moved or removed; the shell always has an active tab.
    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_shell is { } shell && Strip.SelectedItem is KeyTabViewModel tab && shell.Tabs.Contains(tab))
        {
            shell.ActiveTab = tab;
        }
    }

    private void OnAddTab(TabView sender, object args) => Execute(CommandId.NewTab);

    private void OnTabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args) => Close(args.Item);

    // Moving a tab takes it out of the list and puts it back, which selects its neighbour.
    private void OnTabDragCompleted(TabView sender, TabViewTabDragCompletedEventArgs args) => Strip.SelectedItem = args.Item;

    private void OnTabDroppedOutside(TabView sender, TabViewTabDroppedOutsideEventArgs args)
    {
        if (args.Item is KeyTabViewModel tab)
        {
            _shell?.TearOut(tab);
        }
    }

    private void OnTabContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (_shell is not { } shell || sender is not TabViewItem { Tag: KeyTabViewModel tab } item)
        {
            return;
        }

        args.Handled = true;

        // The way to a window of its own without dragging (WCAG 2.5.7).
        var label = Localized.Get("Tab_MoveToNewWindow");
        var move = new CommandMenuItem(label, label)
        {
            DisabledReason = shell.Tabs.Count > 1 ? null : Localized.Get("Reason_OnlyTab"),
        };
        move.Click += (_, _) => shell.TearOut(tab);

        var closeTab = CommandTable.Get(CommandId.CloseTab);
        var close = new CommandMenuItem(
            Localized.Get(closeTab.LabelKey),
            CommandTable.TooltipFor(CommandId.CloseTab, Localized.Get),
            closeTab.Gesture?.ToString() ?? string.Empty);
        close.Click += (_, _) => Close(tab);

        var options = new FlyoutShowOptions();
        if (args.TryGetPosition(item, out var position))
        {
            options.Position = position;
        }

        new MenuFlyout { Items = { move, close } }.ShowAt(item, options);
    }

    private void OnStripLoaded(object sender, RoutedEventArgs e)
    {
        // TabView gives its button a tooltip without the shortcut, and no property to change it.
        if (FindByName(Strip, "AddButton") is { } button)
        {
            ToolTipService.SetToolTip(button, CommandTable.TooltipFor(CommandId.NewTab, Localized.Get));
        }
    }

    private static FrameworkElement? FindByName(DependencyObject parent, string name)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            var found = child is FrameworkElement element && element.Name == name ? element : FindByName(child, name);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private void Close(object? item)
    {
        if (item is KeyTabViewModel tab)
        {
            _shell?.CloseTab(tab);
        }
    }

    private void Execute(CommandId id)
    {
        if (_shell is { } shell)
        {
            App.Run(shell.ExecuteAsync(id));
        }
    }
}
