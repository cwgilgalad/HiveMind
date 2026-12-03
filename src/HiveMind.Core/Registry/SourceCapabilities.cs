namespace HiveMind.Core.Registry;

/// <summary>What a registry source can do. The UI offers only what its source can do.</summary>
[Flags]
public enum SourceCapabilities
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>List keys and read values.</summary>
    Read = 1,

    /// <summary>Create, change and delete keys and values.</summary>
    Write = 2,

    /// <summary>Report changes made to a key.</summary>
    Watch = 4,

    /// <summary>Tell when a key was last written.</summary>
    LastWriteTime = 8,

    /// <summary>Read a key's security descriptor.</summary>
    Security = 16,

    /// <summary>Group changes in a transaction.</summary>
    Transactions = 32,
}
