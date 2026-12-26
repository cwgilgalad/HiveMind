namespace HiveMind.ViewModels.Commands;

/// <summary>One command: where its menu item sits, its strings and its shortcuts (UX-02).</summary>
/// <param name="Id">The command.</param>
/// <param name="Menu">The menu it sits in, as the mockups' Menus table names it, such as <c>Edit</c>.</param>
/// <param name="Submenu">The submenu it sits in, such as <c>Copy path as</c>, or null for a top-level item.</param>
/// <param name="LabelKey">The <c>.resw</c> key of its label, <c>Command_&lt;Id&gt;_Label</c>.</param>
/// <param name="TooltipKey">The <c>.resw</c> key of its tooltip, <c>Command_&lt;Id&gt;_Tooltip</c>.</param>
/// <param name="Gesture">Its shortcut, or null.</param>
/// <param name="AlternateGesture">A second shortcut, such as <c>Alt+D</c> for the address bar, or null.</param>
/// <param name="InPalette">Whether the command palette lists it.</param>
public sealed record CommandDefinition(
    CommandId Id,
    string Menu,
    string? Submenu,
    string LabelKey,
    string TooltipKey,
    KeyGesture? Gesture,
    KeyGesture? AlternateGesture,
    bool InPalette);
