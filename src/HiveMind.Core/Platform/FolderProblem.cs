namespace HiveMind.Core.Platform;

/// <summary>
/// Why a folder fails a check: a .resw key and the values for its <c>{0}</c> and <c>{1}</c>. The
/// ViewModels format the text (R122).
/// </summary>
/// <param name="Key">One of <see cref="Keys"/>.</param>
/// <param name="Arguments">The values the text takes, in order.</param>
public sealed record FolderProblem(string Key, IReadOnlyList<string> Arguments)
{
    /// <summary>Someone other than an administrator can change it. Arguments: the folder, the account.</summary>
    public const string OthersCanChange = "InstallFolder_OthersCanChange";

    /// <summary>A link is on the path or in the folder. Arguments: the link's path.</summary>
    public const string ReparsePoint = "InstallFolder_ReparsePoint";

    /// <summary>The folder isn't on a local drive. Arguments: the path.</summary>
    public const string NotLocal = "InstallFolder_NotLocal";

    /// <summary>Its owner, who can always change its permissions, isn't trusted. Arguments: the path, the owner.</summary>
    public const string Owner = "InstallFolder_Owner";

    /// <summary>The check could not finish. Arguments: the path, the error message.</summary>
    public const string CantCheck = "InstallFolder_CantCheck";

    /// <summary>Every key a problem can carry, so that a test can find a missing string.</summary>
    public static IReadOnlyList<string> Keys { get; } =
        [OthersCanChange, ReparsePoint, NotLocal, Owner, CantCheck, FileSystemProblems.NoPermissions];
}
