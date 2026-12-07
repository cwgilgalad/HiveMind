namespace HiveMind.Core.Registry;

/// <summary>A registry value's data decoded for display (VIEW-03), as <see cref="ValueDecoder.Decode"/> returns it.</summary>
/// <param name="Data">
/// The Data column: the text of a string, the joined items of a multi-string, a number in hex and
/// decimal, or lowercase hex bytes separated by single spaces.
/// </param>
/// <param name="Decoded">
/// The Decoded column: a resolved indirect string, an expanded <c>REG_EXPAND_SZ</c>, a multi-string
/// summary or a link's target path; <see langword="null"/> when there is nothing more to show.
/// </param>
/// <param name="Note">
/// The note in English, for tests, logs and exports, or <see langword="null"/> when there is none. The
/// UI words its own text from <paramref name="NoteKind"/>.
/// </param>
/// <param name="IsMalformed">Whether the data can't be what its type says and is shown as hex.</param>
/// <param name="Items">A multi-string's strings; <see langword="null"/> for every other type.</param>
/// <param name="NoteKind">What the note is about.</param>
public sealed record DecodedValue(
    string Data,
    string? Decoded,
    string? Note,
    bool IsMalformed,
    IReadOnlyList<string>? Items = null,
    ValueNoteKind NoteKind = ValueNoteKind.None);
