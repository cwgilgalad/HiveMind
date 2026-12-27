using System.Globalization;

namespace HiveMind.ViewModels.Commands;

/// <summary>One line of the keyboard shortcuts window.</summary>
/// <param name="Menu">The label of the menu the command is in.</param>
/// <param name="Label">The command's label.</param>
/// <param name="Gesture">Its shortcut, or both when it has two.</param>
public sealed record ShortcutRow(string Menu, string Label, string Gesture);

/// <summary>The keyboard shortcuts window's lines, made from the <see cref="CommandTable"/> (UX-02).</summary>
public static class ShortcutList
{
    /// <summary>Every command that has a shortcut, in the table's order.</summary>
    /// <param name="localize">Looks a <c>.resw</c> key up (R122).</param>
    public static IReadOnlyList<ShortcutRow> For(Func<string, string> localize)
    {
        ArgumentNullException.ThrowIfNull(localize);
        var menus = MenuTable.All.ToDictionary(menu => menu.Name, menu => localize(menu.LabelKey), StringComparer.Ordinal);
        return Array.AsReadOnly(
        [
            .. CommandTable.All
                .Where(command => command.Gesture is not null)
                .Select(command => new ShortcutRow(menus[command.Menu], localize(command.LabelKey), GesturesOf(command, localize))),
        ]);
    }

    private static string GesturesOf(CommandDefinition command, Func<string, string> localize) =>
        command.AlternateGesture is null
            ? command.Gesture!.ToString()
            : string.Format(CultureInfo.CurrentCulture, localize("Shortcuts_TwoGestures"), command.Gesture, command.AlternateGesture);
}
