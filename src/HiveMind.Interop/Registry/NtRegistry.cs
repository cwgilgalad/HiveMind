using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace HiveMind.Interop.Registry;

/// <summary>
/// The ntdll registry calls that the Win32 functions can't stand in for (spec section 7.3): counted
/// names that may hold NULs, key flags, link targets and partial value reads. Every call here only
/// reads. The handles are closed with <c>RegCloseKey</c> through <see cref="SafeRegistryHandle"/>,
/// which closes a kernel key handle as <c>NtClose</c> would.
/// </summary>
internal static unsafe partial class NtRegistry
{
    /// <summary><c>KEY_READ</c>: query values, enumerate subkeys, notify and read the descriptor.</summary>
    internal const uint KeyRead = 0x0002_0019;

    internal const int StatusSuccess = 0;
    internal const int StatusBufferOverflow = unchecked((int)0x8000_0005);
    internal const int StatusNoMoreEntries = unchecked((int)0x8000_001A);
    internal const int StatusBufferTooSmall = unchecked((int)0xC000_0023);
    internal const int StatusObjectNameNotFound = unchecked((int)0xC000_0034);

    /// <summary>The size of <c>KEY_VALUE_PARTIAL_INFORMATION</c> before its data.</summary>
    internal const int PartialHeaderSize = 12;

    /// <summary><c>OBJ_CASE_INSENSITIVE</c>: names compare as the registry compares them.</summary>
    internal const uint ObjCaseInsensitive = 0x40;

    /// <summary><c>OBJ_OPENLINK</c>: open a symbolic link key itself rather than its target.</summary>
    internal const uint ObjOpenLink = 0x100;

    // A UNICODE_STRING counts bytes in a ushort, so it holds at most 32,767 UTF-16 code units.
    private const int MaxCountedChars = ushort.MaxValue / sizeof(char);

    /// <summary>The <c>KEY_INFORMATION_CLASS</c> values this source asks for.</summary>
    internal enum KeyInformationClass
    {
        Basic = 0,
        Full = 2,
        Name = 3,
        Flags = 5,
        Virtualization = 6,
    }

    /// <summary>The <c>KEY_VALUE_INFORMATION_CLASS</c> values this source asks for.</summary>
    internal enum KeyValueInformationClass
    {
        Basic = 0,
        Partial = 2,
    }

    /// <summary>
    /// Whether a status is <c>STATUS_BUFFER_OVERFLOW</c> or <c>STATUS_BUFFER_TOO_SMALL</c>: the
    /// buffer was too small, and the result length says how large it must be.
    /// </summary>
    internal static bool IsBufferStatus(int status) =>
        status is StatusBufferOverflow or StatusBufferTooSmall;

    /// <summary>The Win32 error code for an NTSTATUS, such as 2 for <c>STATUS_OBJECT_NAME_NOT_FOUND</c>.</summary>
    internal static int ToWin32Error(int status) => unchecked((int)RtlNtStatusToDosError(status));

