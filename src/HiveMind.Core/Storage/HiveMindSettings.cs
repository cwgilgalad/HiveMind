using System.Collections.Immutable;

namespace HiveMind.Core.Storage;

/// <summary>The app theme: follow Windows, or always light or dark.</summary>
public enum ThemeSetting
{
    /// <summary>Follow the Windows app mode.</summary>
    System,

    /// <summary>Always light.</summary>
    Light,

    /// <summary>Always dark.</summary>
    Dark,
}

/// <summary>How tightly the tree and the value list pack their rows.</summary>
public enum Density
{
    /// <summary>Short rows, the default.</summary>
    Compact,

    /// <summary>Taller rows with more space around each.</summary>
    Comfortable,
}

/// <summary>How much of HiveMind the window shows.</summary>
public enum UiMode
{
    /// <summary>The everyday features, the default.</summary>
    Simple,

    /// <summary>Every feature.</summary>
    Expert,
}

/// <summary>
/// The user's settings, kept in <c>settings.json</c> in the data root and never in the registry
/// (UX-11).
/// </summary>
public sealed record HiveMindSettings
{
    /// <summary>The settings file format this version of HiveMind reads and writes.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>
    /// The default settings. A missing or damaged <c>settings.json</c> loads as this very instance.
    /// </summary>
    public static HiveMindSettings Default { get; } = new();

    /// <summary>The format of the file these settings came from.</summary>
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    /// <summary>The app theme.</summary>
    public ThemeSetting Theme { get; init; } = ThemeSetting.System;

    /// <summary>How tightly rows are packed.</summary>
    public Density Density { get; init; } = Density.Compact;

    /// <summary>Simple or Expert mode.</summary>
    public UiMode Mode { get; init; } = UiMode.Simple;

    /// <summary>Whether root keys show as <c>HKLM</c> rather than <c>HKEY_LOCAL_MACHINE</c>.</summary>
    public bool UseAbbreviations { get; init; } = true;

    /// <summary>The font for names and data, as a comma-separated fallback list.</summary>
    public string DataFontFamily { get; init; } = "Cascadia Mono, Consolas";

    /// <summary>Whether the status bar shows.</summary>
    public bool ShowStatusBar { get; init; } = true;

    /// <summary>Whether the inspector pane shows.</summary>
    public bool ShowInspector { get; init; } = true;

    /// <summary>Whether the tree shows each key's last-write time.</summary>
    public bool ShowTreeTimestamps { get; init; }

    /// <summary>Whether the journal also records navigation and search (spec 7.10).</summary>
    public bool VerboseAudit { get; init; }

    /// <summary>The most keys "Expand all below" opens before it stops (R96).</summary>
    public int ExpandAllLimit { get; init; } = 10_000;

    /// <summary>Whether the next start reopens this session's tabs.</summary>
    public bool RestoreSession { get; init; } = true;

    /// <summary>Whether a "Go to" chip offers a registry path found on the clipboard (NAV-04).</summary>
    public bool ShowClipboardChip { get; init; } = true;

    /// <summary>Whether the first-run welcome has been seen.</summary>
    public bool FirstRunCompleted { get; init; }

    /// <summary>The ids of the tips and one-time notices already shown.</summary>
    public ImmutableHashSet<string> TipsShown { get; init; } = [];

    /// <summary>The value list's column widths, by column name.</summary>
    public ImmutableDictionary<string, double> ValueColumnWidths { get; init; } = ImmutableDictionary<string, double>.Empty;
}
