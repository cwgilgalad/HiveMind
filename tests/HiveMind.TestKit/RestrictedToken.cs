using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace HiveMind.TestKit;

/// <summary>
/// A copy of this process's token with fewer rights, for tests that need an access check to fail.
/// Nothing is elevated and no privilege is needed: the copy only loses what the original holds.
/// </summary>
public static unsafe partial class RestrictedToken
{
    private const uint TokenDuplicate = 0x2;
    private const uint TokenImpersonate = 0x4;
    private const uint TokenQuery = 0x8;

    /// <summary>
    /// Returns a copy of this process's token in which Everyone is deny-only, so an ACE that grants
    /// Everyone access no longer applies. Pass it to <see cref="WindowsIdentity.RunImpersonated{T}"/>.
    /// </summary>
    /// <returns>The restricted token. The caller disposes it.</returns>
    /// <exception cref="Win32Exception">The token could not be opened or copied.</exception>
    public static SafeAccessTokenHandle WithoutEveryone()
    {
        if (!OpenProcessToken(GetCurrentProcess(), TokenDuplicate | TokenImpersonate | TokenQuery, out var opened))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "OpenProcessToken failed.");
        }

        using var process = new SafeAccessTokenHandle(opened);
        var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
        var sid = new byte[everyone.BinaryLength];
        everyone.GetBinaryForm(sid, 0);
        fixed (byte* sidBytes = sid)
        {
            var disable = new SidAndAttributes { Sid = (IntPtr)sidBytes, Attributes = 0 };
            if (!CreateRestrictedToken(process, 0, 1, &disable, 0, IntPtr.Zero, 0, IntPtr.Zero, out var restricted))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "CreateRestrictedToken failed.");
            }

            return new SafeAccessTokenHandle(restricted);
        }
    }

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr GetCurrentProcess();

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateRestrictedToken(
        SafeAccessTokenHandle existingTokenHandle, uint flags, uint disableSidCount, SidAndAttributes* sidsToDisable,
        uint deletePrivilegeCount, IntPtr privilegesToDelete, uint restrictedSidCount, IntPtr sidsToRestrict,
        out IntPtr newTokenHandle);

    [StructLayout(LayoutKind.Sequential)]
    private struct SidAndAttributes
    {
        internal IntPtr Sid;
        internal uint Attributes;
    }
}
