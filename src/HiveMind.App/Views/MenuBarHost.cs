using System.Globalization;
using HiveMind.App.Composition;
using HiveMind.Core.Registry;
using HiveMind.Core.Storage;
using HiveMind.ViewModels.Commands;
using HiveMind.ViewModels.Services;
using HiveMind.ViewModels.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace HiveMind.App.Views;

/// <summary>Fills a window's menu bar from the <see cref="MenuTable"/>, and gives the window its shortcuts.</summary>
internal sealed class MenuBarHost
{
    private const int MaxFavorites = 100;

    // WinUI keeps one map of radio groups for all windows of a thread, so each window needs its own names.
    private static int _lastWindow;

    private readonly MenuBar _bar;
    private readonly ShellViewModel _shell;
    private readonly IUiDispatcher _dispatcher;
    private readonly string _groupSuffix;
    private bool _fillQueued;

    private MenuBarHost(MenuBar bar, ShellViewModel shell, IUiDispatcher dispatcher)
    {
        _bar = bar;
        _shell = shell;
        _dispatcher = dispatcher;
        _lastWindow++;
        _groupSuffix = _lastWindow.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Fills the menu bar and adds the shortcuts.</summary>
    /// <param name="bar">The window's menu bar, empty.</param>
    /// <param name="root">The window's root element, which gets the shortcuts.</param>
    /// <param name="shell">The window's shell.</param>
    /// <param name="dispatcher">The UI thread.</param>
    public static void Attach(MenuBar bar, UIElement root, ShellViewModel shell, IUiDispatcher dispatcher)
    {
        var host = new MenuBarHost(bar, shell, dispatcher);
        foreach (var menu in MenuTable.All)
        {
            bar.Items.Add(host.Build(menu));
        }

        host.AddAccelerators(root);
    }

    private static string Shortcut(CommandDefinition command) => command.Gesture?.ToString() ?? string.Empty;

    private MenuBarItem Build(MenuDefinition definition)
    {
        var menu = new MenuBarItem
        {
            Title = Localized.Get(definition.LabelKey),
            AccessKey = Localized.Get(definition.AccessKeyKey),
        };
        for (var i = 0; i < definition.Entries.Count; i++)
        {
            switch (definition.Entries[i])
            {
                case MenuCommand(var command):
                    menu.Items.Add(Item(command));
                    break;
                case MenuSubmenu submenu:
                    menu.Items.Add(Submenu(submenu));
                    break;

                // The favorites bring their own separator, because without favorites there is none.
                case MenuSeparator when i + 1 < definition.Entries.Count && definition.Entries[i + 1] is MenuFavorites:
                    break;
                case MenuSeparator:
                    menu.Items.Add(new MenuFlyoutSeparator());
                    break;
                case MenuFavorites:
                    KeepFavorites(menu);
                    break;
            }
        }

        return menu;
    }

    private MenuFlyoutSubItem Submenu(MenuSubmenu definition)
    {
        var submenu = new MenuFlyoutSubItem { Text = Localized.Get(definition.LabelKey) };
        foreach (var entry in definition.Commands)
        {
            submenu.Items.Add(Item(entry.Command));
        }

        return submenu;
    }

    private MenuFlyoutItem Item(CommandDefinition command)
    {
        MenuFlyoutItem item = (_shell.IsChecked(command.Id), command.Submenu) switch
        {
            (null, _) => CommandItem(command),
            (_, { } group) => RadioItem(command, group + _groupSuffix),
            _ => ToggleItem(command),
        };
        item.Click += (_, _) => App.Run(_shell.ExecuteAsync(command.Id));
        return item;
    }

    private CommandMenuItem CommandItem(CommandDefinition command)
    {
        var item = new CommandMenuItem(
            Localized.Get(command.LabelKey), CommandTable.TooltipFor(command.Id, Localized.Get), Shortcut(command));

        // Raised each time the menu opens; the menu bar has no event for that.
        item.Loaded += (_, _) => item.DisabledReason = _shell.DisabledReason(command.Id);
        return item;
    }

    private RadioMenuFlyoutItem RadioItem(CommandDefinition command, string group)
    {
        var item = new RadioMenuFlyoutItem { GroupName = group };
        Describe(item, command);
        item.Loaded += (_, _) => item.IsChecked = _shell.IsChecked(command.Id) == true;
        return item;
    }

    private ToggleMenuFlyoutItem ToggleItem(CommandDefinition command)
    {
        var item = new ToggleMenuFlyoutItem();
        Describe(item, command);
        item.Loaded += (_, _) => item.IsChecked = _shell.IsChecked(command.Id) == true;
        return item;
    }

    private static void Describe(MenuFlyoutItem item, CommandDefinition command)
    {
        item.Text = Localized.Get(command.LabelKey);
        item.KeyboardAcceleratorTextOverride = Shortcut(command);
        ToolTipService.SetToolTip(item, CommandTable.TooltipFor(command.Id, Localized.Get));
    }

    private void KeepFavorites(MenuBarItem menu)
    {
        var start = menu.Items.Count;
        FillFavorites(menu, start);

        // A reload adds the favorites one by one, so the menu follows once for all of them.
        _shell.Favorites.Items.CollectionChanged += (_, _) =>
        {
            if (!_fillQueued)
            {
                _fillQueued = true;
                _dispatcher.Post(() =>
                {
                    _fillQueued = false;
                    FillFavorites(menu, start);
                });
            }
        };
    }

    // The favorites are the last entries of their menu.
    private void FillFavorites(MenuBarItem menu, int start)
    {
        while (menu.Items.Count > start)
        {
            menu.Items.RemoveAt(menu.Items.Count - 1);
        }

        var favorites = _shell.Favorites.Items;
        if (favorites.Count == 0)
        {
            return;
        }

        menu.Items.Add(new MenuFlyoutSeparator());
        foreach (var favorite in favorites.Take(MaxFavorites))
        {
            menu.Items.Add(FavoriteItem(favorite));
        }

        if (favorites.Count > MaxFavorites)
        {
            var more = new CommandMenuItem(
                Localized.Get("Menu_MoreFavorites"), CommandTable.TooltipFor(CommandId.OrganizeFavorites, Localized.Get));
            more.Click += (_, _) => App.Run(_shell.ExecuteAsync(CommandId.OrganizeFavorites));
            menu.Items.Add(more);
        }
    }

    private CommandMenuItem FavoriteItem(Favorite favorite)
    {
        var shortcut = favorite.Hotkey is { } hotkey ? Shortcut(CommandTable.Get(CommandId.Favorite1 + hotkey - 1)) : string.Empty;
        var item = new CommandMenuItem(
            RegistryNames.ForDisplay(favorite.Name), RegistryNames.ForDisplay(favorite.Path), shortcut);
        item.Click += (_, _) => App.Run(_shell.GuardAsync(() => _shell.ActiveTab.NavigateToSavedPathAsync(favorite.Path)));
        return item;
    }

    private void AddAccelerators(UIElement root)
    {
        // Its tooltips would name only the shortcut, over the whole window.
        root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        foreach (var command in CommandTable.All)
        {
            foreach (var gesture in new[] { command.Gesture, command.AlternateGesture })
            {
                // Windows does Alt+F4. A * must reach a text box, so the tree handles that one itself.
                if (gesture is not null && command.Id != CommandId.Exit && command.Id != CommandId.ExpandAllBelow)
                {
                    AddAccelerator(
                        root, Enum.Parse<VirtualKey>(gesture.Key), ModifiersOf(gesture), () => App.Run(_shell.ExecuteAsync(command.Id)));
                }
            }
        }

        // As in every Windows program with a menu bar.
        AddAccelerator(root, VirtualKey.F10, VirtualKeyModifiers.None, () => _bar.Items[0].Focus(FocusState.Keyboard));
    }

    private static void AddAccelerator(UIElement root, VirtualKey key, VirtualKeyModifiers modifiers, Action run)
    {
        var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
        accelerator.Invoked += (_, args) =>
        {
            args.Handled = true;
            run();
        };
        root.KeyboardAccelerators.Add(accelerator);
    }

    private static VirtualKeyModifiers ModifiersOf(KeyGesture gesture) =>
        (gesture.Modifiers.HasFlag(KeyModifiers.Ctrl) ? VirtualKeyModifiers.Control : VirtualKeyModifiers.None)
        | (gesture.Modifiers.HasFlag(KeyModifiers.Shift) ? VirtualKeyModifiers.Shift : VirtualKeyModifiers.None)
        | (gesture.Modifiers.HasFlag(KeyModifiers.Alt) ? VirtualKeyModifiers.Menu : VirtualKeyModifiers.None);
}
