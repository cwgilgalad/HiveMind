using HiveMind.App.Composition;
using HiveMind.Core.Registry;
using HiveMind.Core.Storage;
using HiveMind.ViewModels.Commands;
using HiveMind.ViewModels.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace HiveMind.App.Views;

/// <summary>Where the user can go in one step: This PC and the favorites.</summary>
public sealed partial class NavigationPane : UserControl
{
    private ShellViewModel? _shell;

    /// <summary>Makes a pane without favorites.</summary>
    public NavigationPane()
    {
        InitializeComponent();
        AutomationProperties.SetName(this, Localized.Get("Navigation_Name"));
        Heading.Text = Localized.Get("Favorites_NoticeTitle");
        NoFavorites.Text = Localized.Get("Navigation_NoFavorites");
        AutomationProperties.SetName(List, Heading.Text);
        List.ContainerContentChanging += OnContainerContentChanging;
    }

    internal string ThisPc { get; } = Localized.Get(CommandTable.Get(CommandId.SourcesThisPc).LabelKey);

    internal string ThisPcTooltip { get; } = CommandTable.TooltipFor(CommandId.SourcesThisPc, Localized.Get);

    /// <summary>A name or path as the user may see it, with hidden characters made visible.</summary>
    /// <param name="text">The name or path.</param>
    public static string Display(string text) => RegistryNames.ForDisplay(text);

    /// <summary>Shows the shell's favorites.</summary>
    /// <param name="shell">The window's shell.</param>
    internal void Attach(ShellViewModel shell)
    {
        _shell = shell;
        List.ItemsSource = shell.Favorites.Items;
        ShowIfEmpty(shell);
        shell.Favorites.Items.CollectionChanged += (_, _) => ShowIfEmpty(shell);
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new ViewAutomationPeer(this, AutomationControlType.Group);

    private void ShowIfEmpty(ShellViewModel shell)
    {
        var empty = shell.Favorites.Items.Count == 0;
        NoFavorites.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        List.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnThisPc(object sender, RoutedEventArgs e)
    {
        if (_shell is { } shell)
        {
            App.Run(shell.ExecuteAsync(CommandId.SourcesThisPc));
        }
    }

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (_shell is { } shell && e.ClickedItem is Favorite favorite)
        {
            App.Run(shell.GuardAsync(() => shell.ActiveTab.NavigateToSavedPathAsync(favorite.Path)));
        }
    }

    // Without a name of its own, a row reads as the record's text, id and all.
    private static void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (!args.InRecycleQueue && args.Item is Favorite favorite)
        {
            AutomationProperties.SetName(args.ItemContainer, Display(favorite.Name));
        }
    }
}
