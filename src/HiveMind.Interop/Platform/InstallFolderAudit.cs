using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using HiveMind.Core.Platform;
using HiveMind.Interop.Registry;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;
using Windows.Win32.Storage.FileSystem;

namespace HiveMind.Interop.Platform;

/// <summary>Which rule a folder's permissions must pass (R118).</summary>
public enum AuditedFolder
{
    /// <summary>The install folder, and everything inside it.</summary>
    InstallFolder,

    /// <summary>A folder above the install folder.</summary>
    Ancestor,
}

/// <summary>
/// Checks that only Administrators, SYSTEM and TrustedInstaller can change HiveMind's own folder
/// (R84, R118): anyone else could swap the broker, or a DLL it loads, before it is elevated. It reads
/// attributes and security only, and never follows a link to audit it.
/// </summary>
public static unsafe class InstallFolderAudit
{
    private const string Everyone = "S-1-1-0";
    private const string CreatorOwner = "S-1-3-0";
    private const string NobodySid = "S-1-0-0";

    private const string ExtendedPrefix = @"\\?\";
    private const string ExtendedUncPrefix = @"\\?\UNC\";

    // Rights that let a trustee replace a folder or take it over: DELETE, FILE_DELETE_CHILD,
    // WRITE_DAC, WRITE_OWNER, GENERIC_ALL and GENERIC_WRITE.
    private const int ReplaceRights = 0x1_0000 | 0x40 | 0x4_0000 | 0x8_0000 | 0x1000_0000 | 0x4000_0000;

    // Those, and the rights that change what is inside: FILE_WRITE_DATA, FILE_APPEND_DATA,
    // FILE_WRITE_EA and FILE_WRITE_ATTRIBUTES.
    private const int ChangeRights = ReplaceRights | 0x2 | 0x4 | 0x10 | 0x100;

    // IsReparseTagNameSurrogate: the item stands for another one (a junction, mount point or
    // symbolic link). Compressed, deduplicated and cloud files don't set it.
    private const uint NameSurrogateTag = 0x2000_0000;

    // SYSTEM, Administrators and TrustedInstaller.
    private static readonly string[] _trusted =
    [
        "S-1-5-18",
        "S-1-5-32-544",
        "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464",
    ];

