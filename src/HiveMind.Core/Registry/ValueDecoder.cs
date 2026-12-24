using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace HiveMind.Core.Registry;

/// <summary>
/// Decodes registry value data for display (VIEW-03): strings without their terminator, expanded
/// variables, resolved indirect (MUI) strings, numbers in hex and decimal, multi-string items, and hex
/// bytes for everything else. It reads only the bytes it is given and never touches the registry.
/// </summary>
/// <remarks>
/// A value carries at most one note, by precedence: Malformed, then Truncated, then NotResolved, then
/// the two string notes (R128). A string value with no data at all is empty and carries no note, and a
/// <c>REG_EXPAND_SZ</c> whose expansion would pass <see cref="MaxExpandedLength"/> characters shows no
/// expansion (R129). The notes and the multi-string summary are English, for tests, logs and exports;
/// the UI words its own text from <see cref="DecodedValue.NoteKind"/>.
/// </remarks>
public static class ValueDecoder
{
    /// <summary>The English display name of the default value, whose stored name is empty.</summary>
    public const string DefaultValueName = "(Default)";

    /// <summary>The English text shown for a default value that doesn't exist.</summary>
    public const string ValueNotSet = "(value not set)";

    /// <summary>The note on an indirect string that was not resolved.</summary>
    public const string NotResolvedNote = "Not resolved";

    /// <summary>
    /// The longest expansion of a <c>REG_EXPAND_SZ</c> shown, in characters: the limit Windows documents
    /// for <c>ExpandEnvironmentStrings</c>. A value of many <c>%PATH%</c> references would otherwise
    /// expand to megabytes.
    /// </summary>
    public const int MaxExpandedLength = 32_768;

    private const string NotNulTerminatedNote = "Not NUL-terminated";
    private const string MissingFinalEmptyStringNote = "Missing the final empty string";

    /// <summary>
    /// Decodes a value for display. Data its type can't describe becomes hex with a note; this method
    /// never throws for any data or type code. An exception from <paramref name="resolver"/> is not
    /// caught: a resolver returns <see langword="null"/> instead.
    /// </summary>
    /// <param name="value">The value to decode. At most <see cref="ValueEntry.PreviewLimit"/> bytes of its preview are used.</param>
    /// <param name="resolver">
    /// Resolves a <c>REG_SZ</c> or <c>REG_EXPAND_SZ</c> that starts with <c>@</c>; it receives the whole
    /// string, not expanded. With no resolver, such a string is noted as not resolved. A truncated
    /// string is never passed to it.
    /// </param>
    /// <returns>The decoded value.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    public static DecodedValue Decode(ValueEntry value, IIndirectStringResolver? resolver)
    {
        ArgumentNullException.ThrowIfNull(value);
        return DecodeAny(value.Preview.Length > ValueEntry.PreviewLimit
            ? value with { Preview = value.Preview[..ValueEntry.PreviewLimit] }
            : value, resolver);
    }

    /// <summary>
    /// Decodes all of a value's data, however large, as <see cref="Decode"/> does a preview. The CSV
    /// and JSON exports use it, since their data column holds the full value (Task 8).
    /// </summary>
    /// <param name="value">The value to decode, every byte of its data in its preview.</param>
    /// <param name="resolver">As for <see cref="Decode"/>.</param>
    /// <returns>The decoded value.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    internal static DecodedValue DecodeAll(ValueEntry value, IIndirectStringResolver? resolver)
    {
        ArgumentNullException.ThrowIfNull(value);
        return DecodeAny(value, resolver);
    }

    private static DecodedValue DecodeAny(ValueEntry entry, IIndirectStringResolver? resolver)
    {
        var type = entry.Type;
        if (type == RegValueType.DWord || type == RegValueType.DWordBigEndian || type == RegValueType.QWord)
        {
            return DecodeNumber(entry);
        }

        if (type == RegValueType.Sz || type == RegValueType.ExpandSz)
        {
            return DecodeString(entry, resolver);
        }

        if (type == RegValueType.MultiSz)
        {
            return DecodeMultiString(entry);
        }

        if (type == RegValueType.Link)
        {
            return IsOddLength(entry) ? OddLength(entry) : AsHex(entry, decoded: ReadUtf16(entry.Preview.Span));
        }

        // REG_NONE, REG_BINARY, the three resource types and codes HiveMind doesn't know (R128).
        return AsHex(entry, decoded: null);
    }

    private static DecodedValue DecodeNumber(ValueEntry entry)
    {
        var type = entry.Type;
        var size = type == RegValueType.QWord ? sizeof(ulong) : sizeof(uint);
        if (entry.DataLength != size)
        {
            var unit = entry.DataLength == 1 ? "byte" : "bytes";
            return Malformed(entry, string.Create(
                CultureInfo.InvariantCulture, $"Malformed: {type.Name} with {entry.DataLength:N0} {unit}"));
        }

        var data = entry.Preview.Span;
        if (data.Length < size)
        {
            return AsHex(entry, decoded: null);
        }

        if (type == RegValueType.QWord)
        {
            var qword = BinaryPrimitives.ReadUInt64LittleEndian(data);
            return new DecodedValue(
                string.Create(CultureInfo.InvariantCulture, $"0x{qword:x16} ({qword})"), null, null, false);
        }

        var dword = type == RegValueType.DWordBigEndian
            ? BinaryPrimitives.ReadUInt32BigEndian(data)
            : BinaryPrimitives.ReadUInt32LittleEndian(data);
        return new DecodedValue(
            string.Create(CultureInfo.InvariantCulture, $"0x{dword:x8} ({dword})"), null, null, false);
    }

