using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace HiveMind.App.UITests;

/// <summary>Reads what the panes of the active tab show.</summary>
internal static class KeyView
{
    /// <summary>What a row shows: its name without the badges that follow it.</summary>
    public static string NameOf(AutomationElement row) => row.Name.Split(", ")[0];

    /// <summary>The rows a list has on screen or near it, top to bottom.</summary>
    public static AutomationElement[] Rows(AppSession app, string list, ControlType type) =>
        app.Window.FindFirstDescendant(cf => cf.ByAutomationId(list)) is { } found
            ? found.FindAllDescendants(cf => cf.ByControlType(type))
            : [];

    /// <summary>The names of the tree's keys, top to bottom.</summary>
    public static List<string> KeyNames(AppSession app) => [.. Rows(app, "RegistryTree", ControlType.TreeItem).Select(NameOf)];

    /// <summary>The names of the value list's values, top to bottom.</summary>
    public static List<string> ValueNames(AppSession app) => [.. Rows(app, "ValueList", ControlType.ListItem).Select(NameOf)];

    /// <summary>Waits for a key's row in the tree.</summary>
    public static AutomationElement Key(AppSession app, string name) =>
        app.WaitFor(
            () => Rows(app, "RegistryTree", ControlType.TreeItem).FirstOrDefault(row => NameOf(row) == name), $"the tree shows {name}");

    /// <summary>The key whose row has the keyboard, or null when something else has it.</summary>
    public static string? FocusedKey(AppSession app) =>
        app.Automation.FocusedElement() is { ControlType: ControlType.TreeItem } row ? NameOf(row) : null;
}
