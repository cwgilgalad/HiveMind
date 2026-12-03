namespace HiveMind.Core.Registry;

/// <summary>What the current user may do with a key.</summary>
public enum KeyAccess
{
    /// <summary>The access could not be determined.</summary>
    Unknown,

    /// <summary>The user may read the key but not change it.</summary>
    ReadOnly,

    /// <summary>The user may read and change the key.</summary>
    ReadWrite,

    /// <summary>The user may not read the key.</summary>
    Denied,

    /// <summary>The key is in a protected hive that HiveMind never reads (SEC-06).</summary>
    Locked,
}
