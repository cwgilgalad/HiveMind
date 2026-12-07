using System.Buffers;
using System.Diagnostics;

namespace HiveMind.Core.Registry;

/// <summary>
/// Writes a registry path in the forms "Copy path as" offers (NAV-07). Key names are written exactly
/// as stored. A form that can't carry a name, or has no path for a root, is not offered, and
/// <see cref="CannotFormatReason"/> says why.
/// </summary>
public static class PathFormatter
{
    private const string NativeMachine = "\\REGISTRY\\MACHINE";
    private const string NativeUser = "\\REGISTRY\\USER";

    // HKCC is a link to the current hardware profile.
    private const string NativeCurrentConfig =
        NativeMachine + "\\SYSTEM\\CurrentControlSet\\Hardware Profiles\\Current";

    private const string ProviderPrefix = "Registry::";

    // A .reg header is one line; a reg.exe argument is also closed by a double quote.
    private static readonly SearchValues<char> _notInRegHeader = SearchValues.Create("\0\r\n");
    private static readonly SearchValues<char> _notInRegExe = SearchValues.Create("\0\r\n\"");

    /// <summary>Writes <paramref name="path"/> in <paramref name="format"/>.</summary>
    /// <param name="path">The key path to write.</param>
    /// <param name="format">The form to write it in.</param>
    /// <param name="currentUserSid">The current user's SID, which the native form of HKCU needs.</param>
    /// <returns>The path in the requested form.</returns>
    /// <exception cref="ArgumentException"><see cref="CanFormat"/> is false for these arguments.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="format"/> is not a defined format.</exception>
    public static string Format(RegistryPath path, PathFormat format, string? currentUserSid = null)
    {
        if (CannotFormatReason(path, format, currentUserSid) is { } reason)
        {
            throw new ArgumentException(reason, nameof(path));
        }

        return format switch
        {
            PathFormat.Abbreviated => Join(RegistryNames.RootShortName(path.Root), path),
            PathFormat.Full => path.ToString(),
            PathFormat.PowerShell => path.Root is RootKey.LocalMachine or RootKey.CurrentUser
                ? RegistryNames.RootShortName(path.Root) + ":\\" + string.Join('\\', path.Segments)
                : ProviderPrefix + path,
            PathFormat.Native => Join(NativeRoot(path.Root, currentUserSid), path),
            PathFormat.RegHeader => "[" + path + "]",
            PathFormat.RegExe => "\"" + Join(RegistryNames.RootShortName(path.Root), path) + "\"",
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Not a defined path format."),
        };
    }

    /// <summary>Whether <paramref name="path"/> can be written in <paramref name="format"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="format"/> is not a defined format.</exception>
    public static bool CanFormat(RegistryPath path, PathFormat format, string? currentUserSid = null) =>
        CannotFormatReason(path, format, currentUserSid) is null;

    /// <summary>
    /// Why <paramref name="path"/> can't be written in <paramref name="format"/>, as a short English
    /// diagnostic for logs and exceptions; <see langword="null"/> when it can.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="format"/> is not a defined format.</exception>
    public static string? CannotFormatReason(RegistryPath path, PathFormat format, string? currentUserSid = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        return format switch
        {
            PathFormat.Abbreviated or PathFormat.Full or PathFormat.PowerShell => null,
            PathFormat.Native when path.Root == RootKey.ClassesRoot =>
                "HKCR merges HKLM\\SOFTWARE\\Classes and the user's classes, so it has no single native path.",
            PathFormat.Native when path.Root == RootKey.CurrentUser && string.IsNullOrEmpty(currentUserSid) =>
                "The native path of HKCU needs the current user's SID.",
            PathFormat.Native => null,
            PathFormat.RegHeader when AnyNameContains(path, _notInRegHeader) =>
                "A .reg header can't hold a key name with a NUL or a line break.",
            PathFormat.RegHeader => null,
            PathFormat.RegExe when AnyNameContains(path, _notInRegExe) =>
                "A reg.exe argument can't hold a key name with a NUL, a line break or a double quote.",
            PathFormat.RegExe => null,
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Not a defined path format."),
        };
    }

    // CannotFormatReason keeps HKCR out, and HKCU out without a SID.
    private static string NativeRoot(RootKey root, string? currentUserSid) => root switch
    {
        RootKey.LocalMachine => NativeMachine,
        RootKey.CurrentUser => NativeUser + "\\" + currentUserSid,
        RootKey.Users => NativeUser,
        RootKey.CurrentConfig => NativeCurrentConfig,
        _ => throw new UnreachableException(),
    };

    private static string Join(string root, RegistryPath path) =>
        path.IsRoot ? root : root + "\\" + string.Join('\\', path.Segments);

    private static bool AnyNameContains(RegistryPath path, SearchValues<char> characters)
    {
        foreach (var name in path.Segments)
        {
            if (name.AsSpan().ContainsAny(characters))
            {
                return true;
            }
        }

        return false;
    }
}
