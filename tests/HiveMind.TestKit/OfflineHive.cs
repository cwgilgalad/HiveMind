using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;

namespace HiveMind.TestKit;

/// <summary>
/// Writes a hive file whose keys carry chosen security descriptors, with the Offline Registry
/// Library (<c>offreg.dll</c>) that Windows keeps in System32. A loaded app hive refuses every
/// security change, so a test that needs a key with its own DACL builds the file first and loads it
/// with <see cref="TempHive.CreateFrom"/>. Test-only: <c>offreg.dll</c> is never shipped
/// (eng/licenses/forbidden-binaries.txt), and nothing here touches the live registry.
/// </summary>
public static unsafe partial class OfflineHive
{
    // OWNER_SECURITY_INFORMATION | DACL_SECURITY_INFORMATION
    private const uint OwnerAndDacl = 0x1 | 0x4;
    private const uint SavedFormatMajor = 10;
    private const uint SavedFormatMinor = 0;

    /// <summary>
    /// Writes a new hive file with the given root descriptor and one key per entry below the root.
    /// </summary>
    /// <param name="hivePath">The file to write. It must not exist yet.</param>
    /// <param name="rootSecurity">The root key's descriptor in SDDL, owner and DACL.</param>
    /// <param name="keys">Each key's name and descriptor in SDDL, or a null descriptor to inherit.</param>
    /// <exception cref="DllNotFoundException"><c>offreg.dll</c> is not on this machine.</exception>
    /// <exception cref="Win32Exception">The library refused a step.</exception>
    public static void Write(string hivePath, string rootSecurity, IReadOnlyList<(string Name, string? Security)> keys)
    {
        ArgumentNullException.ThrowIfNull(hivePath);
        ArgumentNullException.ThrowIfNull(rootSecurity);
        ArgumentNullException.ThrowIfNull(keys);

        Check(ORCreateHive(out var hive), "ORCreateHive");
        try
        {
            fixed (byte* descriptor = Binary(rootSecurity))
            {
                Check(ORSetKeySecurity(hive, OwnerAndDacl, descriptor), "ORSetKeySecurity");
            }

            foreach (var (name, security) in keys)
            {
                IntPtr key;
                fixed (byte* descriptor = security is null ? null : Binary(security))
                {
                    Check(ORCreateKey(hive, name, null, 0, descriptor, out key, out _), "ORCreateKey");
                }

                Check(ORCloseKey(key), "ORCloseKey");
            }

            Check(ORSaveHive(hive, hivePath, SavedFormatMajor, SavedFormatMinor), "ORSaveHive");
        }
        finally
        {
            _ = ORCloseHive(hive);
        }
    }

    private static byte[] Binary(string sddl)
    {
        var descriptor = new RawSecurityDescriptor(sddl);
        var bytes = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(bytes, 0);
        return bytes;
    }

    private static void Check(int error, string function)
    {
        if (error != 0)
        {
            throw new Win32Exception(error, $"{function} failed ({error}).");
        }
    }

    [LibraryImport("offreg.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int ORCreateHive(out IntPtr hive);

    [LibraryImport("offreg.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int ORCreateKey(
        IntPtr parent, string subKey, string? className, uint options, byte* securityDescriptor, out IntPtr key,
        out uint disposition);

    [LibraryImport("offreg.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int ORSetKeySecurity(IntPtr key, uint securityInformation, byte* securityDescriptor);

    [LibraryImport("offreg.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int ORSaveHive(IntPtr hive, string hivePath, uint osMajorVersion, uint osMinorVersion);

    [LibraryImport("offreg.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int ORCloseKey(IntPtr key);

    [LibraryImport("offreg.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int ORCloseHive(IntPtr hive);
}
