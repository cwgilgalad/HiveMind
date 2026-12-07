namespace HiveMind.Core.Export;

/// <summary>The two .reg file formats regedit imports (IO-01).</summary>
public enum RegFileFormat
{
    /// <summary>
    /// <c>Windows Registry Editor Version 5.00</c>: UTF-16 LE with a byte order mark. It carries any
    /// name or string the registry holds, except a name with a NUL or a line break.
    /// </summary>
    Regedit5,

    /// <summary>
    /// <c>REGEDIT4</c>: the ANSI code page, with no byte order mark. A name or string the code page
    /// can't hold is skipped and reported.
    /// </summary>
    Regedit4,
}
