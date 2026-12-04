namespace HiveMind.Core.Registry;

/// <summary>How the WOW64 registry redirector treats a key (NAV-08).</summary>
public enum Wow64Status
{
    /// <summary>WOW64 leaves the key and everything below it alone: both views show the same key.</summary>
    NotAffected,

    /// <summary>The 32-bit view shows a different key, below a <c>WOW6432Node</c> key.</summary>
    Redirected,

    /// <summary>A key in or beside a redirected area that both views share.</summary>
    Shared,

    /// <summary>
    /// A <c>WOW6432Node</c> key or a key below one: where the 32-bit view's redirected keys are stored.
    /// </summary>
    Wow64Node,
}

/// <summary>
/// Classifies keys by how the WOW64 registry redirector treats them on Windows 7, Windows Server
/// 2008 R2 and later (NAV-08, spec section 7.3), so the tree can mark redirected and shared keys.
/// The tables follow Microsoft's page "Registry Keys Affected by WOW64"
/// (https://learn.microsoft.com/windows/win32/winprog64/shared-registry-keys). Names are compared
/// whole, ignoring case.
/// </summary>
public static class Wow64Keys
{
    private const string Wow64NodeName = "WOW6432Node";
    private const string SoftwareName = "SOFTWARE";
    private const string ClassesName = "Classes";
    private const string UserClassesSuffix = "_Classes";

    // HKCR is a merged view of HKLM\SOFTWARE\Classes and HKCU\Software\Classes. Below HKCR, either
    // half, or a user's classes seen through HKU, these keys and their subkeys are redirected, and
    // everything else is shared.
    private static readonly string[] _redirectedClasses =
        ["CLSID", "DirectShow", "Interface", "Media Type", "MediaFoundation"];

    // Below HKLM\SOFTWARE everything is redirected except these keys and their subkeys, which are
    // shared. Each path is relative to HKLM\SOFTWARE; Classes is classified above. The page prints the
    // MSInfo key as "Microsoft\SOFTWARE\Microsoft\Shared Tools\MSInfo", which names no real key; the
    // key it means is listed here.
    private static readonly string[][] _sharedBelowSoftware = Split(
    [
        @"Clients",
        @"Microsoft\COM3",
        @"Microsoft\Cryptography\Calais\Current",
        @"Microsoft\Cryptography\Calais\Readers",
        @"Microsoft\Cryptography\Services",
        @"Microsoft\CTF\SystemShared",
        @"Microsoft\CTF\TIP",
        @"Microsoft\DFS",
        @"Microsoft\Driver Signing",
        @"Microsoft\EnterpriseCertificates",
        @"Microsoft\EventSystem",
        @"Microsoft\MSMQ",
        @"Microsoft\Non-Driver Signing",
        @"Microsoft\Notepad\DefaultFonts",
        @"Microsoft\OLE",
        @"Microsoft\RAS",
        @"Microsoft\RPC",
        @"Microsoft\Shared Tools\MSInfo",
        @"Microsoft\SystemCertificates",
        @"Microsoft\TermServLicensing",
        @"Microsoft\TransactionServer",
        @"Microsoft\Windows\CurrentVersion\App Paths",
        @"Microsoft\Windows\CurrentVersion\Control Panel\Cursors\Schemes",
        @"Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers",
        @"Microsoft\Windows\CurrentVersion\Explorer\DriveIcons",
        @"Microsoft\Windows\CurrentVersion\Explorer\KindMap",
        @"Microsoft\Windows\CurrentVersion\Group Policy",
        @"Microsoft\Windows\CurrentVersion\Policies",
        @"Microsoft\Windows\CurrentVersion\PreviewHandlers",
        @"Microsoft\Windows\CurrentVersion\Setup",
        @"Microsoft\Windows\CurrentVersion\Telephony\Locations",
        @"Microsoft\Windows NT\CurrentVersion\Console",
        @"Microsoft\Windows NT\CurrentVersion\FontDpi",
        @"Microsoft\Windows NT\CurrentVersion\FontLink",
        @"Microsoft\Windows NT\CurrentVersion\FontMapper",
        @"Microsoft\Windows NT\CurrentVersion\Fonts",
        @"Microsoft\Windows NT\CurrentVersion\FontSubstitutes",
        @"Microsoft\Windows NT\CurrentVersion\Gre_Initialize",
        @"Microsoft\Windows NT\CurrentVersion\Image File Execution Options",
        @"Microsoft\Windows NT\CurrentVersion\Language Pack",
        @"Microsoft\Windows NT\CurrentVersion\NetworkCards",
        @"Microsoft\Windows NT\CurrentVersion\Perflib",
        @"Microsoft\Windows NT\CurrentVersion\Ports",
        @"Microsoft\Windows NT\CurrentVersion\Print",
        @"Microsoft\Windows NT\CurrentVersion\ProfileList",
        @"Microsoft\Windows NT\CurrentVersion\Time Zones",
        @"Policies",
        @"RegisteredApplications",
    ]);

