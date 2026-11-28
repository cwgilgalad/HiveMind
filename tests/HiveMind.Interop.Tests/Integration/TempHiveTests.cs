using HiveMind.Testing;
using HiveMind.TestKit;
using Microsoft.Win32;

namespace HiveMind.Interop.Tests.Integration;

public sealed class TempHiveTests
{
    [Fact]
    public void Create_ThenWriteAndReadValue_RoundTrips()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        using (var root = hive.OpenRoot()) using (var key = root.CreateSubKey(@"Software\Contoso")) key.SetValue("Mode", 2, RegistryValueKind.DWord);
        using var reopened = hive.OpenRoot();
        // Disposed, because an open subkey handle keeps the hive loaded and its folder undeletable.
        using var contoso = reopened.OpenSubKey(@"Software\Contoso")!;
        Assert.Equal(2, contoso.GetValue("Mode"));
    }

    [Fact]
    public void Dispose_DeletesHiveFolderIncludingLogs()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        string folder;
        using (var hive = TempHive.Create()) { folder = Path.GetDirectoryName(hive.HivePath)!; using var r = hive.OpenRoot(); r.SetValue("x", "y"); }
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public void Create_UnderPathWithSpacesAndUnicode_Works()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var parent = new TempDirectory();
        var target = Directory.CreateDirectory(Path.Combine(parent.Path, "Hive Fixtures Ü")).FullName;
        using var hive = TempHive.Create(target);
        Assert.StartsWith(target, hive.HivePath);
        using var r = hive.OpenRoot(); r.SetValue("name", "value");
    }

    [Fact]
    public void Create_UnderLongUnicodePath_Works()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var parent = new TempDirectory();
        var target = Path.Combine(parent.Path, "José Müller");
        while (target.Length < 300) target = Path.Combine(target, "OneDrive - Contoso Ü");
        Directory.CreateDirectory(target);
        string folder;
        using (var hive = TempHive.Create(target))
        {
            folder = Path.GetDirectoryName(hive.HivePath)!;
            Assert.True(hive.HivePath.Length > 300);
            using var r = hive.OpenRoot(); r.SetValue("name", "value");
            Assert.Equal("value", r.GetValue("name"));
        }

        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public void Populate_SameSeed_ProducesSameShape()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var a = TempHive.Create(); using var b = TempHive.Create();
        using var ra = a.OpenRoot(); using var rb = b.OpenRoot();
        var shapeA = HiveFixtureBuilder.Populate(ra, 500, 3, seed: 7);
        Assert.Equal(new FixtureShape(505, 1500, shapeA.Fingerprint), shapeA);
        Assert.Equal(shapeA, HiveFixtureBuilder.Populate(rb, 500, 3, seed: 7));
    }

    [Fact]
    public void TwoHives_AreIsolated()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var a = TempHive.Create(); using var b = TempHive.Create();
        using (var ra = a.OpenRoot()) ra.SetValue("OnlyInA", "a");
        using var readA = a.OpenRoot(); using var readB = b.OpenRoot();
        Assert.Equal("a", readA.GetValue("OnlyInA"));
        Assert.Null(readB.GetValue("OnlyInA"));
    }
}
