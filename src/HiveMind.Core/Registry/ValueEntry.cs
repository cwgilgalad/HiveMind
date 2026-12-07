namespace HiveMind.Core.Registry;

/// <summary>
/// One registry value as listed: its name, type, full data size and the first bytes of its data.
/// A value list reads at most <see cref="PreviewLimit"/> bytes per value, so a huge value carries only
/// the start of its data.
/// </summary>
/// <param name="Name">
/// The value name exactly as stored, NULs and spaces included. The default value's name is the empty
/// string.
/// </param>
/// <param name="Type">The value's type code.</param>
/// <param name="DataLength">The full size of the value's data, in bytes.</param>
/// <param name="Preview">The value's data, or its first bytes when the value is larger than the preview.</param>
public sealed record ValueEntry(string Name, RegValueType Type, long DataLength, ReadOnlyMemory<byte> Preview)
{
    /// <summary>The most bytes of a value's data that a value list reads: 64 KiB.</summary>
    public const int PreviewLimit = 65_536;

    /// <summary>Whether this is the key's default value, whose name is empty.</summary>
    public bool IsDefault => Name.Length == 0;

    /// <summary>Whether <see cref="Preview"/> holds less than the value's full data.</summary>
    public bool IsTruncated => DataLength > Preview.Length;
}
