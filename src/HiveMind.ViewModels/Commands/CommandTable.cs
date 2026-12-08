using System.Collections.Frozen;
using System.Collections.ObjectModel;
using System.Globalization;

namespace HiveMind.ViewModels.Commands;

/// <summary>
/// The one table of commands (UX-02): the menu bar, accelerators, tooltips, the command palette and
/// the keyboard shortcuts window are all built from it. The order is the mockups' Menus table's.
/// </summary>
/// <remarks>
/// Ctrl+F, F3, Ctrl+K, Ctrl+Z, Ctrl+Y, F2, Del, Ctrl+C, Ctrl+V and Ctrl+Shift+Enter stay unbound
/// until the milestones that bring their commands, so a binding never changes meaning. M1 offers no
/// elevation anywhere (R89).
/// </remarks>
public static class CommandTable
{
    private const string File = "File";
    private const string Edit = "Edit";
    private const string View = "View";
    private const string Go = "Go";
    private const string Favorites = "Favorites";
    private const string Tools = "Tools";
    private const string Help = "Help";

    private static readonly ReadOnlyCollection<CommandDefinition> _all = Array.AsReadOnly<CommandDefinition>(
    [
        Item(CommandId.NewTab, File, gesture: Ctrl("T")),
        Item(CommandId.CloseTab, File, gesture: Ctrl("W")),
        Item(CommandId.Export, File, gesture: Ctrl("E")),
        Item(CommandId.ExportReg, File, "Export as"),
        Item(CommandId.ExportCsv, File, "Export as"),
        Item(CommandId.ExportJson, File, "Export as"),
        Item(CommandId.Exit, File, gesture: new("F4", KeyModifiers.Alt)),

        Item(CommandId.CopyPath, Edit, gesture: new("C", KeyModifiers.Ctrl | KeyModifiers.Shift)),
        Item(CommandId.CopyPathShort, Edit, "Copy path as"),
        Item(CommandId.CopyPathFull, Edit, "Copy path as"),
        Item(CommandId.CopyPathPowerShell, Edit, "Copy path as"),
        Item(CommandId.CopyPathRegHeader, Edit, "Copy path as"),
        Item(CommandId.CopyPathNative, Edit, "Copy path as"),
        Item(CommandId.CopyPathRegExe, Edit, "Copy path as"),

        Item(CommandId.ToggleInspector, View, gesture: Ctrl("I")),
        Item(CommandId.ToggleStatusBar, View),
        Item(CommandId.ToggleExpertMode, View),
        Item(CommandId.Columns, View),
        Item(CommandId.Font, View),
        Item(CommandId.DensityCompact, View, "Density"),
        Item(CommandId.DensityComfortable, View, "Density"),
        Item(CommandId.ThemeSystem, View, "Theme"),
        Item(CommandId.ThemeLight, View, "Theme"),
        Item(CommandId.ThemeDark, View, "Theme"),
        Item(CommandId.View64, View, "Registry view"),
        Item(CommandId.View32, View, "Registry view"),
        Item(CommandId.ExpandAllBelow, View, gesture: new("Multiply", KeyModifiers.None)),
        Item(CommandId.Refresh, View, gesture: new("F5", KeyModifiers.None)),

        Item(CommandId.Back, Go, gesture: Alt("Left")),
        Item(CommandId.Forward, Go, gesture: Alt("Right")),
        Item(CommandId.Parent, Go, gesture: Alt("Up")),
        Item(CommandId.AddressBar, Go, gesture: Ctrl("L"), alternate: Alt("D")),

        // The palette doesn't list itself.
        Item(CommandId.CommandPalette, Go, gesture: new("P", KeyModifiers.Ctrl | KeyModifiers.Shift), inPalette: false),
        Item(CommandId.NextTab, Go, gesture: Ctrl("Tab")),
        Item(CommandId.PreviousTab, Go, gesture: new("Tab", KeyModifiers.Ctrl | KeyModifiers.Shift)),
        Item(CommandId.SourcesThisPc, Go, "Sources"),

        Item(CommandId.AddFavorite, Favorites, gesture: Ctrl("D")),
        Item(CommandId.RemoveFavorite, Favorites),
        Item(CommandId.OrganizeFavorites, Favorites),
        Item(CommandId.ImportRegeditFavorites, Favorites),

        // Ctrl+1 to Ctrl+9 go to the favorite with that hotkey. The Favorites menu shows each
        // favorite under its own name, and the palette lists the favorites themselves.
        FavoriteHotkey(CommandId.Favorite1, 1),
        FavoriteHotkey(CommandId.Favorite2, 2),
        FavoriteHotkey(CommandId.Favorite3, 3),
        FavoriteHotkey(CommandId.Favorite4, 4),
        FavoriteHotkey(CommandId.Favorite5, 5),
        FavoriteHotkey(CommandId.Favorite6, 6),
        FavoriteHotkey(CommandId.Favorite7, 7),
        FavoriteHotkey(CommandId.Favorite8, 8),
        FavoriteHotkey(CommandId.Favorite9, 9),

        Item(CommandId.Settings, Tools),

        Item(CommandId.KeyboardShortcuts, Help),
        Item(CommandId.ShowTipsAgain, Help),
        Item(CommandId.HelpTopics, Help, gesture: new("F1", KeyModifiers.None)),
        Item(CommandId.About, Help),
    ]);

