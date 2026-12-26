namespace HiveMind.Core.Registry;

/// <summary>The form a pasted registry path was written in (NAV-04).</summary>
public enum PathSyntax
{
    /// <summary>A short root name, such as <c>HKLM\SOFTWARE</c>.</summary>
    Abbreviated,

    /// <summary>A full root name, such as <c>HKEY_LOCAL_MACHINE\SOFTWARE</c>.</summary>
    Full,

    /// <summary>
    /// regedit's address bar, such as <c>Computer\HKEY_LOCAL_MACHINE\SOFTWARE</c>, with the root's name
    /// in any language (<c>Ordinateur\HKEY_LOCAL_MACHINE\SOFTWARE</c>).
    /// </summary>
    RegeditAddress,

    /// <summary>A PowerShell drive, such as <c>HKLM:\SOFTWARE</c>.</summary>
    PowerShellDrive,

    /// <summary>A PowerShell provider path, such as <c>Registry::HKEY_LOCAL_MACHINE\SOFTWARE</c>.</summary>
    PowerShellProvider,

    /// <summary>A native path, such as <c>\REGISTRY\MACHINE\SOFTWARE</c>.</summary>
    Native,

    /// <summary>A <c>.reg</c> file header, such as <c>[HKEY_LOCAL_MACHINE\SOFTWARE]</c> or <c>[-HKEY_...]</c>.</summary>
    RegHeader,

    /// <summary>A <c>reg.exe</c> command line, such as <c>reg query HKLM\SOFTWARE /v Name</c>.</summary>
    RegExeCommand,

    /// <summary>A PowerShell command line, such as <c>Get-ItemProperty -Path HKLM:\SOFTWARE</c>.</summary>
    PowerShellCommand,
}
