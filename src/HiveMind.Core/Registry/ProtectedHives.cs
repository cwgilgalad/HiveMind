namespace HiveMind.Core.Registry;

/// <summary>
/// The SAM and SECURITY hives (SEC-06, spec section 8.4). HiveMind shows them locked and never reads
/// them, and every bulk feature leaves them out.
/// </summary>
public static class ProtectedHives
{
    private static readonly string[] _hiveNames = ["SAM", "SECURITY"];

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
}