    /// <summary>
    /// Classifies <paramref name="path"/>:
    /// <list type="bullet">
    /// <item>a path with a <c>WOW6432Node</c> key name, under any root, is <see cref="Wow64Status.Wow64Node"/>;</item>
    /// <item>below HKCR, <c>HKLM\SOFTWARE\Classes</c>, <c>HKCU\Software\Classes</c>, or a user's
    /// classes below HKU (<c>HKU\&lt;SID&gt;\Software\Classes</c> and <c>HKU\&lt;SID&gt;_Classes</c>),
    /// <c>CLSID</c>, <c>DirectShow</c>, <c>Interface</c>, <c>Media Type</c>, <c>MediaFoundation</c>
    /// and their subkeys are <see cref="Wow64Status.Redirected"/>, and everything else, the classes
    /// keys themselves included, is <see cref="Wow64Status.Shared"/>;</item>
    /// <item>below <c>HKLM\SOFTWARE</c>, the keys Microsoft lists as shared and their subkeys are
    /// <see cref="Wow64Status.Shared"/>, and everything else is <see cref="Wow64Status.Redirected"/>;</item>
    /// <item>the <c>HKLM\SOFTWARE</c> key itself and everything else is <see cref="Wow64Status.NotAffected"/>.</item>
    /// </list>
    /// </summary>
    public static Wow64Status Classify(RegistryPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var names = path.Segments;
        foreach (var name in names)
        {
            if (Is(name, Wow64NodeName))
            {
                return Wow64Status.Wow64Node;
            }
        }

        var classesStart = ClassesStart(path);
        if (classesStart >= 0)
        {
            return names.Count > classesStart && IsAnyOf(names[classesStart], _redirectedClasses)
                ? Wow64Status.Redirected
                : Wow64Status.Shared;
        }

        if (path.Root == RootKey.LocalMachine && names.Count > 1 && Is(names[0], SoftwareName))
        {
            return IsSharedBelowSoftware(names) ? Wow64Status.Shared : Wow64Status.Redirected;
        }

        return Wow64Status.NotAffected;
    }

    // Where the names below a classes root start: 0 under HKCR, 2 under HKLM\SOFTWARE\Classes or
    // HKCU\Software\Classes, 1 under HKU\<SID>_Classes (the hive HKCU\Software\Classes shows), 3
    // under HKU\<SID>\Software\Classes, and -1 when the path is in none of them.
    private static int ClassesStart(RegistryPath path) => path.Root switch
    {
        RootKey.ClassesRoot => 0,
        RootKey.LocalMachine or RootKey.CurrentUser
            when path.Depth >= 2 && Is(path.Segments[0], SoftwareName) && Is(path.Segments[1], ClassesName) => 2,
        RootKey.Users when path.Depth >= 1
            && path.Segments[0].EndsWith(UserClassesSuffix, StringComparison.OrdinalIgnoreCase) => 1,
        RootKey.Users
            when path.Depth >= 3 && Is(path.Segments[1], SoftwareName) && Is(path.Segments[2], ClassesName) => 3,
        _ => -1,
    };

    // names[0] is SOFTWARE; each shared path is compared with the names after it.
    private static bool IsSharedBelowSoftware(IReadOnlyList<string> names)
    {
        foreach (var shared in _sharedBelowSoftware)
        {
            if (names.Count - 1 < shared.Length)
            {
                continue;
            }

            var match = true;
            for (var i = 0; i < shared.Length && match; i++)
            {
                match = Is(names[i + 1], shared[i]);
            }

            if (match)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsAnyOf(string name, string[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (Is(name, candidate))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Is(string name, string expected) =>
        string.Equals(name, expected, StringComparison.OrdinalIgnoreCase);

    private static string[][] Split(string[] paths) =>
        Array.ConvertAll(paths, p => p.Split('\\'));
}