    /// <summary>
    /// Opens one key below <paramref name="parent"/> with <c>NtOpenKeyEx</c> and <c>KEY_READ</c>. The
    /// name is passed as a counted string, so it may hold NULs.
    /// </summary>
    /// <returns>The NTSTATUS. On failure <paramref name="key"/> is an invalid handle.</returns>
    internal static int OpenKey(SafeRegistryHandle parent, string name, uint attributes, out SafeRegistryHandle key)
    {
        if (name.Length > MaxCountedChars)
        {
            key = new SafeRegistryHandle();
            return StatusObjectNameNotFound;
        }

        var addedRef = false;
        try
        {
            parent.DangerousAddRef(ref addedRef);
            fixed (char* chars = name)
            {
                var objectName = Counted(chars, name.Length);
                var attributesBlock = new ObjectAttributes
                {
                    Length = (uint)sizeof(ObjectAttributes),
                    RootDirectory = parent.DangerousGetHandle(),
                    ObjectName = &objectName,
                    Attributes = ObjCaseInsensitive | attributes,
                };
                return NtOpenKeyEx(out key, KeyRead, &attributesBlock, 0);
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

    /// <summary>
    /// Calls <c>NtQueryKey</c> and grows the buffer until the answer fits.
    /// </summary>
    /// <returns>The NTSTATUS. On success <paramref name="buffer"/> holds the answer.</returns>
    internal static int QueryKey(SafeRegistryHandle key, KeyInformationClass informationClass, ref byte[] buffer)
    {
        while (true)
        {
            int status;
            uint needed;
            fixed (byte* data = buffer)
            {
                status = NtQueryKey(key, informationClass, data, (uint)buffer.Length, out needed);
            }

            if (!IsBufferStatus(status) || needed <= buffer.Length)
            {
                return status;
            }

            buffer = new byte[needed];
        }
    }

    /// <summary>
    /// Calls <c>NtEnumerateKey</c> for one index and grows the buffer until the answer fits.
    /// </summary>
    /// <returns>The NTSTATUS, such as <see cref="StatusNoMoreEntries"/> past the last subkey.</returns>
    internal static int EnumerateKey(
        SafeRegistryHandle key, uint index, KeyInformationClass informationClass, ref byte[] buffer)
    {
        while (true)
        {
            int status;
            uint needed;
            fixed (byte* data = buffer)
            {
                status = NtEnumerateKey(key, index, informationClass, data, (uint)buffer.Length, out needed);
            }

            if (!IsBufferStatus(status) || needed <= buffer.Length)
            {
                return status;
            }

            buffer = new byte[needed];
        }
    }

    /// <summary>
    /// Calls <c>NtEnumerateValueKey</c> for one index and grows the buffer until the answer fits.
    /// </summary>
    /// <returns>The NTSTATUS, such as <see cref="StatusNoMoreEntries"/> past the last value.</returns>
    internal static int EnumerateValue(
        SafeRegistryHandle key, uint index, KeyValueInformationClass informationClass, ref byte[] buffer)
    {
        while (true)
        {
            int status;
            uint needed;
            fixed (byte* data = buffer)
            {
                status = NtEnumerateValueKey(key, index, informationClass, data, (uint)buffer.Length, out needed);
            }

            if (!IsBufferStatus(status) || needed <= buffer.Length)
            {
                return status;
            }

            buffer = new byte[needed];
        }
    }

    /// <summary>
    /// Calls <c>NtQueryValueKey</c> once with the buffer as given. The name is passed as a counted
    /// string, so it may hold NULs.
    /// </summary>
    /// <param name="key">The key that holds the value.</param>
    /// <param name="valueName">The value's name: the empty string for the default value.</param>
    /// <param name="informationClass">What to ask for.</param>
    /// <param name="buffer">Receives the answer, or as much of it as fits.</param>
    /// <param name="needed">The size the whole answer needs, in bytes.</param>
    /// <returns>The NTSTATUS: <see cref="StatusBufferOverflow"/> when only part of the data fit.</returns>
    internal static int QueryValue(
        SafeRegistryHandle key,
        string valueName,
        KeyValueInformationClass informationClass,
        Span<byte> buffer,
        out uint needed)
    {
        if (valueName.Length > MaxCountedChars)
        {
            needed = 0;
            return StatusObjectNameNotFound;
        }

        fixed (char* chars = valueName)
        fixed (byte* data = buffer)
        {
            var name = Counted(chars, valueName.Length);
            return NtQueryValueKey(key, &name, informationClass, data, (uint)buffer.Length, out needed);
        }
    }

    /// <summary>Reads a counted UTF-16 string out of an ntdll answer.</summary>
    internal static string ReadString(ReadOnlySpan<byte> answer, int offset, int byteLength) =>
        new(MemoryMarshal.Cast<byte, char>(answer.Slice(offset, byteLength)));

    /// <summary>Reads a little-endian <c>ULONG</c> out of an ntdll answer.</summary>
    internal static uint ReadUInt32(ReadOnlySpan<byte> answer, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(answer[offset..]);

    /// <summary>Reads a little-endian <c>LARGE_INTEGER</c> out of an ntdll answer.</summary>
    internal static long ReadInt64(ReadOnlySpan<byte> answer, int offset) =>
        BinaryPrimitives.ReadInt64LittleEndian(answer[offset..]);

    private static UnicodeString Counted(char* chars, int length) => new()
    {
        Length = (ushort)(length * sizeof(char)),
        MaximumLength = (ushort)(length * sizeof(char)),
        Buffer = chars,
    };

    [LibraryImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int NtOpenKeyEx(
        out SafeRegistryHandle keyHandle, uint desiredAccess, ObjectAttributes* objectAttributes, uint openOptions);

    [LibraryImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int NtQueryKey(
        SafeRegistryHandle keyHandle,
        KeyInformationClass keyInformationClass,
        byte* keyInformation,
        uint length,
        out uint resultLength);

    [LibraryImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int NtEnumerateKey(
        SafeRegistryHandle keyHandle,
        uint index,
        KeyInformationClass keyInformationClass,
        byte* keyInformation,
        uint length,
        out uint resultLength);

    [LibraryImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int NtEnumerateValueKey(
        SafeRegistryHandle keyHandle,
        uint index,
        KeyValueInformationClass keyValueInformationClass,
        byte* keyValueInformation,
        uint length,
        out uint resultLength);

    [LibraryImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int NtQueryValueKey(
        SafeRegistryHandle keyHandle,
        UnicodeString* valueName,
        KeyValueInformationClass keyValueInformationClass,
        byte* keyValueInformation,
        uint length,
        out uint resultLength);

    [LibraryImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint RtlNtStatusToDosError(int status);

    /// <summary><c>UNICODE_STRING</c>: a counted UTF-16 string, lengths in bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        internal ushort Length;
        internal ushort MaximumLength;
        internal char* Buffer;
    }

    /// <summary><c>OBJECT_ATTRIBUTES</c>: the name to open and the handle it is relative to.</summary>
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
