using HiveMind.Core.Registry;

namespace HiveMind.Core.Storage;

/// <summary>One open tab (NAV-13).</summary>
/// <param name="Path">The key the tab shows, as the text the tab holds.</param>
/// <param name="Bitness">The registry view the tab browses (NAV-08).</param>
/// <param name="SelectedValue">The selected value's name, or null when none is selected.</param>
public sealed record TabState(string Path, RegistryBitness Bitness, string? SelectedValue);

/// <summary>The window's size and pane widths, in device-independent pixels.</summary>
/// <param name="Width">The window's width.</param>
/// <param name="Height">The window's height.</param>
/// <param name="TreeWidth">The tree pane's width.</param>
/// <param name="InspectorWidth">The inspector pane's width.</param>
/// <param name="Maximized">Whether the window was maximized.</param>
public sealed record WindowLayout(double Width, double Height, double TreeWidth, double InspectorWidth, bool Maximized);

/// <summary>What the next start restores, kept in <c>session.json</c> in the data root (NAV-13, UX-11).</summary>
/// <param name="SchemaVersion">The format version; this HiveMind knows only <see cref="CurrentSchemaVersion"/>.</param>
/// <param name="Tabs">The open tabs, in order.</param>
/// <param name="ActiveTab">The index of the active tab in <paramref name="Tabs"/>.</param>
/// <param name="Layout">The window's size and pane widths.</param>
/// <param name="PathHistory">The paths typed or pasted in the address bar, most recent first.</param>
public sealed record SessionState(int SchemaVersion, IReadOnlyList<TabState> Tabs, int ActiveTab, WindowLayout Layout, IReadOnlyList<string> PathHistory)
{
    /// <summary>The format version this HiveMind reads and writes.</summary>
    public const int CurrentSchemaVersion = 1;
}
