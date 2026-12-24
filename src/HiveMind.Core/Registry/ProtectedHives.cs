namespace HiveMind.Core.Registry;

/// <summary>
/// The SAM and SECURITY hives (SEC-06, spec section 8.4). HiveMind shows them locked and never reads
/// them, and every bulk feature leaves them out.
/// </summary>
public static class ProtectedHives
{
    private const char Separator = '\\';

    private static readonly string[] _hiveNames = ["SAM", "SECURITY"];

    // The same hives by their kernel names, such as \REGISTRY\MACHINE\SAM (R151).
    private static readonly string[] _nativeHivePaths = [.. _hiveNames.Select(name => @"\REGISTRY\MACHINE\" + name)];

    /// <summary>
    /// Whether <paramref name="path"/> is <c>HKLM\SAM</c>, <c>HKLM\SECURITY</c> or a key below either.
    /// Names are compared whole, ignoring case, so <c>HKLM\SAMPLE</c> is not protected.
    /// </summary>
    public static bool IsProtected(RegistryPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Root != RootKey.LocalMachine || path.IsRoot)
        {
            return false;
        }

        var hive = path.Segments[0];
        foreach (var name in _hiveNames)
        {
            if (string.Equals(hive, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the kernel name <paramref name="nativePath"/> is <c>\REGISTRY\MACHINE\SAM</c>,
    /// <c>\REGISTRY\MACHINE\SECURITY</c> or a key below either, such as a symbolic link's target
    /// (R151). Names are compared whole, ignoring case, so <c>\REGISTRY\MACHINE\SAMPLE</c> is not
    /// protected; a trailing backslash is ignored.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="nativePath"/> is null.</exception>
    public static bool IsProtectedNativePath(string nativePath)
    {
        ArgumentNullException.ThrowIfNull(nativePath);
        foreach (var hivePath in _nativeHivePaths)
        {
            if (IsSameOrBelowNativePath(nativePath, hivePath))
            {
                return true;
            }
        }

        return false;
    }

    // Whether two kernel names are the same key: whole names, ignoring case and a trailing
    // backslash (R151).
    internal static bool NativePathEquals(string x, string y) =>
        TrimSeparator(x).Equals(TrimSeparator(y), StringComparison.OrdinalIgnoreCase);

    // Whether the kernel name path is ancestor or a key below it: the same name, or that name
    // followed by a backslash and more, ignoring case and a trailing backslash (R151).
    internal static bool IsSameOrBelowNativePath(string path, string ancestor)
    {
        var trimmedPath = TrimSeparator(path);
        var trimmedAncestor = TrimSeparator(ancestor);
        return trimmedPath.StartsWith(trimmedAncestor, StringComparison.OrdinalIgnoreCase)
            && (trimmedPath.Length == trimmedAncestor.Length || trimmedPath[trimmedAncestor.Length] == Separator);
    }

    private static ReadOnlySpan<char> TrimSeparator(string path) =>
        path.EndsWith(Separator) ? path.AsSpan(0, path.Length - 1) : path.AsSpan();
}
