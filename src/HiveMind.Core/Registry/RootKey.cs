namespace HiveMind.Core.Registry;

/// <summary>The predefined root keys that HiveMind browses.</summary>
public enum RootKey
{
    /// <summary><c>HKEY_CLASSES_ROOT</c> (HKCR).</summary>
    ClassesRoot,

    /// <summary><c>HKEY_CURRENT_USER</c> (HKCU).</summary>
    CurrentUser,

    /// <summary><c>HKEY_LOCAL_MACHINE</c> (HKLM).</summary>
    LocalMachine,

    /// <summary><c>HKEY_USERS</c> (HKU).</summary>
    Users,

    /// <summary><c>HKEY_CURRENT_CONFIG</c> (HKCC).</summary>
    CurrentConfig,
}
