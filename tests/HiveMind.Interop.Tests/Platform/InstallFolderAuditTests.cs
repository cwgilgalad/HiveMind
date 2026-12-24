using HiveMind.Core.Platform;
using HiveMind.Interop.Platform;
using HiveMind.Testing;
using HiveMind.TestKit;

namespace HiveMind.Interop.Tests.Platform;

public sealed class InstallFolderAuditTests
{
    private const string Users = "S-1-5-32-545";

    private static string DriversEtc => Path.Combine(Environment.SystemDirectory, "drivers", "etc");

    [Fact]
    public void Check_DriversEtc_IsAdminOnly()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        var verdict = InstallFolderAudit.Check(DriversEtc);
        Assert.True(verdict.AdminOnly, Show(verdict));
        Assert.True(verdict.Problem is null, Show(verdict));
        AssertFinalPath(DriversEtc, verdict);
    }

    [Fact]
    public void Check_TempFolder_IsNot_AndSaysWho()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var dir = new TempDirectory();
        var verdict = InstallFolderAudit.Check(dir.Path);
        AssertProblem(FolderProblem.OthersCanChange, verdict);
        Assert.True(verdict.Problem!.Arguments.Count == 2, Show(verdict));
        Assert.False(string.IsNullOrEmpty(verdict.Problem.Arguments[1]), Show(verdict));
    }

    [Fact]
    public void Check_JunctionToDriversEtc_IsNot_ReparsePoint()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var dir = new TempDirectory();
        var junction = Path.Combine(dir.Path, "link");
        Junctions.Create(junction, DriversEtc);
        try
        {
            var verdict = InstallFolderAudit.Check(junction);
            AssertProblem(FolderProblem.ReparsePoint, verdict);
            AssertFinalPath(DriversEtc, verdict);
        }
        finally
        {
            // Not recursive: this removes the link and leaves its target alone.
            Directory.Delete(junction);
        }
    }

    [Theory]
    [InlineData(@"\\localhost\C$\Windows")]
    [InlineData("//localhost/C$/Windows")]
    [InlineData(@"\??\UNC\localhost\C$\Windows")]
    public void Check_UncPath_IsNot(string path)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        AssertProblem(FolderProblem.NotLocal, InstallFolderAudit.Check(path));
    }

    [Fact]
    public void Check_MissingFolder_IsNot()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var dir = new TempDirectory();
        var missing = Path.Combine(dir.Path, "missing");
        var verdict = InstallFolderAudit.Check(missing);
        AssertProblem(FolderProblem.CantCheck, verdict);
        AssertFinalPath(missing, verdict);
    }

    [Theory]
    [InlineData("C:\\a\0b")]
    [InlineData("   ")]
    public void Check_UnusablePath_IsAVerdict(string path)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        AssertProblem(FolderProblem.CantCheck, InstallFolderAudit.Check(path));
    }

    [Fact]
    public void Check_File_IsNot()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        var file = Path.Combine(Environment.SystemDirectory, "kernel32.dll");
        AssertProblem(FolderProblem.CantCheck, InstallFolderAudit.Check(file));
    }

    [Fact]
    public void Check_NullOrEmpty_Throws()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        Assert.Throws<ArgumentNullException>(() => InstallFolderAudit.Check(null!));
        Assert.Throws<ArgumentException>(() => InstallFolderAudit.Check(string.Empty));
    }

    [Fact]
    public void DaclProblem_InheritOnlyAceOnAncestor_IsIgnored()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        Assert.Null(InstallFolderAudit.DaclProblem(
            "D:(A;;FA;;;SY)(A;;FA;;;BA)(A;OICIIO;FA;;;BU)", AuditedFolder.Ancestor));
    }

    [Fact]
    public void DaclProblem_AncestorGrantsUsersDeleteChild_Fails()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        Assert.Equal(Users, InstallFolderAudit.DaclProblem(
            "D:(A;;FA;;;SY)(A;;FA;;;BA)(A;;0x40;;;BU)", AuditedFolder.Ancestor));
    }

    [Fact]
    public void DaclProblem_AncestorLetsUsersAddFolders_Passes()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        Assert.Null(InstallFolderAudit.DaclProblem("D:(A;;FA;;;SY)(A;;0x4;;;AU)", AuditedFolder.Ancestor));
    }

    [Fact]
    public void DaclProblem_InstallFolder_InheritOnlyUsersWrite_Fails()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        Assert.Equal(Users, InstallFolderAudit.DaclProblem(
            "D:(A;;FA;;;SY)(A;;FA;;;BA)(A;OICIIO;GW;;;BU)", AuditedFolder.InstallFolder));
    }

    [Fact]
    public void DaclProblem_InstallFolder_InheritOnlyCreatorOwner_Passes()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        Assert.Null(InstallFolderAudit.DaclProblem(
            "D:(A;;FA;;;SY)(A;;FA;;;BA)(A;OICIIO;GA;;;CO)(A;;0x1200a9;;;BU)", AuditedFolder.InstallFolder));
    }

    [Fact]
    public void DaclProblem_NullDacl_LetsEveryoneIn()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        Assert.Equal("S-1-1-0", InstallFolderAudit.DaclProblem("D:NO_ACCESS_CONTROL", AuditedFolder.InstallFolder));
    }

    [Theory]
    [InlineData("0x2")]
    [InlineData("0x4")]
    [InlineData("0x10")]
    [InlineData("0x40")]
    [InlineData("0x100")]
    [InlineData("0x10000")]
    [InlineData("0x40000")]
    [InlineData("0x80000")]
    [InlineData("0x10000000")]
    [InlineData("0x40000000")]
    public void DaclProblem_InstallFolder_AnyWriteRight_Fails(string mask)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        Assert.Equal(Users, InstallFolderAudit.DaclProblem($"D:(A;;{mask};;;BU)", AuditedFolder.InstallFolder));
    }

    [Theory]
    [InlineData("(OA;;FA;;;BU)")]
    [InlineData("(OA;;FA;bf967aba-0de6-11d0-a285-00aa003049e2;;BU)")]
    [InlineData("(XA;;FA;;;BU;(Member_of {SID(BA)}))")]
    public void DaclProblem_EveryKindOfAllowAce_Counts(string ace)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        Assert.Equal(Users, InstallFolderAudit.DaclProblem($"D:(A;;FA;;;SY){ace}", AuditedFolder.InstallFolder));
    }

    [Fact]
    public void DaclProblem_DenyAce_IsIgnored()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        Assert.Null(InstallFolderAudit.DaclProblem("D:(D;;FA;;;BU)(A;;FA;;;SY)", AuditedFolder.InstallFolder));
    }

    [Fact]
    public void VolumeInfo_SystemDrive_IsNtfsOrRefs()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        var name = VolumeInfo.GetFileSystemName(Environment.SystemDirectory);
        Assert.True(name is "NTFS" or "ReFS", $"The system drive's file system is {name}.");
    }

    private static void AssertProblem(string key, InstallFolderVerdict verdict)
    {
        Assert.False(verdict.AdminOnly, Show(verdict));
        Assert.True(verdict.Problem?.Key == key, $"Expected {key}. {Show(verdict)}");
    }

    private static void AssertFinalPath(string expected, InstallFolderVerdict verdict) =>
        Assert.True(
            string.Equals(expected, verdict.FinalPath, StringComparison.OrdinalIgnoreCase),
            $"Expected the final path {expected}. {Show(verdict)}");

    // The verdict in full, so a CI log names the folder and the account that failed.
    private static string Show(InstallFolderVerdict verdict) =>
        $"Problem: {verdict.Problem?.Key ?? "none"} [{string.Join(" | ", verdict.Problem?.Arguments ?? [])}]; "
        + $"final path: {verdict.FinalPath}";
}
