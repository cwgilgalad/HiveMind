using System.Globalization;
using HiveMind.Core.Platform;
using HiveMind.Core.Storage;
using HiveMind.Testing.Registry;
using HiveMind.ViewModels.Services;
using HiveMind.ViewModels.Shell;

namespace HiveMind.ViewModels.Tests;

public sealed class StatusBarViewModelTests
{
    private const string DataFolder = @"C:\Tools\HiveMind\Data";

    private static readonly HostInfo _host = new(
        IsElevated: false,
        InstallFolderAdminOnly: true,
        InstallFolderProblem: null,
        DataRoot: new DataRootInfo(DataFolder, IsPortable: false, DataRootFallback.None),
        DataVolumeFileSystem: "NTFS",
        UserSid: FakeRegistrySource.CurrentUserSid);

    [Fact]
    public void NotElevated_StandardUser_NoBanner()
    {
        var statusBar = Create(_host with { InstallFolderAdminOnly = false });

        Assert.Equal(EnUs.Get("Status_StandardUser"), statusBar.SessionText);
        Assert.Equal(EnUs.Get("Status_StandardUser_Tooltip"), statusBar.SessionTooltip);
        Assert.Null(statusBar.ElevatedBanner);
        Assert.Null(statusBar.FolderWarning);
    }

    [Fact]
    public void Elevated_ShowsBannerSuggestingANormalStart()
    {
        var statusBar = Create(_host with { IsElevated = true });

        Assert.Equal(EnUs.Get("Status_Elevated"), statusBar.SessionText);
        Assert.Equal(EnUs.Get("Status_Elevated_Tooltip"), statusBar.SessionTooltip);
        AssertNotice(
            NoticeSeverity.Warning,
            EnUs.Get("Banner_Elevated_Title"),
            EnUs.Get("Banner_Elevated_Message"),
            statusBar.ElevatedBanner);
    }

    [Fact]
    public void Elevated_FromAFolderOthersCanChange_WarnsWithTheReason()
    {
        var statusBar = Create(_host with
        {
            IsElevated = true,
            InstallFolderAdminOnly = false,
            InstallFolderProblem = new FolderProblem(
                FolderProblem.OthersCanChange,
                [@"C:\Tools\HiveMind", @"BUILTIN\Users"]),
        });

        var reason = Format("InstallFolder_OthersCanChange", @"C:\Tools\HiveMind", @"BUILTIN\Users");
        AssertNotice(
            NoticeSeverity.Warning,
            EnUs.Get("Banner_Folder_Title"),
            Format("Banner_Folder_Message", reason),
            statusBar.FolderWarning);
    }

    [Fact]
    public void Elevated_FromAnAdminOnlyFolder_NoFolderWarning()
    {
        var statusBar = Create(_host with { IsElevated = true });

        Assert.Null(statusBar.FolderWarning);
    }

    [Fact]
    public void Elevated_NoProblemGiven_SaysItCouldNotConfirm()
    {
        var statusBar = Create(_host with { IsElevated = true, InstallFolderAdminOnly = false });

        AssertNotice(
            NoticeSeverity.Warning,
            EnUs.Get("Banner_Folder_Title"),
            Format("Banner_Folder_Message", EnUs.Get("InstallFolder_Unknown")),
            statusBar.FolderWarning);
    }

    [Fact]
    public void Portable_OnFat_WarnsThatFilesAreReadableByAnyone()
    {
        var statusBar = Create(_host with
        {
            DataRoot = new DataRootInfo(DataFolder, IsPortable: true, DataRootFallback.None),
            DataVolumeFileSystem = "exFAT",
        });

        AssertNotice(
            NoticeSeverity.Warning,
            EnUs.Get("Banner_PortableUnprotected_Title"),
            EnUs.Get(FileSystemProblems.Describe("exFAT")!),
            statusBar.PortableWarning);
    }

    [Fact]
    public void Portable_OnNtfs_NoWarning()
    {
        var statusBar = Create(_host with
        {
            DataRoot = new DataRootInfo(DataFolder, IsPortable: true, DataRootFallback.None),
        });

        Assert.Null(statusBar.PortableWarning);
    }

    [Fact]
    public void NotPortable_OnFat_NoWarning()
    {
        var statusBar = Create(_host with { DataVolumeFileSystem = "exFAT" });

        Assert.Null(statusBar.PortableWarning);
    }

    [Fact]
    public void Portable_FellBack_SaysWhereDataWent()
    {
        var statusBar = Create(_host with
        {
            DataRoot = new DataRootInfo(DataFolder, IsPortable: false, DataRootFallback.PortableFolderNotWritable),
        });

        AssertNotice(
            NoticeSeverity.Info,
            EnUs.Get("Banner_PortableFallback_Title"),
            Format("Banner_PortableFallback_Message", DataFolder),
            statusBar.PortableWarning);
    }

    [Fact]
    public void Portable_NotProtected_SaysWhereDataWent()
    {
        var statusBar = Create(_host with
        {
            DataRoot = new DataRootInfo(DataFolder, IsPortable: false, DataRootFallback.PortableFolderNotProtected),
        });

        AssertNotice(
            NoticeSeverity.Info,
            EnUs.Get("Banner_PortableFallback_Title"),
            Format("Banner_PortableNotProtected_Message", DataFolder),
            statusBar.PortableWarning);
    }

    [Fact]
    public void EveryFolderProblemKey_IsInTheResw() =>
        Assert.All(FolderProblem.Keys, key => Assert.NotEmpty(EnUs.Get(key)));

    private static StatusBarViewModel Create(HostInfo host) => new(host, EnUs.Get);

    private static string Format(string key, params object[] arguments) =>
        string.Format(CultureInfo.CurrentCulture, EnUs.Get(key), arguments);

    private static void AssertNotice(NoticeSeverity severity, string title, string message, Notice? actual) =>
        Assert.Equal(new Notice(severity, title, message), actual);
}
