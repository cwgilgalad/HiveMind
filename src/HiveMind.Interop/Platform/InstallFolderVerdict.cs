using HiveMind.Core.Platform;

namespace HiveMind.Interop.Platform;

/// <summary>What <see cref="InstallFolderAudit.Check"/> found.</summary>
/// <param name="AdminOnly">True when only administrators and Windows itself can change the folder.</param>
/// <param name="Problem">The first problem found: null exactly when <paramref name="AdminOnly"/> is true.</param>
/// <param name="FinalPath">The folder's path with every link resolved, or its full path when it can't be opened.</param>
public sealed record InstallFolderVerdict(bool AdminOnly, FolderProblem? Problem, string FinalPath);
