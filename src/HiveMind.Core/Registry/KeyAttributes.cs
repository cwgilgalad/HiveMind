namespace HiveMind.Core.Registry;

/// <summary>
/// What kind of key a key is, as the key details show it (VIEW-04). The virtualization flags are the
/// fields of the native <c>KEY_VIRTUALIZATION_INFORMATION</c> (UAC registry virtualization).
/// </summary>
// Named as FileAttributes is: analyzer rule CA1711 refuses a type name that ends in Flags.
[Flags]
public enum KeyAttributes
{
    /// <summary>An ordinary key.</summary>
    None = 0,

    /// <summary>A volatile key: it lives in memory only and is gone after a restart.</summary>
    Volatile = 1,

    /// <summary>A symbolic link to another key.</summary>
    SymbolicLink = 2,

    /// <summary>The root key of a loaded hive.</summary>
    HiveRoot = 4,

    /// <summary>A key in the scope of UAC registry virtualization.</summary>
    VirtualizationCandidate = 8,

    /// <summary>A key with UAC registry virtualization turned on.</summary>
    VirtualizationEnabled = 16,

    /// <summary>A virtual key: one in the virtual store that stands in for a virtualized key.</summary>
    VirtualTarget = 32,

    /// <summary>A key on the virtual store path, where virtualized writes land.</summary>
    VirtualStore = 64,

    /// <summary>A key in the virtualization scope that has been virtualized at least once.</summary>
    VirtualSource = 128,
}
