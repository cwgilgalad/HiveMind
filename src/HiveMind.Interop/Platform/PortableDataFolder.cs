using System.ComponentModel;
using System.Security.AccessControl;
using System.Security.Principal;
using HiveMind.Core.Platform;
using HiveMind.Core.Storage;
using Microsoft.Win32.SafeHandles;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;

namespace HiveMind.Interop.Platform;

/// <summary>
/// Locks a user's portable data folder to that user (R155, R166). A copy unzipped under a folder at
/// a drive's root inherits permissions that let other accounts read the user's files, replace them or
/// plant a link in their place.
/// </summary>
public static class PortableDataFolder
{
    private const string LocalSystem = "S-1-5-18";
    private const string Administrators = "S-1-5-32-544";

    /// <summary>
    /// Creates the folder if it is missing, and lets only the user, SYSTEM and Administrators into it.
    /// On a volume that keeps no permissions, such as FAT, it only creates the folder. It never
    /// changes the parent's permissions, never takes ownership and never follows a link.
    /// </summary>
    /// <param name="folder">The user's own folder, <c>HiveMind-data\&lt;user SID&gt;</c> next to the exe.</param>
    /// <param name="userSid">The user's SID in string form.</param>
    /// <returns>
    /// <see cref="DataRootFallback.None"/> when the folder can hold the user's files, or why it can't.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// An argument is null or empty, <paramref name="folder"/> has no parent, or
    /// <paramref name="userSid"/> isn't a SID.
    /// </exception>
    public static DataRootFallback Secure(string folder, string userSid)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        ArgumentException.ThrowIfNullOrEmpty(userSid);
        var user = new SecurityIdentifier(userSid);
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var parent = Path.GetDirectoryName(path)
            ?? throw new ArgumentException("The folder has no parent.", nameof(folder));
        string[] trusted = [user.Value, LocalSystem, Administrators];
        try
        {
            // The parent first: opening the folder would go through a link there.
            if (IsLink(parent) || IsLink(path))
            {
                return DataRootFallback.PortableFolderNotProtected;
            }

            // Every user of the copy shares the parent, so it keeps the permissions it inherits.
            if (!TryCreate(() => Directory.CreateDirectory(parent)))
            {
                return DataRootFallback.PortableFolderNotWritable;
            }

            if (FileSystemProblems.Describe(VolumeInfo.GetFileSystemName(parent)) is not null)
            {
                return TryCreate(() => Directory.CreateDirectory(path))
                    ? DataRootFallback.None
                    : DataRootFallback.PortableFolderNotWritable;
            }

            // A missing folder gets its DACL as it is created. One that exists is left as it is.
            var security = LockedTo(trusted);
            if (!TryCreate(() => new DirectoryInfo(path).Create(security)))
            {
                return DataRootFallback.PortableFolderNotWritable;
            }

            // Checked before the lock, because setting a DACL also changes what is inside and must not
            // reach through a planted link. Checked again after it, because until then others could
            // still plant one, or create the folder first.
            return HoldsOnlyTrustedItems(path, trusted, locked: false)
                && TryLock(path, security)
                && HoldsOnlyTrustedItems(path, trusted, locked: true)
                    ? DataRootFallback.None
                    : DataRootFallback.PortableFolderNotProtected;
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            return DataRootFallback.PortableFolderNotProtected;
        }
    }

    private static bool IsFileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or Win32Exception;

    private static bool TryCreate(Action create)
    {
        try
        {
            create();
            return true;
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            return false;
        }
    }

    private static DirectorySecurity LockedTo(string[] trusted)
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var sid in trusted)
        {
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(sid),
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
        }

        return security;
    }

    private static bool TryLock(string path, DirectorySecurity security)
    {
        try
        {
            new DirectoryInfo(path).SetAccessControl(security);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            // .NET's answers to an error code it has no exception for, and to a volume without security.
            return false;
        }
    }

    private static bool IsLink(string path)
    {
        using var handle = OpenUnlessMissing(path, FILE_ACCESS_RIGHTS.FILE_READ_ATTRIBUTES);
        return handle is not null && InstallFolderAudit.IsLink(handle, InstallFolderAudit.ReadAttributes(handle));
    }

    // The folder and everything in it, hidden and system items too. A folder is checked before it is
    // listed, so the walk never goes through a link.
    private static bool HoldsOnlyTrustedItems(string folder, string[] trusted, bool locked)
    {
        var everything = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false };
        var items = new Stack<string>([VolumeInfo.ExtendedPath(folder)]);
        var isRoot = true;
        while (items.TryPop(out var item))
        {
            if (!IsTrustedItem(item, trusted, isRoot, locked, out var isDirectory))
            {
                return false;
            }

            isRoot = false;
            if (isDirectory)
            {
                foreach (var child in Directory.EnumerateFileSystemEntries(item, "*", everything))
                {
                    items.Push(child);
                }
            }
        }

        return true;
    }

    // Not a link, which would lead out of the locked folder, and owned by a trusted account, since an
    // owner can always give itself access again. Once the folder is locked, nobody else may have
    // access either: a rule set on an item itself survives the lock. All of it is read from one
    // handle, so it describes one item.
    private static bool IsTrustedItem(string path, string[] trusted, bool isRoot, bool locked, out bool isDirectory)
    {
        isDirectory = false;
        using var handle = OpenUnlessMissing(
            path, FILE_ACCESS_RIGHTS.READ_CONTROL | FILE_ACCESS_RIGHTS.FILE_READ_ATTRIBUTES);
        if (handle is null)
        {
            // Deleted since it was listed, as another HiveMind window can do.
            return !isRoot;
        }

        var attributes = InstallFolderAudit.ReadAttributes(handle);
        isDirectory = (attributes & FileAttributes.Directory) != 0;
        if (InstallFolderAudit.IsLink(handle, attributes))
        {
            return false;
        }

        var descriptor = InstallFolderAudit.ReadSecurity(handle);
        if (!trusted.Contains(descriptor.Owner?.Value))
        {
            return false;
        }

        return !locked
            || ((!isRoot || (descriptor.ControlFlags & ControlFlags.DiscretionaryAclProtected) != 0)
                && GrantsOnlyTo(descriptor.DiscretionaryAcl, trusted));
    }

    // No DACL at all grants everyone everything.
    private static bool GrantsOnlyTo(RawAcl? dacl, string[] trusted) =>
        dacl is not null
        && dacl.Cast<GenericAce>().All(entry =>
            InstallFolderAudit.AsAllowEntry(entry) is not { } allow || trusted.Contains(allow.SecurityIdentifier.Value));

    private static SafeFileHandle? OpenUnlessMissing(string path, FILE_ACCESS_RIGHTS access)
    {
        try
        {
            return InstallFolderAudit.OpenItem(path, access);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode
            is (int)WIN32_ERROR.ERROR_FILE_NOT_FOUND or (int)WIN32_ERROR.ERROR_PATH_NOT_FOUND)
        {
            return null;
        }
    }
}
