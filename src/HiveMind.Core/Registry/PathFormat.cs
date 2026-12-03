namespace HiveMind.Core.Registry;

/// <summary>The forms "Copy path as" offers (NAV-07).</summary>
public enum PathFormat
{
    /// <summary>A short root name, such as <c>HKLM\SOFTWARE</c>.</summary>
    Abbreviated,

    /// <summary>A full root name, such as <c>HKEY_LOCAL_MACHINE\SOFTWARE</c>.</summary>
    Full,

    /// <summary>
    /// A PowerShell path: the drive for HKLM and HKCU, such as <c>HKLM:\SOFTWARE</c>, and the provider
    /// path for the other roots, such as <c>Registry::HKEY_USERS\.DEFAULT</c>.
    /// </summary>
    PowerShell,

    /// <summary>A native path, such as <c>\REGISTRY\MACHINE\SOFTWARE</c>.</summary>
    Native,

    /// <summary>A <c>.reg</c> file header, such as <c>[HKEY_LOCAL_MACHINE\SOFTWARE]</c>.</summary>
    RegHeader,

    /// <summary>A quoted <c>reg.exe</c> argument, such as <c>"HKLM\SOFTWARE"</c>.</summary>
    RegExe,
}
