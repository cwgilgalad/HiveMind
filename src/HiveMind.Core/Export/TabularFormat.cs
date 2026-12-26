namespace HiveMind.Core.Export;

/// <summary>The tabular export formats (IO-02): one row per value.</summary>
public enum TabularFormat
{
    /// <summary>RFC 4180 CSV in UTF-8 with a byte order mark, with a header row.</summary>
    Csv,

    /// <summary>A JSON array with one object per value, in UTF-8 with no byte order mark.</summary>
    Json,
}
