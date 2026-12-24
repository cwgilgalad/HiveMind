using System.Text.RegularExpressions;

namespace HiveMind.Core.Storage;

/// <summary>
/// Finds the folder that holds the current user's HiveMind files: settings, favorites, session
/// state and the journal (spec 7.9, UX-09, UX-11).
/// </summary>
/// <remarks>
/// An install is portable when a <see cref="PortableMarkerFileName"/> file sits next to the exe. Its
/// data then lives in <c>HiveMind-data\&lt;user SID&gt;</c> beside it, so two users sharing a USB
/// copy never share a journal or a DPAPI-wrapped master key (R100). Otherwise the data lives in
/// <c>%LOCALAPPDATA%\HiveMind</c>.
/// </remarks>
public static partial class DataRoot
{
    /// <summary>The file next to the exe that makes an install portable.</summary>
    public const string PortableMarkerFileName = "HiveMind.portable";

    /// <summary>The folder next to the exe that holds each user's portable data.</summary>
    public const string PortableDataFolderName = "HiveMind-data";

    private const string LocalFolderName = "HiveMind";

    private const string WriteProbeFileName = ".write-test";

    /// <summary>Resolves the current user's data root.</summary>
    /// <param name="appDirectory">The folder that holds the exe.</param>
    /// <param name="localAppDataDirectory">The user's local app data folder.</param>
    /// <param name="userSid">The user's SID in string form, such as <c>S-1-5-21-...</c>.</param>
    /// <param name="securePortableFolder">
    /// Creates the portable folder it is given and locks it to the user, and returns
    /// <see cref="DataRootFallback.None"/>, or why the folder can't hold the user's files. It runs
    /// before anything is created or written there, because the folder may inherit permissions that
    /// let another account read or replace what is in it, or may be a link that account planted
    /// (R155). It isn't called when the install isn't portable.
    /// </param>
    /// <returns>
    /// The portable folder, which this call creates and proves writable, when the install is portable;
    /// otherwise <c>&lt;localAppData&gt;\HiveMind</c>, which this call doesn't create.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="userSid"/> isn't a SID in string form, or a folder is null or empty.
    /// </exception>
    /// <exception cref="ArgumentNullException"><paramref name="securePortableFolder"/> is null.</exception>
    public static DataRootInfo Resolve(
        string appDirectory,
        string localAppDataDirectory,
        string userSid,
        Func<string, DataRootFallback> securePortableFolder)
    {
        ArgumentNullException.ThrowIfNull(securePortableFolder);
        ArgumentNullException.ThrowIfNull(userSid);

        // The SID becomes a folder name, so nothing but a SID may pass (R138).
        if (!SidPattern().IsMatch(userSid))
        {
            throw new ArgumentException("The user SID isn't a SID in string form.", nameof(userSid));
        }

        ArgumentException.ThrowIfNullOrEmpty(appDirectory);
        ArgumentException.ThrowIfNullOrEmpty(localAppDataDirectory);

        var local = Path.Combine(localAppDataDirectory, LocalFolderName);
        if (!File.Exists(Path.Combine(appDirectory, PortableMarkerFileName)))
        {
            return new DataRootInfo(local, IsPortable: false, DataRootFallback.None);
        }

        var portable = Path.Combine(appDirectory, PortableDataFolderName, userSid);
        var refusal = securePortableFolder(portable);
        if (refusal != DataRootFallback.None)
        {
            return new DataRootInfo(local, IsPortable: false, refusal);
        }

        return IsWritable(portable)
            ? new DataRootInfo(portable, IsPortable: true, DataRootFallback.None)
            : new DataRootInfo(local, IsPortable: false, DataRootFallback.PortableFolderNotWritable);
    }

    // Creates the folder and proves a file can be written in it. The probe is opened with Create and
    // deleted on close, so a probe left by a crash doesn't make the folder look unwritable (R138).
    private static bool IsWritable(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            using var probe = new FileStream(Path.Combine(folder, WriteProbeFileName), FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 1, FileOptions.DeleteOnClose);
            probe.WriteByte(0);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Anchored with \A and \z: $ in .NET also matches before a final newline (R138).
    [GeneratedRegex(@"\AS-1-[0-9]+(-[0-9]+)+\z", RegexOptions.CultureInvariant)]
    private static partial Regex SidPattern();
}
