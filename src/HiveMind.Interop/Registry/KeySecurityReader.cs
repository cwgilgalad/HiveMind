using System.Security.AccessControl;
using System.Security.Principal;
using HiveMind.Core.Registry;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;
using Windows.Win32.Security.Authorization;

namespace HiveMind.Interop.Registry;

/// <summary>
/// Reads a key's security descriptor and works out what this process may do with the key. The access
/// check runs in Authz against the process token, opened for query only: nothing is duplicated and
/// nothing impersonates.
/// </summary>
internal static unsafe class KeySecurityReader
{
    private const OBJECT_SECURITY_INFORMATION Parts =
        OBJECT_SECURITY_INFORMATION.OWNER_SECURITY_INFORMATION
        | OBJECT_SECURITY_INFORMATION.GROUP_SECURITY_INFORMATION
        | OBJECT_SECURITY_INFORMATION.DACL_SECURITY_INFORMATION
        | OBJECT_SECURITY_INFORMATION.LABEL_SECURITY_INFORMATION;

    private const int ErrorInsufficientBuffer = 122;

    // Asks Authz to report every right the token would be granted, rather than test for one set.
    private const uint EveryGrantedRight = 0x0200_0000;

    // KEY_READ, and the rights that change a key: read control plus set-value and create-subkey.
    private const uint ReadRights = 0x0002_0019;
    private const uint ChangeRights = 0x0002_0006;

    private const uint NoAuditResourceManager = 0x1;
    private const AceType MandatoryLabelAce = (AceType)0x11;

    /// <summary>Summarizes the security of an open key.</summary>
    /// <exception cref="RegistrySourceException">The descriptor could not be read.</exception>
    internal static KeySecuritySummary Read(RegistryPath path, SafeRegistryHandle key)
    {
        var descriptor = ReadDescriptor(path, key);
        var raw = new RawSecurityDescriptor(descriptor, 0);
        var dacl = raw.DiscretionaryAcl;
        var hasExplicit = false;
        if (dacl is not null)
        {
            foreach (GenericAce ace in dacl)
            {
                hasExplicit |= (ace.AceFlags & AceFlags.Inherited) == 0;
            }
        }

        return new KeySecuritySummary(
            raw.Owner?.Value ?? string.Empty,
            AccountName(raw.Owner),
            CurrentUserAccess(descriptor),
            dacl?.Count ?? 0,
            hasExplicit,
            (raw.ControlFlags & ControlFlags.DiscretionaryAclProtected) != 0,
            IntegrityLabel(raw.SystemAcl));
    }

    private static byte[] ReadDescriptor(RegistryPath path, SafeRegistryHandle key)
    {
        var buffer = Array.Empty<byte>();
        while (true)
        {
            var size = (uint)buffer.Length;
            WIN32_ERROR error;
            fixed (byte* data = buffer)
            {
                error = PInvoke.RegGetKeySecurity(key, Parts, new PSECURITY_DESCRIPTOR(data), ref size);
            }

            if (error == WIN32_ERROR.NO_ERROR && buffer.Length > 0)
            {
                return buffer;
            }

            if ((error != WIN32_ERROR.NO_ERROR && (int)error != ErrorInsufficientBuffer) || size <= buffer.Length)
            {
                throw LiveSource.Failure(path, (int)error, "RegGetKeySecurity could not read the key's security");
            }

            buffer = new byte[size];
        }
    }

    // The owner's account name, or null when Windows cannot look it up (a deleted or foreign account).
    internal static string? AccountName(SecurityIdentifier? sid)
    {
        if (sid is null)
        {
            return null;
        }

        try
        {
            return sid.Translate(typeof(NTAccount)).Value;
        }
        catch (SystemException)
        {
            // IdentityNotMappedException, or a lookup failure Windows reports as a SystemException.
            return null;
        }
    }

    private static KeyAccess CurrentUserAccess(byte[] descriptor)
    {
        using var process = PInvoke.GetCurrentProcess_SafeHandle();
        var opened = PInvoke.OpenProcessToken(process, TOKEN_ACCESS_MASK.TOKEN_QUERY, out var token);
        using (token)
        {
            if (!opened)
            {
                return KeyAccess.Unknown;
            }

            var started = PInvoke.AuthzInitializeResourceManager(
                NoAuditResourceManager, null, null, null, "HiveMind", out var manager);
            using (manager)
            {
                if (!started)
                {
                    return KeyAccess.Unknown;
                }

                var made = PInvoke.AuthzInitializeContextFromToken(
                    0, token, manager, null, default, null, out var context);
                using (context)
                {
                    return made ? Check(context, descriptor) : KeyAccess.Unknown;
                }
            }
        }
    }

    private static KeyAccess Check(AuthzFreeContextSafeHandle context, byte[] descriptor)
    {
        uint granted = 0;
        uint result = 0;
        var request = new AUTHZ_ACCESS_REQUEST { DesiredAccess = EveryGrantedRight };
        var reply = new AUTHZ_ACCESS_REPLY { ResultListLength = 1, GrantedAccessMask = &granted, Error = &result };
        BOOL checkedAccess;
        fixed (byte* data = descriptor)
        {
            checkedAccess = PInvoke.AuthzAccessCheck(
                0, context, in request, null, new PSECURITY_DESCRIPTOR(data), default, ref reply);
        }

        if (!checkedAccess)
        {
            return KeyAccess.Unknown;
        }

        if ((granted & ReadRights) != ReadRights)
        {
            return KeyAccess.Denied;
        }

        return (granted & ChangeRights) == ChangeRights ? KeyAccess.ReadWrite : KeyAccess.ReadOnly;
    }

    private static string? IntegrityLabel(RawAcl? sacl)
    {
        if (sacl is null)
        {
            return null;
        }

        foreach (GenericAce ace in sacl)
        {
            if (ace.AceType == MandatoryLabelAce && ace is CustomAce custom)
            {
                var opaque = custom.GetOpaque();
                if (opaque is null || opaque.Length < 4 + 8)
                {
                    continue;
                }

                var sid = new SecurityIdentifier(opaque, 4).Value;
                return sid switch
                {
                    "S-1-16-0" => "Untrusted",
                    "S-1-16-4096" => "Low",
                    "S-1-16-8192" => "Medium",
                    "S-1-16-8448" => "Medium Plus",
                    "S-1-16-12288" => "High",
                    "S-1-16-16384" => "System",
                    _ => sid,
                };
            }
        }

        return null;
    }
}
