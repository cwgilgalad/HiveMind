using System.Globalization;

namespace HiveMind.Core.Registry;

/// <summary>
/// A registry value type code, such as <c>REG_SZ</c> or <c>REG_DWORD</c>. Any 32-bit code is allowed,
/// because the registry stores whatever code a program writes; codes 0 to 11 are the documented types.
/// </summary>
/// <param name="Code">The type code as the registry stores it.</param>
public readonly record struct RegValueType(uint Code)
{
    /// <summary><c>REG_NONE</c> (0): no defined type.</summary>
    public static readonly RegValueType None = new(0);

    /// <summary>
    /// <c>REG_SZ</c> (1): a NUL-terminated UTF-16 string. The string types keep their Win32 names, as
    /// <see cref="DWord"/> and <see cref="QWord"/> do, because analyzer rule CA1720 refuses a member
    /// named <c>String</c> (R129).
    /// </summary>
    public static readonly RegValueType Sz = new(1);

    /// <summary><c>REG_EXPAND_SZ</c> (2): a NUL-terminated UTF-16 string with environment variables.</summary>
    public static readonly RegValueType ExpandSz = new(2);

    /// <summary><c>REG_BINARY</c> (3): binary data.</summary>
    public static readonly RegValueType Binary = new(3);

    /// <summary><c>REG_DWORD</c> (4): a 32-bit little-endian number.</summary>
    public static readonly RegValueType DWord = new(4);

    /// <summary><c>REG_DWORD_BIG_ENDIAN</c> (5): a 32-bit big-endian number.</summary>
    public static readonly RegValueType DWordBigEndian = new(5);

    /// <summary><c>REG_LINK</c> (6): a symbolic link's target path, in UTF-16.</summary>
    public static readonly RegValueType Link = new(6);

    /// <summary><c>REG_MULTI_SZ</c> (7): NUL-terminated UTF-16 strings, ended by an empty string.</summary>
    public static readonly RegValueType MultiSz = new(7);

    /// <summary><c>REG_RESOURCE_LIST</c> (8): a device driver resource list.</summary>
    public static readonly RegValueType ResourceList = new(8);

    /// <summary><c>REG_FULL_RESOURCE_DESCRIPTOR</c> (9): a hardware resource descriptor.</summary>
    public static readonly RegValueType FullResourceDescriptor = new(9);

    /// <summary><c>REG_RESOURCE_REQUIREMENTS_LIST</c> (10): a device driver's resource requirements.</summary>
    public static readonly RegValueType ResourceRequirementsList = new(10);

    /// <summary><c>REG_QWORD</c> (11): a 64-bit little-endian number.</summary>
    public static readonly RegValueType QWord = new(11);

    /// <summary>
    /// The type's name, such as <c>REG_SZ</c>. A code outside the documented types is named by its
    /// value, such as <c>REG_0x0000002A</c>.
    /// </summary>
    public string Name => Code switch
    {
        0 => "REG_NONE",
        1 => "REG_SZ",
        2 => "REG_EXPAND_SZ",
        3 => "REG_BINARY",
        4 => "REG_DWORD",
        5 => "REG_DWORD_BIG_ENDIAN",
        6 => "REG_LINK",
        7 => "REG_MULTI_SZ",
        8 => "REG_RESOURCE_LIST",
        9 => "REG_FULL_RESOURCE_DESCRIPTOR",
        10 => "REG_RESOURCE_REQUIREMENTS_LIST",
        11 => "REG_QWORD",
        _ => string.Create(CultureInfo.InvariantCulture, $"REG_0x{Code:X8}"),
    };

    /// <summary>Whether the code is one of the documented types, 0 (<c>REG_NONE</c>) to 11 (<c>REG_QWORD</c>).</summary>
    public bool IsKnown => Code <= QWord.Code;
}
