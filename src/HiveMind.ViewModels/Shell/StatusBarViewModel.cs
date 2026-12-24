using System.Globalization;
using HiveMind.Core.Platform;
using HiveMind.Core.Storage;
using HiveMind.ViewModels.Services;

namespace HiveMind.ViewModels.Shell;

/// <summary>
/// The status bar's session segment, and the banners about how and where HiveMind runs (PRIV-05,
/// spec 6.6, R84).
/// </summary>
/// <remarks>
/// Every value is fixed for the session, so nothing here raises change notifications. Create it on
/// the UI thread, where the localize function must run (R122).
/// </remarks>
public sealed class StatusBarViewModel
{
    /// <summary>Works out every text and banner.</summary>
    /// <param name="host">What the App found out about the machine and the install at startup.</param>
    /// <param name="localize">Returns the text for a <c>.resw</c> key.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public StatusBarViewModel(HostInfo host, Func<string, string> localize)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(localize);

        SessionText = localize(host.IsElevated ? "Status_Elevated" : "Status_StandardUser");
        SessionTooltip = localize(host.IsElevated ? "Status_Elevated_Tooltip" : "Status_StandardUser_Tooltip");
        if (host.IsElevated)
        {
            ElevatedBanner = new Notice(
                NoticeSeverity.Warning,
                localize("Banner_Elevated_Title"),
                localize("Banner_Elevated_Message"));
            FolderWarning = host.InstallFolderAdminOnly ? null : DescribeFolder(host.InstallFolderProblem, localize);
        }

        PortableWarning = DescribeDataRoot(host, localize);
    }

    /// <summary>Whether the session is standard or elevated, in words.</summary>
    public string SessionText { get; }

    /// <summary>What <see cref="SessionText"/> means for the user.</summary>
    public string SessionTooltip { get; }

    /// <summary>Suggests starting HiveMind normally, or null when it isn't elevated. It never offers elevation (R89).</summary>
    public Notice? ElevatedBanner { get; }

    /// <summary>
    /// Says why the install folder is unsafe for an elevated HiveMind (R84), or null when HiveMind
    /// isn't elevated or only administrators can change the folder.
    /// </summary>
    public Notice? FolderWarning { get; }

    /// <summary>
    /// Says that a portable install's files went to the user's profile, or that they sit on a drive
    /// without permissions. Null when neither is so.
    /// </summary>
    public Notice? PortableWarning { get; }

    private static Notice DescribeFolder(FolderProblem? problem, Func<string, string> localize)
    {
        var problemText = problem is null
            ? localize("InstallFolder_Unknown")
            : string.Format(CultureInfo.CurrentCulture, localize(problem.Key), [.. problem.Arguments]);
        return new Notice(
            NoticeSeverity.Warning,
            localize("Banner_Folder_Title"),
            string.Format(CultureInfo.CurrentCulture, localize("Banner_Folder_Message"), problemText));
    }

    private static Notice? DescribeDataRoot(HostInfo host, Func<string, string> localize)
    {
        var fallbackKey = host.DataRoot.Fallback switch
        {
            DataRootFallback.PortableFolderNotWritable => "Banner_PortableFallback_Message",
            DataRootFallback.PortableFolderNotProtected => "Banner_PortableNotProtected_Message",
            _ => null,
        };
        if (fallbackKey is not null)
        {
            return new Notice(
                NoticeSeverity.Info,
                localize("Banner_PortableFallback_Title"),
                string.Format(CultureInfo.CurrentCulture, localize(fallbackKey), host.DataRoot.Path));
        }

        return host.DataRoot.IsPortable
            && host.DataVolumeFileSystem is { } fileSystem
            && FileSystemProblems.Describe(fileSystem) is { } key
                ? new Notice(NoticeSeverity.Warning, localize("Banner_PortableUnprotected_Title"), localize(key))
                : null;
    }
}
