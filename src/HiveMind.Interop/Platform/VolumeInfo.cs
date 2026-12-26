using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Storage.FileSystem;

namespace HiveMind.Interop.Platform;

/// <summary>Reads facts about the volume that holds a file or folder.</summary>
public static unsafe class VolumeInfo
{
    // MAX_PATH + 1, the most GetVolumeInformationByHandleW writes.
    private const int MaxNameChars = 261;

    /// <summary>The file system of the volume that holds a path: <c>NTFS</c>, <c>ReFS</c>, <c>FAT32</c> and so on.</summary>
    /// <param name="path">An existing file or folder.</param>
    /// <exception cref="Win32Exception">The path could not be opened, or its volume could not be read.</exception>
    public static string GetFileSystemName(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        using var handle = Open(Path.GetFullPath(path), FILE_ACCESS_RIGHTS.FILE_READ_ATTRIBUTES, default);
        var name = new char[MaxNameChars];
        if (!PInvoke.GetVolumeInformationByHandle(handle, default, out _, out _, out _, name))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        return new string(name, 0, Array.IndexOf(name, '\0'));
    }

    /// <summary>
    /// Opens an existing file or folder for its attributes or security only, and lets others go on
    /// reading, writing and deleting it.
    /// </summary>
    /// <exception cref="Win32Exception">It could not be opened.</exception>
    internal static SafeFileHandle Open(string fullPath, FILE_ACCESS_RIGHTS access, FILE_FLAGS_AND_ATTRIBUTES flags)
    {
        var handle = PInvoke.CreateFile(
            ExtendedPath(fullPath),
            (uint)access,
            FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE,
            null,
            FILE_CREATION_DISPOSITION.OPEN_EXISTING,
            FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_BACKUP_SEMANTICS | flags,
            null);
        if (!handle.IsInvalid)
        {
            return handle;
        }

        var error = Marshal.GetLastPInvokeError();
        handle.Dispose();
        throw new Win32Exception(error);
    }

    /// <summary>
    /// The <c>\\?\</c> form of a full path, so that long names and names ending in a dot or a space
    /// reach Windows unchanged.
    /// </summary>
    internal static string ExtendedPath(string fullPath) =>
        fullPath.StartsWith(@"\\", StringComparison.Ordinal) ? fullPath : @"\\?\" + fullPath;
}
