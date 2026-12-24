using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace HiveMind.TestKit;

/// <summary>Makes junctions for tests that need a link on a path. No administrator rights are needed.</summary>
public static partial class Junctions
{
    private const uint GenericWrite = 0x4000_0000;
    private const uint OpenExisting = 3;
    private const uint OpenReparsePoint = 0x0020_0000;
    private const uint BackupSemantics = 0x0200_0000;
    private const uint FsctlSetReparsePoint = 0x0009_00A4;
    private const uint MountPointTag = 0xA000_0003;

    /// <summary>
    /// Creates a folder and makes it a junction to another one. Delete it with
    /// <see cref="Directory.Delete(string)"/>, which removes the link and leaves the target alone.
    /// </summary>
    /// <param name="junction">The folder to create.</param>
    /// <param name="target">The existing folder it leads to.</param>
    /// <exception cref="Win32Exception">The junction could not be made.</exception>
    public static void Create(string junction, string target)
    {
        var data = MountPoint(Path.GetFullPath(target));
        Directory.CreateDirectory(junction);
        using var handle = CreateFile(
            junction,
            GenericWrite,
            FileShare.ReadWrite | FileShare.Delete,
            IntPtr.Zero,
            OpenExisting,
            OpenReparsePoint | BackupSemantics,
            IntPtr.Zero);
        if (handle.IsInvalid)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "The junction's folder could not be opened.");
        }

        if (!DeviceIoControl(
            handle, FsctlSetReparsePoint, data, data.Length, IntPtr.Zero, 0, out _, IntPtr.Zero))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "FSCTL_SET_REPARSE_POINT failed.");
        }
    }

    // A REPARSE_DATA_BUFFER for a mount point: the tag, the length of what follows the 8-byte header,
    // the offsets and lengths of two names, then the names, each with its terminating null.
    private static byte[] MountPoint(string target)
    {
        const int HeaderBytes = 8;
        const int NamesAt = HeaderBytes + 8;
        var substitute = Encoding.Unicode.GetBytes(@"\??\" + target);
        var print = Encoding.Unicode.GetBytes(target);
        var printAt = substitute.Length + 2;
        var data = new byte[NamesAt + printAt + print.Length + 2];

        BinaryPrimitives.WriteUInt32LittleEndian(data, MountPointTag);
        WriteUInt16(data, 4, data.Length - HeaderBytes);
        WriteUInt16(data, 8, 0);
        WriteUInt16(data, 10, substitute.Length);
        WriteUInt16(data, 12, printAt);
        WriteUInt16(data, 14, print.Length);
        substitute.CopyTo(data, NamesAt);
        print.CopyTo(data, NamesAt + printAt);
        return data;
    }

    private static void WriteUInt16(byte[] data, int offset, int value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset), checked((ushort)value));

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial SafeFileHandle CreateFile(
        string fileName, uint desiredAccess, FileShare shareMode, IntPtr securityAttributes, uint creationDisposition,
        uint flagsAndAttributes, IntPtr templateFile);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(
        SafeFileHandle device, uint controlCode, byte[] input, int inputSize, IntPtr output, int outputSize,
        out int bytesReturned, IntPtr overlapped);
}
