namespace HiveMind.Core.Registry;

/// <summary>
/// What a <see cref="DecodedValue"/>'s note is about (R128). The UI words its own text from this kind;
/// <see cref="DecodedValue.Note"/> is the English form for tests, logs and exports. A value carries at
/// most one note, chosen in the order the members are declared, from <see cref="Malformed"/> on.
/// </summary>
public enum ValueNoteKind
{
    /// <summary>No note.</summary>
    None,

    /// <summary>
    /// The data can't be what its type says: a number of the wrong length or a string with an odd
    /// byte count. The data is shown as hex.
    /// </summary>
    Malformed,

    /// <summary>The value is larger than the preview, and only its first bytes are shown.</summary>
    Truncated,

    /// <summary>An indirect string (one starting with <c>@</c>) was not resolved, and its raw text is shown.</summary>
    NotResolved,

    /// <summary>A string's data has no terminating NUL; its text is shown.</summary>
    NotNulTerminated,

    /// <summary>A <c>REG_MULTI_SZ</c> lacks the empty string that ends the list; its strings are shown.</summary>
    MissingFinalEmptyString,
}
