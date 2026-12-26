using HiveMind.Core.Storage;
using HiveMind.ViewModels.Commands;

namespace HiveMind.ViewModels.Palette;

/// <summary>One row of the command palette (NAV-11): a command or a favorite. Exactly one of <paramref name="Command"/> and <paramref name="Favorite"/> is set.</summary>
/// <param name="Label">The text shown: a command's localized label, or a favorite's name.</param>
/// <param name="GestureText">The shortcut as text, such as <c>Ctrl+1</c>, or null.</param>
/// <param name="Command">The command the row runs, or null for a favorite.</param>
/// <param name="Favorite">The favorite the row goes to, or null for a command.</param>
/// <param name="IsEnabled">Whether the row can be chosen; a disabled command is shown but not selected.</param>
public sealed record PaletteItem(string Label, string? GestureText, CommandId? Command, Favorite? Favorite, bool IsEnabled);
