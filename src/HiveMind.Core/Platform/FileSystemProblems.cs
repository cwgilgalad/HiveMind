namespace HiveMind.Core.Platform;

/// <summary>Names what is wrong with keeping HiveMind on a given file system.</summary>
public static class FileSystemProblems
{
    /// <summary>The .resw key for a file system that has no permissions, so anyone can change its files.</summary>
    public const string NoPermissions = "FileSystem_NoPermissions";

    /// <summary>Describes the problem with a file system.</summary>
    /// <param name="fileSystemName">The name Windows reports, such as <c>NTFS</c> or <c>exFAT</c>.</param>
    /// <returns><see cref="NoPermissions"/> for the FAT family, or null when there is no problem.</returns>
    public static string? Describe(string fileSystemName)
    {
        ArgumentNullException.ThrowIfNull(fileSystemName);
        string[] fatFamily = ["FAT", "FAT32", "exFAT"];
        return fatFamily.Contains(fileSystemName, StringComparer.OrdinalIgnoreCase) ? NoPermissions : null;
    }
}