    private static readonly FrozenDictionary<CommandId, CommandDefinition> _byId = _all.ToFrozenDictionary(c => c.Id);

    private static readonly FrozenDictionary<KeyGesture, CommandDefinition> _byGesture = IndexGestures();

    /// <summary>Every command, in menu order.</summary>
    public static IReadOnlyList<CommandDefinition> All => _all;

    /// <summary>Returns a command's definition.</summary>
    /// <param name="id">The command.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="id"/> is not a command.</exception>
    public static CommandDefinition Get(CommandId id) =>
        _byId.TryGetValue(id, out var command)
            ? command
            : throw new ArgumentOutOfRangeException(nameof(id), id, "The command table has no such command.");

    /// <summary>Returns the command a shortcut runs, by its gesture or its alternate gesture.</summary>
    /// <param name="gesture">The shortcut pressed.</param>
    /// <returns>The command, or null when the shortcut is unbound.</returns>
    public static CommandDefinition? FindByGesture(KeyGesture gesture)
    {
        ArgumentNullException.ThrowIfNull(gesture);
        return _byGesture.GetValueOrDefault(gesture);
    }

    /// <summary>
    /// A command's tooltip with its shortcut, such as <c>Back (Alt+Left)</c>, or the tooltip alone
    /// for a command with no shortcut.
    /// </summary>
    /// <param name="id">The command.</param>
    /// <param name="localize">Looks a <c>.resw</c> key up (R122).</param>
    public static string TooltipFor(CommandId id, Func<string, string> localize)
    {
        ArgumentNullException.ThrowIfNull(localize);
        var command = Get(id);
        var tooltip = localize(command.TooltipKey);
        return command.Gesture is null
            ? tooltip
            : string.Format(CultureInfo.CurrentCulture, localize("Tooltip_WithGesture"), tooltip, command.Gesture);
    }

    private static CommandDefinition Item(
        CommandId id, string menu, string? submenu = null, KeyGesture? gesture = null, KeyGesture? alternate = null, bool inPalette = true) =>
        new(id, menu, submenu, $"Command_{id}_Label", $"Command_{id}_Tooltip", gesture, alternate, inPalette);

    private static CommandDefinition FavoriteHotkey(CommandId id, int hotkey) =>
        Item(id, Favorites, gesture: Ctrl($"Number{hotkey}"), inPalette: false);

    private static KeyGesture Ctrl(string key) => new(key, KeyModifiers.Ctrl);

    private static KeyGesture Alt(string key) => new(key, KeyModifiers.Alt);

    // A clash keeps the first command; CommandTableTests fails on any clash.
    private static FrozenDictionary<KeyGesture, CommandDefinition> IndexGestures()
    {
        var index = new Dictionary<KeyGesture, CommandDefinition>();
        foreach (var command in _all)
        {
            foreach (var gesture in new[] { command.Gesture, command.AlternateGesture })
            {
                if (gesture is not null)
                {
                    index.TryAdd(gesture, command);
                }
            }
        }

        return index.ToFrozenDictionary();
    }
}