    private static DecodedValue DecodeString(ValueEntry entry, IIndirectStringResolver? resolver)
    {
        if (IsOddLength(entry))
        {
            return OddLength(entry);
        }

        var all = ReadUtf16(entry.Preview.Span);
        var nul = all.IndexOf('\0', StringComparison.Ordinal);
        var text = nul < 0 ? all : all[..nul];

        // An indirect string is resolved, not expanded, even in a REG_EXPAND_SZ.
        var isIndirect = text.StartsWith('@');
        var decoded = entry.Type == RegValueType.ExpandSz && !isIndirect ? Expand(text) : null;

        if (entry.IsTruncated)
        {
            return new DecodedValue(text, decoded, TruncationNote(entry), false, NoteKind: ValueNoteKind.Truncated);
        }

        if (isIndirect)
        {
            decoded = resolver?.Resolve(text);
            if (decoded is null)
            {
                return new DecodedValue(text, null, NotResolvedNote, false, NoteKind: ValueNoteKind.NotResolved);
            }
        }

        // Programs write an empty string as zero bytes all the time; that is not worth a note (R129).
        return nul < 0 && entry.DataLength > 0
            ? new DecodedValue(text, decoded, NotNulTerminatedNote, false, NoteKind: ValueNoteKind.NotNulTerminated)
            : new DecodedValue(text, decoded, null, false);
    }

    private static DecodedValue DecodeMultiString(ValueEntry entry)
    {
        if (IsOddLength(entry))
        {
            return OddLength(entry);
        }

        // Strings end at each NUL; the first empty string ends the list, as Windows reads it.
        var all = ReadUtf16(entry.Preview.Span);
        var items = new List<string>();
        var ended = false;
        var start = 0;
        while (start < all.Length)
        {
            var nul = all.AsSpan(start).IndexOf('\0');
            if (nul == 0)
            {
                ended = true;
                break;
            }

            var length = nul < 0 ? all.Length - start : nul;
            items.Add(all.Substring(start, length));
            start += length + 1;
        }

        var data = string.Join(' ', items);
        var summary = items.Count switch
        {
            0 => "0 items",
            1 => "1 item: " + items[0],
            _ => string.Create(CultureInfo.InvariantCulture, $"{items.Count:N0} items: ") + string.Join(" | ", items),
        };
        var list = items.AsReadOnly();

        if (entry.IsTruncated)
        {
            return new DecodedValue(data, summary, TruncationNote(entry), false, list, ValueNoteKind.Truncated);
        }

        return ended || entry.DataLength == 0
            ? new DecodedValue(data, summary, null, false, list)
            : new DecodedValue(data, summary, MissingFinalEmptyStringNote, false, list, ValueNoteKind.MissingFinalEmptyString);
    }

    private static DecodedValue AsHex(ValueEntry entry, string? decoded) =>
        entry.IsTruncated
            ? new DecodedValue(Hex(entry.Preview), decoded, TruncationNote(entry), false, NoteKind: ValueNoteKind.Truncated)
            : new DecodedValue(Hex(entry.Preview), decoded, null, false);

    private static DecodedValue Malformed(ValueEntry entry, string note) =>
        new(Hex(entry.Preview), null, note, true, NoteKind: ValueNoteKind.Malformed);

    // UTF-16 data comes in two-byte units; the full size decides, so a truncated value is judged too.
    private static bool IsOddLength(ValueEntry entry) => entry.DataLength % 2 != 0;

    private static DecodedValue OddLength(ValueEntry entry) =>
        Malformed(entry, "Malformed: " + entry.Type.Name + " with an odd byte count");

    private static string TruncationNote(ValueEntry entry) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"Showing the first {entry.Preview.Length:N0} of {entry.DataLength:N0} bytes");

    // A trailing odd byte (only in a preview cut short) is left out.
    private static string ReadUtf16(ReadOnlySpan<byte> data) =>
        Encoding.Unicode.GetString(data[..(data.Length & ~1)]);

    // Expands %NAME% as ExpandEnvironmentStrings does: a defined variable is replaced, and anything else,
    // an undefined name or a lone percent sign, is kept as written. Null when the result would pass
    // MaxExpandedLength (R129). The same code runs on every platform.
    private static string? Expand(string text)
    {
        var result = new StringBuilder();
        var last = 0;
        int next;
        while (last < text.Length && (next = text.IndexOf('%', last + 1)) >= 0)
        {
            if (text[last] == '%' && next > last + 1
                && Environment.GetEnvironmentVariable(text[(last + 1)..next]) is { } value)
            {
                if (!TryAppend(result, value))
                {
                    return null;
                }

                last = next + 1;
                continue;
            }

            if (!TryAppend(result, text.AsSpan(last, next - last)))
            {
                return null;
            }

            last = next;
        }

        return TryAppend(result, text.AsSpan(last)) ? result.ToString() : null;
    }

    private static bool TryAppend(StringBuilder result, ReadOnlySpan<char> text)
    {
        if (result.Length + text.Length > MaxExpandedLength)
        {
            return false;
        }

        result.Append(text);
        return true;
    }

    // Lowercase hex bytes separated by single spaces, written into one string without a string per byte.
    private static string Hex(ReadOnlyMemory<byte> data) =>
        data.IsEmpty
            ? string.Empty
            : string.Create((data.Length * 3) - 1, data, static (chars, bytes) =>
            {
                var source = bytes.Span;
                for (var i = 0; i < source.Length; i++)
                {
                    var at = i * 3;
                    if (i > 0)
                    {
                        chars[at - 1] = ' ';
                    }

                    Convert.TryToHexStringLower(source.Slice(i, 1), chars.Slice(at, 2), out _);
                }
            });
}
