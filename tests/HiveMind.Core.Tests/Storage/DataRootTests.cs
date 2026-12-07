using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using HiveMind.Core.Storage;
using HiveMind.Testing;

namespace HiveMind.Core.Tests.Storage;

public sealed class DataRootTests
{
    private const string Sid = "S-1-5-21-1000-1000-1000-1001";

    [Fact]
    public void Resolve_NoMarker_UsesLocalAppData()
    {
        using var app = new TempDirectory(); using var local = new TempDirectory();
        var r = DataRoot.Resolve(app.Path, local.Path, Sid);
        Assert.Equal(Path.Combine(local.Path, "HiveMind"), r.Path);
        Assert.False(r.IsPortable);
        Assert.Equal(DataRootFallback.None, r.Fallback);
    }

    [Fact]
    public void Resolve_Marker_UsesPerUserFolderNextToTheExe()
    {
        using var app = new TempDirectory(); using var local = new TempDirectory();
        File.WriteAllText(Path.Combine(app.Path, "HiveMind.portable"), "");
        var r = DataRoot.Resolve(app.Path, local.Path, Sid);
        Assert.Equal(Path.Combine(app.Path, "HiveMind-data", Sid), r.Path);
        Assert.True(r.IsPortable);
        Assert.Equal(DataRootFallback.None, r.Fallback);
        Assert.True(Directory.Exists(r.Path));
        Assert.Empty(Directory.EnumerateFileSystemEntries(r.Path));
    }

    [Fact]
    public void Resolve_MarkerAndLeftoverWriteProbe_StaysPortable()
    {
        // A probe file left by a crash doesn't make the folder look unwritable (R138).
        using var app = new TempDirectory(); using var local = new TempDirectory();
        File.WriteAllText(Path.Combine(app.Path, "HiveMind.portable"), "");
        var folder = Path.Combine(app.Path, "HiveMind-data", Sid);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, ".write-test"), "left by a crash");
        var r = DataRoot.Resolve(app.Path, local.Path, Sid);
        Assert.True(r.IsPortable);
        Assert.Equal(folder, r.Path);
        Assert.False(File.Exists(Path.Combine(folder, ".write-test")));
    }

    [Fact, SupportedOSPlatform("windows")]
    public void Resolve_MarkerButFolderNotWritable_FallsBackToLocalAppData()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var app = new TempDirectory(); using var local = new TempDirectory();
        File.WriteAllText(Path.Combine(app.Path, "HiveMind.portable"), "");
        using var identity = WindowsIdentity.GetCurrent();
        var deny = new FileSystemAccessRule(identity.User!, FileSystemRights.Write, AccessControlType.Deny);
        var folder = new DirectoryInfo(app.Path);
        var security = folder.GetAccessControl();
        security.AddAccessRule(deny);
        folder.SetAccessControl(security);
        try
        {
            var r = DataRoot.Resolve(app.Path, local.Path, Sid);
            Assert.Equal(DataRootFallback.PortableFolderNotWritable, r.Fallback);
            Assert.False(r.IsPortable);
            Assert.Equal(Path.Combine(local.Path, "HiveMind"), r.Path);
        }
        finally
        {
            // The ACE goes before the temp folders are disposed, so they can be deleted (R138).
            var restored = folder.GetAccessControl();
            restored.RemoveAccessRuleSpecific(deny);
            folder.SetAccessControl(restored);
        }
    }

    [Theory]
    [InlineData(@"..\x")]
    [InlineData("S-1-5-21-1\n")]
    public void Resolve_InvalidSid_Throws(string sid) =>
        Assert.Throws<ArgumentException>(() => DataRoot.Resolve("a", "b", sid));
}
