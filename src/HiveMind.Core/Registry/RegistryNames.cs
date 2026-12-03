using System.Diagnostics.CodeAnalysis;

namespace HiveMind.Core.Registry;

/// <summary>
/// Registry name limits, root key names and the display form of names (spec section 7.3). Names are
/// kept exactly as the registry stores them, including NULs and leading or trailing spaces; only
/// <see cref="ForDisplay"/> changes them, and only for showing.
/// </summary>
public static class RegistryNames
{
    /// <summary>The longest key name the registry allows, in UTF-16 code units.</summary>
    public const int MaxKeyNameLength = 255;

    /// <summary>The longest value name the registry allows, in UTF-16 code units.</summary>
    public const int MaxValueNameLength = 16_383;

    /// <summary>The symbol shown in place of each NUL in a name: U+2400 SYMBOL FOR NULL.</summary>
    public const char NulSymbol = '\u2400';

    /// <summary>
    /// Returns <paramref name="name"/> with each NUL replaced by <see cref="NulSymbol"/>. Nothing else
    /// changes: spaces are not trimmed and no other character is replaced.
    /// </summary>
    public static string ForDisplay(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.Replace('\0', NulSymbol);
    }

    /// <summary>The full name of a root key, such as <c>HKEY_LOCAL_MACHINE</c>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="root"/> is not a defined root key.</exception>
    public static string RootFullName(RootKey root) => root switch
    {
        RootKey.ClassesRoot => "HKEY_CLASSES_ROOT",
        RootKey.CurrentUser => "HKEY_CURRENT_USER",
        RootKey.LocalMachine => "HKEY_LOCAL_MACHINE",
        RootKey.Users => "HKEY_USERS",
        RootKey.CurrentConfig => "HKEY_CURRENT_CONFIG",
        _ => throw new ArgumentOutOfRangeException(nameof(root), root, "Not a defined root key."),
    };

    /// <summary>The short name of a root key, such as <c>HKLM</c>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="root"/> is not a defined root key.</exception>
    public static string RootShortName(RootKey root) => root switch
    {
        RootKey.ClassesRoot => "HKCR",
        RootKey.CurrentUser => "HKCU",
        RootKey.LocalMachine => "HKLM",
        RootKey.Users => "HKU",
        RootKey.CurrentConfig => "HKCC",
        _ => throw new ArgumentOutOfRangeException(nameof(root), root, "Not a defined root key."),
    };

    /// <summary>
    /// Checks one key name: it must be non-empty, hold no backslash and be at most
    /// <see cref="MaxKeyNameLength"/> UTF-16 code units long. NULs and spaces are allowed.
    /// </summary>
    /// <param name="name">The key name to check.</param>
    /// <param name="reason">
    /// When the name is not valid, a short English diagnostic for logs and exceptions; otherwise
    /// <see langword="null"/>.
    /// </param>
    /// <returns><see langword="true"/> if the name is a valid key name.</returns>
    public static bool IsValidKeyName(string name, [NotNullWhen(false)] out string? reason)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (name.Length == 0)
        {
            reason = "The key name is empty.";
            return false;
        }

        if (name.Length > MaxKeyNameLength)
        {
            reason = "The key name is longer than 255 characters.";
            return false;
        }

        if (name.Contains('\\', StringComparison.Ordinal))
        {
            reason = "The key name contains a backslash.";
            return false;
        }

        reason = null;
        return true;
    }
}
