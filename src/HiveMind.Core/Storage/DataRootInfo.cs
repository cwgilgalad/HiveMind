namespace HiveMind.Core.Storage;

/// <summary>Why <see cref="DataRoot.Resolve"/> didn't use the folder the install asked for.</summary>
public enum DataRootFallback
{
    /// <summary>The data root is the one the install asked for.</summary>
    None,

    /// <summary>
    /// The install is portable, but the folder next to the exe can't be written, so HiveMind uses the
    /// per-user folder under local app data instead. The user should be told.
    /// </summary>
    PortableFolderNotWritable,

    /// <summary>
    /// The install is portable, but the folder next to the exe is a link, belongs to another account,
    /// or couldn't be locked to the user, so HiveMind uses the per-user folder under local app data
    /// instead. The user should be told.
    /// </summary>
    PortableFolderNotProtected,
}

/// <summary>Where HiveMind keeps the current user's files (spec 7.9, UX-09).</summary>
/// <param name="Path">The data root folder.</param>
/// <param name="IsPortable">Whether the data root is the portable folder next to the exe.</param>
/// <param name="Fallback">Why the data root isn't the one the install asked for, if it isn't.</param>
public sealed record DataRootInfo(string Path, bool IsPortable, DataRootFallback Fallback);
