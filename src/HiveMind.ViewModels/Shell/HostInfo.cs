using HiveMind.Core.Journal;
using HiveMind.Core.Platform;
using HiveMind.Core.Storage;

namespace HiveMind.ViewModels.Shell;

/// <summary>
/// What the App found out about the machine and the install at startup. ViewModels can't see Interop
/// types, so the App copies the facts in.
/// </summary>
/// <param name="IsElevated">Whether HiveMind runs elevated.</param>
/// <param name="InstallFolderAdminOnly">Whether only administrators can change the install folder (Task 15's audit).</param>
/// <param name="InstallFolderProblem">What the audit found wrong with the install folder, or <see langword="null"/> when it named nothing.</param>
/// <param name="DataRoot">Where HiveMind keeps its data, and why there.</param>
/// <param name="DataVolumeFileSystem">
/// The file system of the data root's volume, such as <c>NTFS</c>, or <see langword="null"/> when it
/// is unknown. It is stored here only: Core's <c>FileSystemProblems.Describe</c> (Task 15) reads it,
/// and no ViewModel matches it against file system names (R127).
/// </param>
/// <param name="UserSid">The current user's SID, which native paths below <c>\REGISTRY\USER</c> need.</param>
public sealed record HostInfo(
    bool IsElevated,
    bool InstallFolderAdminOnly,
    FolderProblem? InstallFolderProblem,
    DataRootInfo DataRoot,
    string? DataVolumeFileSystem,
    string UserSid)
{
    /// <summary>
    /// What was wrong with the journal when it had to be set aside at startup, or
    /// <see langword="null"/> when it opened as it was.
    /// </summary>
    public JournalProblem? JournalRecoveredFrom { get; init; }
}
