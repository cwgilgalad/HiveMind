using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace HiveMind.TestKit;

/// <summary>
/// Test-only <c>ntdll</c> wrappers that make what the Win32 functions can't: keys and values whose
/// names hold NULs, keys with a class name or the volatile option, and symbolic links. They pass
/// every name as a counted string, so a NUL survives. Use them only inside a <see cref="TempHive"/>:
/// they write, and the product's own code never declares these functions.
/// </summary>
public static unsafe partial class NulNames
{
    /// <summary>The <c>REG_LINK</c> value type: a symbolic link's target, a kernel path in UTF-16.</summary>
    public const uint RegLink = 6;

    private const uint AllKeyRights = 0x000F_003F;
    private const uint CaseInsensitive = 0x40;
    private const uint VolatileOption = 0x1;
    private const uint CreateLinkOption = 0x2;
    private const int KeyNameInformation = 3;
    private const string LinkValueName = "SymbolicLinkValue";

    /// <summary>
    /// Creates a key, or opens it if it exists, below <paramref name="parent"/> with <c>NtCreateKey</c>.
    /// </summary>
    /// <param name="parent">An open key in a <see cref="TempHive"/>.</param>
    /// <param name="name">The new key's name. It may hold NULs.</param>
    /// <param name="className">The key's class name, or null for none.</param>
    /// <param name="isVolatile">Whether to create the key with <c>REG_OPTION_VOLATILE</c>.</param>
    /// <returns>A writable handle to the key. The caller disposes it.</returns>
    /// <exception cref="Win32Exception">The key could not be created.</exception>
    public static SafeRegistryHandle CreateKey(
        SafeRegistryHandle parent, string name, string? className = null, bool isVolatile = false)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(name);
        var status = Create(parent, name, className, isVolatile ? VolatileOption : 0, out var key);
        if (status != 0)
        {
            key.Dispose();
            throw Failure(status, $"NtCreateKey could not create '{Printable(name)}'");
        }

        return key;
    }

    /// <summary>Sets a value with <c>NtSetValueKey</c>, so its name may hold NULs.</summary>
    /// <param name="key">A writable key from <see cref="CreateKey"/> or <see cref="TempHive.Root"/>.</param>
    /// <param name="name">The value's name. It may hold NULs.</param>
    /// <param name="type">The value's type code, such as 3 for <c>REG_BINARY</c>.</param>
    /// <param name="data">The value's bytes.</param>
    /// <exception cref="Win32Exception">The value could not be set.</exception>
    public static void SetValue(SafeRegistryHandle key, string name, uint type, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(data);
        var status = Set(key, name, type, data);
        if (status != 0)
        {
            throw Failure(status, $"NtSetValueKey could not set '{Printable(name)}'");
        }
    }

    /// <summary>
    /// Tries to create a symbolic link key that points at <paramref name="targetNtPath"/>.
    /// </summary>
    /// <param name="parent">An open key in a <see cref="TempHive"/>.</param>
    /// <param name="name">The link's name.</param>
    /// <param name="targetNtPath">The target's kernel path, such as one <see cref="GetNtPath"/> returns.</param>
    /// <returns>A handle to the link key itself, or null when Windows refused the link.</returns>
    public static SafeRegistryHandle? TryCreateLink(SafeRegistryHandle parent, string name, string targetNtPath)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(targetNtPath);
        if (Create(parent, name, null, CreateLinkOption, out var link) != 0)
        {
            link.Dispose();
            return null;
        }

        if (Set(link, LinkValueName, RegLink, MemoryMarshal.AsBytes(targetNtPath.AsSpan()).ToArray()) != 0)
        {
            link.Dispose();
            return null;
        }

        return link;
    }

    /// <summary>Returns a key's full kernel path, such as <c>\REGISTRY\A\{...}\target</c>.</summary>
    /// <param name="key">An open key.</param>
    /// <returns>The path <c>NtQueryKey</c> reports for the key.</returns>
    /// <exception cref="Win32Exception">The path could not be read.</exception>
    public static string GetNtPath(SafeRegistryHandle key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var buffer = new byte[1024];
        while (true)
        {
            int status;
            uint needed;
            fixed (byte* data = buffer)
            {
                status = NtQueryKey(key, KeyNameInformation, data, (uint)buffer.Length, out needed);
            }

            if (status == 0)
            {
                var length = BitConverter.ToInt32(buffer, 0);
                return new string(MemoryMarshal.Cast<byte, char>(buffer.AsSpan(4, length)));
            }

            if (needed <= buffer.Length)
            {
                throw Failure(status, "NtQueryKey could not read the key's name");
            }

            buffer = new byte[needed];
        }
    }

    private static int Create(
        SafeRegistryHandle parent, string name, string? className, uint options, out SafeRegistryHandle key)
    {
        var addedRef = false;
        try
        {
            parent.DangerousAddRef(ref addedRef);
            fixed (char* nameChars = name)
            fixed (char* classChars = className)
            {
                var objectName = Counted(nameChars, name.Length);
                var classString = Counted(classChars, className?.Length ?? 0);
                var attributes = new ObjectAttributes
                {
                    Length = (uint)sizeof(ObjectAttributes),
                    RootDirectory = parent.DangerousGetHandle(),
                    ObjectName = &objectName,
                    Attributes = CaseInsensitive,
                };
                var classPointer = className is null ? null : &classString;
                var status = NtCreateKey(out var created, AllKeyRights, &attributes, 0, classPointer, options, out _);
                key = created;
                return status;
            }
        }
        finally
        {
            if (addedRef)
            {
                parent.DangerousRelease();
            }
        }
    }

    private static int Set(SafeRegistryHandle key, string name, uint type, byte[] data)
    {
        fixed (char* nameChars = name)
        fixed (byte* bytes = data)
        {
            var valueName = Counted(nameChars, name.Length);
            return NtSetValueKey(key, &valueName, 0, type, bytes, (uint)data.Length);
        }
    }

    private static UnicodeString Counted(char* chars, int length) => new()
    {
        Length = (ushort)(length * sizeof(char)),
        MaximumLength = (ushort)(length * sizeof(char)),
        Buffer = chars,
    };

    private static Win32Exception Failure(int status, string what)
    {
        var error = (int)RtlNtStatusToDosError(status);
        return new Win32Exception(error, $"{what} (NTSTATUS 0x{status:X8}).");
    }

    private static string Printable(string name) => name.Replace('\0', '\u2400');

    [LibraryImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int NtCreateKey(
        out SafeRegistryHandle keyHandle, uint desiredAccess, ObjectAttributes* objectAttributes, uint titleIndex,
        UnicodeString* className, uint createOptions, out uint disposition);

    [LibraryImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int NtSetValueKey(
        SafeRegistryHandle keyHandle, UnicodeString* valueName, uint titleIndex, uint type, byte* data, uint dataSize);

    [LibraryImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int NtQueryKey(
        SafeRegistryHandle keyHandle,
        int keyInformationClass,
        byte* keyInformation,
        uint length,
        out uint resultLength);

    [LibraryImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint RtlNtStatusToDosError(int status);

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        internal ushort Length;
        internal ushort MaximumLength;
        internal char* Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ObjectAttributes
    {
        internal uint Length;
        internal IntPtr RootDirectory;
        internal UnicodeString* ObjectName;
        internal uint Attributes;
        internal void* SecurityDescriptor;
        internal void* SecurityQualityOfService;
    }
}
