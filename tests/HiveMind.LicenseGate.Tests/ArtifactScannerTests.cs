using HiveMind.Testing;

namespace HiveMind.LicenseGate.Tests;

public sealed class ArtifactScannerTests
{
    [Fact]
    public void Scan_FindsForbiddenBinaryCaseInsensitively()
    {
        using var temp = new TempDirectory();
        var native = Directory.CreateDirectory(Path.Combine(temp.Path, "runtimes", "win-x64", "native")).FullName;
        File.WriteAllBytes(Path.Combine(native, "MSDIA140.DLL"), [0]);
        File.WriteAllBytes(Path.Combine(temp.Path, "HiveMind.dll"), [0]);

        var result = ArtifactScanner.Scan(temp.Path, ["offreg.dll", "msdia140.dll"]);

        Assert.Equal(["runtimes/win-x64/native/MSDIA140.DLL"], result.ForbiddenFound);
    }

    [Fact]
    public void Scan_ManagedAssembly_IsNotListedAsNative()
    {
        using var temp = new TempDirectory();
        File.Copy(typeof(object).Assembly.Location, Path.Combine(temp.Path, "System.Private.CoreLib.dll"));

        var result = ArtifactScanner.Scan(temp.Path, ["offreg.dll"]);

        Assert.Empty(result.NativeBinaries);
        Assert.Empty(result.ForbiddenFound);
    }

    [Fact]
    public void Scan_NativeDll_IsListedAsNative()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var temp = new TempDirectory();
        File.Copy(Path.Combine(Environment.SystemDirectory, "kernel32.dll"), Path.Combine(temp.Path, "kernel32.dll"));
        File.WriteAllText(Path.Combine(temp.Path, "notes.txt"), "not a PE file");

        var result = ArtifactScanner.Scan(temp.Path, ["offreg.dll"]);

        Assert.Equal(["kernel32.dll"], result.NativeBinaries);
    }

    [Fact]
    public void FindPackageFiles_SameBytesUnderAnyName_IsFound()
    {
        using var temp = new TempDirectory();
        var publish = Directory.CreateDirectory(Path.Combine(temp.Path, "publish", "app")).FullName;
        var packageLib = Directory.CreateDirectory(Path.Combine(temp.Path, "packages", "some.tool", "1.0.0-beta", "lib")).FullName;
        File.WriteAllBytes(Path.Combine(packageLib, "original.dll"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(packageLib, "same-size.dll"), [1, 2, 4]);
        File.WriteAllBytes(Path.Combine(publish, "renamed.dll"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(publish, "unrelated.dll"), [9, 9, 9, 9]);
        var package = new PackageRef("Some.Tool", "1.0.0-Beta");

        var matches = ArtifactScanner.FindPackageFiles(Path.Combine(temp.Path, "publish"), [package], Path.Combine(temp.Path, "packages"));

        Assert.Equal(new PackageFileMatch("app/renamed.dll", package, "lib/original.dll"), Assert.Single(matches));
    }

    [Fact]
    public void FindPackageFiles_EmptyFiles_AreIgnored()
    {
        using var temp = new TempDirectory();
        var publish = Directory.CreateDirectory(Path.Combine(temp.Path, "publish")).FullName;
        var packageLib = Directory.CreateDirectory(Path.Combine(temp.Path, "packages", "some.tool", "1.0.0", "lib", "net10.0")).FullName;
        File.WriteAllBytes(Path.Combine(packageLib, "_._"), []);
        File.WriteAllBytes(Path.Combine(publish, "empty.txt"), []);

        var matches = ArtifactScanner.FindPackageFiles(publish, [new PackageRef("Some.Tool", "1.0.0")], Path.Combine(temp.Path, "packages"));

        Assert.Empty(matches);
    }

    [Fact]
    public void FindPackageFiles_MissingPackageFolder_Throws()
    {
        using var temp = new TempDirectory();

        Assert.Throws<DirectoryNotFoundException>(() =>
            ArtifactScanner.FindPackageFiles(temp.Path, [new PackageRef("Some.Tool", "1.0.0")], Path.Combine(temp.Path, "packages")));
    }
}
