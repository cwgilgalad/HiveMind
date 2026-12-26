namespace HiveMind.ViewModels.Commands;

/// <summary>One menu of the menu bar.</summary>
/// <param name="Name">Its name in the <see cref="CommandTable"/>, such as <c>File</c>; not for display.</param>
/// <param name="LabelKey">The <c>.resw</c> key of its label.</param>
/// <param name="AccessKeyKey">The <c>.resw</c> key of its access key, one letter.</param>
/// <param name="Entries">What it holds, top to bottom.</param>
public sealed record MenuDefinition(string Name, string LabelKey, string AccessKeyKey, IReadOnlyList<MenuEntry> Entries);

/// <summary>One line of a menu.</summary>
public abstract record MenuEntry;

/// <summary>A command.</summary>
/// <param name="Command">The command it runs.</param>
public sealed record MenuCommand(CommandDefinition Command) : MenuEntry;

/// <summary>A submenu of commands.</summary>
/// <param name="LabelKey">The <c>.resw</c> key of its label.</param>
/// <param name="Commands">Its commands, top to bottom.</param>
public sealed record MenuSubmenu(string LabelKey, IReadOnlyList<MenuCommand> Commands) : MenuEntry;

/// <summary>A line between two groups.</summary>
public sealed record MenuSeparator : MenuEntry;

/// <summary>
/// The place where the view lists the favorites by name. With no favorites, the view shows neither
/// this nor the separator above it.
/// </summary>
public sealed record MenuFavorites : MenuEntry;

/// <summary>The menu bar, ready to draw: the commands of the <see cref="CommandTable"/>, grouped.</summary>
public static class MenuTable
{
    // A separator goes above each of these, or above the submenu it is the first command of.
    private static readonly HashSet<CommandId> _groupStarts =
    [
        CommandId.Export, CommandId.Exit,
        CommandId.Columns, CommandId.View64, CommandId.ExpandAllBelow,
        CommandId.AddressBar, CommandId.NextTab, CommandId.SourcesThisPc,
        CommandId.ImportRegeditFavorites,
        CommandId.About,
    ];

    /// <summary>The menus, left to right.</summary>
    public static IReadOnlyList<MenuDefinition> All { get; } =
        Array.AsReadOnly([.. CommandTable.All.GroupBy(command => command.Menu).Select(menu => Build(menu.Key, menu))]);

    private static MenuDefinition Build(string name, IEnumerable<CommandDefinition> commands)
    {
        var entries = new List<MenuEntry>();
        var submenus = new HashSet<string>(StringComparer.Ordinal);
        foreach (var command in commands)
        {
            if (command.Id is >= CommandId.Favorite1 and <= CommandId.Favorite9
                || (command.Submenu is not null && !submenus.Add(command.Submenu)))
            {
                continue;
            }

            if (_groupStarts.Contains(command.Id))
            {
                entries.Add(new MenuSeparator());
            }

            entries.Add(command.Submenu is { } submenu
                ? new MenuSubmenu(SubmenuLabelKey(submenu), [.. commands.Where(c => c.Submenu == submenu).Select(c => new MenuCommand(c))])
                : new MenuCommand(command));
        }

        if (commands.Any(command => command.Id == CommandId.AddFavorite))
        {
            entries.Add(new MenuSeparator());
            entries.Add(new MenuFavorites());
        }

        return new MenuDefinition(name, $"Menu_{name}_Label", $"Menu_{name}_AccessKey", entries.AsReadOnly());
    }

    private static string SubmenuLabelKey(string submenu) => submenu switch
    {
        "Export as" => "Menu_ExportAs_Label",
        "Copy path as" => "Menu_CopyPathAs_Label",
        "Density" => "Menu_Density_Label",
        "Theme" => "Menu_Theme_Label",
        "Registry view" => "Menu_RegistryView_Label",
        "Sources" => "Menu_Sources_Label",
        _ => throw new ArgumentOutOfRangeException(nameof(submenu), submenu, "The menu table has no label for this submenu."),
    };
}
