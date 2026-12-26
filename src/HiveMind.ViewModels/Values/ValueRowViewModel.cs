using System.Globalization;
using HiveMind.Core.Registry;

namespace HiveMind.ViewModels.Values;

/// <summary>
/// One row of the value list (VIEW-01): a value, or the default value's placeholder row when the key
/// has none. A row never changes once made; loading the key again makes new rows. Every text it
/// shows came through the list's localize function, or is the value's own name and data (R128).
/// </summary>
public sealed class ValueRowViewModel
{
    private readonly string _join;
    private string? _automationName;

    internal ValueRowViewModel(
        ValueEntry? entry,
        string name,
        string typeName,
        string data,
        string fullData,
        string? decoded,
        long size,
        DateTimeOffset? lastWrite,
        string? dataNote,
        bool isMalformed,
        string join)
    {
        Entry = entry;
        Name = name;
        TypeName = typeName;
        Data = data;
        FullData = fullData;
        Decoded = decoded;
        Size = size;
        LastWrite = lastWrite;
        DataNote = dataNote;
        IsMalformed = isMalformed;
        _join = join;
    }

    /// <summary>
    /// The name as shown: the stored name with any NUL drawn as U+2400, or <c>Values_DefaultName</c>
    /// for the default value.
    /// </summary>
    public string Name { get; }

    /// <summary>The type's name, such as <c>REG_SZ</c>; a code HiveMind doesn't know is named by its number.</summary>
    public string TypeName { get; }

    /// <summary>
    /// The data decoded for display, or <c>Values_ValueNotSet</c> for the placeholder row. Text
    /// longer than <see cref="ValueListViewModel.CellTextLimit"/> characters is cut there and
    /// worded with <c>Values_Shortened</c> (R150 as amended).
    /// </summary>
    public string Data { get; }

    /// <summary>
    /// What the data means, when there is more to show: an expansion, a resolved indirect string, a
    /// link's target or a multi-string summary, shortened as <see cref="Data"/> is.
    /// <see langword="null"/> otherwise.
    /// </summary>
    public string? Decoded { get; }

    /// <summary>The data's full size in bytes, though the list holds at most the first 64 KiB.</summary>
    public long Size { get; }

    /// <summary>The key's last write time: Windows keeps no time for each value.</summary>
    public DateTimeOffset? LastWrite { get; }

    /// <summary>The guide's note on the value. Empty until GUIDE-07 (M4).</summary>
    public string? Note { get; }

    /// <summary>
    /// The decoder's note on the data, such as a malformed or truncated value, worded from the
    /// <c>.resw</c> (R128); <see langword="null"/> when there is none. The view shows it as the Data
    /// cell's tooltip.
    /// </summary>
    public string? DataNote { get; }

    /// <summary>Whether this is the default value's row, real or placeholder; it is always the first row.</summary>
    public bool IsDefault => Entry is null || Entry.IsDefault;

    /// <summary>Whether the data can't be what its type says and is shown as hex.</summary>
    public bool IsMalformed { get; }

    /// <summary>What a screen reader says for the row: its name, type, data and any data note.</summary>
    public string AutomationName => _automationName ??= Speak();

    /// <summary>The value as the source listed it, or <see langword="null"/> for the placeholder row.</summary>
    internal ValueEntry? Entry { get; }

    /// <summary>The data decoded for display before it was shortened, which the filter matches.</summary>
    internal string FullData { get; }

    /// <summary>The value's stored name, which the list sorts by: empty for the default value.</summary>
    internal string RawName => Entry?.Name ?? string.Empty;

    // Built when first asked, so a key of thousands of values holds no spoken text for rows never read.
    private string Speak()
    {
        var spoken = Join(Join(Name, TypeName), Data);
        return DataNote is null ? spoken : Join(spoken, DataNote);
    }

    private string Join(string first, string second) =>
        string.Format(CultureInfo.CurrentCulture, _join, first, second);
}