    /// <summary>
    /// Audits a folder, the folders above it and everything inside it, and stops at the first
    /// problem. Call it off the UI thread: it opens every file in the folder.
    /// </summary>
    /// <param name="directory">The folder to audit.</param>
    /// <returns>The verdict. A folder that can't be checked fails; it doesn't throw.</returns>
    /// <exception cref="ArgumentException"><paramref name="directory"/> is null or empty.</exception>
    public static InstallFolderVerdict Check(string directory)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);

        // A path that names a network share or a device is refused before anything is opened.
        if (directory.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return Fail(new FolderProblem(FolderProblem.NotLocal, [directory]), directory);
        }

        var finalPath = directory;
        var current = directory;
        try
        {
            if (directory.Contains('\0') || string.IsNullOrWhiteSpace(directory))
            {
                // Path.GetFullPath reports these as an ArgumentException.
                throw new Win32Exception((int)WIN32_ERROR.ERROR_INVALID_NAME);
            }

            var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            finalPath = current = fullPath;

            // Other spellings of a network or device path: //server/share, \??\UNC\ and NUL.
            if (!IsDrivePath(fullPath))
            {
                return Fail(new FolderProblem(FolderProblem.NotLocal, [fullPath]), fullPath);
            }

            var resolved = ResolveFinalPath(fullPath);
            if (resolved.StartsWith(ExtendedUncPrefix, StringComparison.OrdinalIgnoreCase))
            {
                finalPath = @"\\" + resolved[ExtendedUncPrefix.Length..];
                return Fail(new FolderProblem(FolderProblem.NotLocal, [fullPath]), finalPath);
            }

            finalPath = resolved.StartsWith(ExtendedPrefix, StringComparison.Ordinal)
                ? resolved[ExtendedPrefix.Length..]
                : resolved;
            var problem = FindLink(fullPath, ref current)
                ?? FindLink(finalPath, ref current)
                ?? FindFileSystemProblem(finalPath, ref current)
                ?? FindPermissionProblem(finalPath, ref current);
            return problem is null ? new InstallFolderVerdict(true, null, finalPath) : Fail(problem, finalPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            // .NET's messages repeat the path in the form it was listed with.
            var message = ex.Message.Replace(ExtendedPrefix, string.Empty, StringComparison.Ordinal);
            return Fail(new FolderProblem(FolderProblem.CantCheck, [current, message]), finalPath);
        }
    }

    /// <summary>Applies the permission rule (R118) to one security descriptor.</summary>
    /// <param name="sddl">The descriptor, as SDDL.</param>
    /// <param name="role">Which rule applies.</param>
    /// <returns>
    /// The SID of the first account that holds a right the rule forbids, or null when the
    /// permissions pass.
    /// </returns>
    public static string? DaclProblem(string sddl, AuditedFolder role) =>
        DaclProblem(new RawSecurityDescriptor(sddl), role);

    private static string? DaclProblem(RawSecurityDescriptor descriptor, AuditedFolder role)
    {
        if (descriptor.DiscretionaryAcl is not { } dacl)
        {
            // No DACL at all grants everyone everything.
            return Everyone;
        }

        var forbidden = role == AuditedFolder.InstallFolder ? ChangeRights : ReplaceRights;
        foreach (var entry in dacl)
        {
            if (AsAllowEntry(entry) is not { } ace)
            {
                continue;
            }

            // On the install folder an inherit-only entry counts, because it reaches the files
            // inside. CREATOR OWNER's reaches only whoever creates a file, which already takes a
            // right this rule forbids.
            var trustee = ace.SecurityIdentifier.Value;
            var inheritOnly = (ace.AceFlags & AceFlags.InheritOnly) != 0;
            if (inheritOnly && (role == AuditedFolder.Ancestor || trustee == CreatorOwner))
            {
                continue;
            }

            if ((ace.AccessMask & forbidden) != 0 && !_trusted.Contains(trustee))
            {
                return trustee;
            }
        }

        return null;
    }

    private static InstallFolderVerdict Fail(FolderProblem problem, string finalPath) => new(false, problem, finalPath);

    private static bool IsDrivePath(string path) =>
        path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\';

    private static FolderProblem? FindLink(string path, ref string current)
    {
        foreach (var component in FromRoot(path))
        {
            current = component;
            using var handle = OpenItem(component, FILE_ACCESS_RIGHTS.FILE_READ_ATTRIBUTES);
            if (IsLink(handle, ReadAttributes(handle)))
            {
                return new FolderProblem(FolderProblem.ReparsePoint, [component]);
            }
        }

        return null;
    }

    private static FolderProblem? FindFileSystemProblem(string finalPath, ref string current)
    {
        current = finalPath;
        return FileSystemProblems.Describe(VolumeInfo.GetFileSystemName(finalPath)) is { } key
            ? new FolderProblem(key, [])
            : null;
    }

    // From the volume root down, so that by the time an item is read, nobody untrusted can swap it.
    private static FolderProblem? FindPermissionProblem(string finalPath, ref string current)
    {
        var components = FromRoot(finalPath);
        foreach (var ancestor in components[..^1])
        {
            current = ancestor;
            if (AuditItem(ancestor, AuditedFolder.Ancestor, out _) is { } problem)
            {
                return problem;
            }
        }

        var items = new Stack<string>([finalPath]);
        while (items.TryPop(out var item))
        {
            current = item;
            if (AuditItem(item, AuditedFolder.InstallFolder, out var isDirectory) is { } problem)
            {
                return problem;
            }

            if (!isDirectory && item == finalPath)
            {
                throw new Win32Exception((int)WIN32_ERROR.ERROR_DIRECTORY);
            }

            if (isDirectory)
            {
                foreach (var child in Directory.GetFileSystemEntries(VolumeInfo.ExtendedPath(item)))
                {
                    items.Push(child[ExtendedPrefix.Length..]);
                }
            }
        }

        return null;
    }

    // The link, the permissions and the owner are read from one handle, so they describe one item.
    private static FolderProblem? AuditItem(string path, AuditedFolder role, out bool isDirectory)
    {
        using var handle = OpenItem(
            path, FILE_ACCESS_RIGHTS.READ_CONTROL | FILE_ACCESS_RIGHTS.FILE_READ_ATTRIBUTES);
        var attributes = ReadAttributes(handle);
        isDirectory = (attributes & FileAttributes.Directory) != 0;
        if (IsLink(handle, attributes))
        {
            return new FolderProblem(FolderProblem.ReparsePoint, [path]);
        }

        var descriptor = ReadSecurity(handle);
        if (DaclProblem(descriptor, role) is { } trustee)
        {
            return new FolderProblem(FolderProblem.OthersCanChange, [path, NameOf(trustee)]);
        }

        var owner = descriptor.Owner?.Value ?? NobodySid;
        return _trusted.Contains(owner) ? null : new FolderProblem(FolderProblem.Owner, [path, NameOf(owner)]);
    }

    // Every kind of allow entry counts, whatever its condition or object type says, because a folder
    // must not pass on an entry its rule can't judge.
    internal static KnownAce? AsAllowEntry(GenericAce entry) =>
        entry is KnownAce { AceType:
            AceType.AccessAllowed or AceType.AccessAllowedCallback or
            AceType.AccessAllowedObject or AceType.AccessAllowedCallbackObject or
            AceType.AccessAllowedCompound } ace
            ? ace
            : null;

    private static string NameOf(string sid) => KeySecurityReader.AccountName(new SecurityIdentifier(sid)) ?? sid;

    // C:\a\b gives C:\, C:\a and C:\a\b.
    private static string[] FromRoot(string path)
    {
        var components = new List<string>();
        for (var folder = path; folder is not null; folder = Path.GetDirectoryName(folder))
        {
            components.Insert(0, folder);
        }

        return [.. components];
    }

    // Opens the item itself, not what a link points to.
    internal static SafeFileHandle OpenItem(string path, FILE_ACCESS_RIGHTS access) =>
        VolumeInfo.Open(path, access, FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_OPEN_REPARSE_POINT);

    private static string ResolveFinalPath(string fullPath)
    {
        using var handle = VolumeInfo.Open(fullPath, FILE_ACCESS_RIGHTS.FILE_READ_ATTRIBUTES, default);
        var buffer = new char[512];
        while (true)
        {
            var length = (int)PInvoke.GetFinalPathNameByHandle(
                handle,
                buffer,
                GETFINALPATHNAMEBYHANDLE_FLAGS.FILE_NAME_NORMALIZED | GETFINALPATHNAMEBYHANDLE_FLAGS.VOLUME_NAME_DOS);
            if (length == 0)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            if (length < buffer.Length)
            {
                return new string(buffer, 0, length);
            }

            // Too small: length is the size needed, with the terminating null.
            buffer = new char[length + 1];
        }
    }

    internal static FileAttributes ReadAttributes(SafeFileHandle handle) =>
        (FileAttributes)ReadInfo<FILE_BASIC_INFO>(handle, FILE_INFO_BY_HANDLE_CLASS.FileBasicInfo).FileAttributes;

    // The tag is asked for only when there is one: FAT volumes refuse the question.
    internal static bool IsLink(SafeFileHandle handle, FileAttributes attributes) =>
        (attributes & FileAttributes.ReparsePoint) != 0
        && (ReadInfo<FILE_ATTRIBUTE_TAG_INFO>(handle, FILE_INFO_BY_HANDLE_CLASS.FileAttributeTagInfo).ReparseTag
            & NameSurrogateTag) != 0;

    private static T ReadInfo<T>(SafeFileHandle handle, FILE_INFO_BY_HANDLE_CLASS kind)
        where T : unmanaged
    {
        var info = default(T);
        if (!PInvoke.GetFileInformationByHandleEx(handle, kind, new Span<byte>(&info, sizeof(T))))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        return info;
    }

    internal static RawSecurityDescriptor ReadSecurity(SafeFileHandle handle)
    {
        const OBJECT_SECURITY_INFORMATION Parts =
            OBJECT_SECURITY_INFORMATION.OWNER_SECURITY_INFORMATION | OBJECT_SECURITY_INFORMATION.DACL_SECURITY_INFORMATION;
        var buffer = new byte[1024];
        while (true)
        {
            uint needed;
            fixed (byte* data = buffer)
            {
                if (PInvoke.GetKernelObjectSecurity(
                    handle, (uint)Parts, new PSECURITY_DESCRIPTOR(data), (uint)buffer.Length, out needed))
                {
                    return new RawSecurityDescriptor(buffer, 0);
                }
            }

            var error = Marshal.GetLastPInvokeError();
            if (error != (int)WIN32_ERROR.ERROR_INSUFFICIENT_BUFFER || needed <= buffer.Length)
            {
                throw new Win32Exception(error);
            }

            buffer = new byte[needed];
        }
    }
}
