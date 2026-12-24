namespace HiveMind.ViewModels.Export;

/// <summary>The file formats a key exports to (IO-01, IO-02).</summary>
public enum ExportKind
{
    /// <summary>A .reg file in UTF-16, regedit's own format since Windows 2000.</summary>
    RegFile5,

    /// <summary>A .reg file in the system's ANSI code page, for Windows 9x and NT 4.</summary>
    RegFile4,

    /// <summary>A CSV file with one row per value.</summary>
    Csv,

    /// <summary>A JSON file.</summary>
    Json,
}
