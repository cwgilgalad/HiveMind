namespace HiveMind.ViewModels.Values;

/// <summary>A column of the value list (VIEW-01), which the list can show and sort by.</summary>
public enum ValueColumn
{
    /// <summary>The value's name, or the default value's name.</summary>
    Name,

    /// <summary>The value's type, such as <c>REG_SZ</c>.</summary>
    Type,

    /// <summary>The value's data, decoded for display.</summary>
    Data,

    /// <summary>What the data means: an expansion, a resolved string or a multi-string summary (Expert mode).</summary>
    Decoded,

    /// <summary>The data's full size in bytes (Expert mode).</summary>
    Size,

    /// <summary>The key's last write time, since Windows keeps no time for each value (Expert mode).</summary>
    LastWrite,

    /// <summary>The guide's note on the value; empty until GUIDE-07 (M4), so never shown in M1.</summary>
    Note,
}
