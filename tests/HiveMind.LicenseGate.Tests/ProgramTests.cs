using HiveMind.Testing;

namespace HiveMind.LicenseGate.Tests;

public sealed class ProgramTests
{
    [Fact]
    public void CheckPackages_Violation_ReturnsOne()
    {
        using var temp = new TempDirectory();
        var args = WriteCheckPackagesInputs(temp, "GPL-3.0-only", out var notices);
        using var output = new StringWriter();

        var exitCode = Program.Run(args, output, output);

        Assert.Equal(1, exitCode);
        Assert.Contains("Some.Package 1.2.3: denied license GPL-3.0-only", output.ToString().Split(Environment.NewLine));
        Assert.False(File.Exists(notices));
    }

    [Fact]
    public void CheckPackages_Clean_ReturnsZeroAndWritesNotices()
    {
        using var temp = new TempDirectory();
        var args = WriteCheckPackagesInputs(temp, "MIT", out var notices);
        using var output = new StringWriter();

        var exitCode = Program.Run(args, output, output);

        Assert.Equal(0, exitCode);
        Assert.Contains("| Some.Package | 1.2.3 | MIT | https://example.com/some-package |", File.ReadAllLines(notices));
    }

    [Fact]
    public void CheckArtifacts_ForbiddenBinary_ReturnsOne()
    {
        using var temp = new TempDirectory();
        var publish = Directory.CreateDirectory(Path.Combine(temp.Path, "publish")).FullName;
        File.WriteAllBytes(Path.Combine(publish, "OffReg.dll"), [0]);
        var forbidden = Path.Combine(temp.Path, "forbidden-binaries.txt");
        File.WriteAllLines(forbidden, ["offreg.dll", "msdia140.dll"]);
        using var output = new StringWriter();

        var exitCode = Program.Run(["check-artifacts", "--dir", publish, "--forbidden", forbidden], output, output);

        Assert.Equal(1, exitCode);
        Assert.Contains("forbidden binary: OffReg.dll", output.ToString().Split(Environment.NewLine));
    }

    [Fact]
    public void CheckArtifacts_BuildOnlyPackageFile_ReturnsOne()
    {
        using var temp = new TempDirectory();
        var args = WriteBuildOnlyInputs(temp, publishCopiesHelper: true);
        using var output = new StringWriter();

        var exitCode = Program.Run(args, output, output);

        Assert.Equal(1, exitCode);
        Assert.Contains("build-only package file: bin/helper.exe (same bytes as Some.Tool 1.0.0: tools/helper.exe)", output.ToString().Split(Environment.NewLine));
    }

    [Fact]
    public void CheckArtifacts_NoBuildOnlyPackageFile_ReturnsZero()
    {
        using var temp = new TempDirectory();
        var args = WriteBuildOnlyInputs(temp, publishCopiesHelper: false);
        using var output = new StringWriter();

        var exitCode = Program.Run(args, output, output);

        Assert.Equal(0, exitCode);
        Assert.Contains("  build-only package Some.Tool 1.0.0: 1 file(s), none in the publish folder", output.ToString().Split(Environment.NewLine));
    }

    [Fact]
    public void CheckArtifacts_BuildOnlyWithoutOverrides_ReturnsTwo()
    {
        using var temp = new TempDirectory();
        var forbidden = Path.Combine(temp.Path, "forbidden-binaries.txt");
        File.WriteAllLines(forbidden, ["offreg.dll"]);
        using var output = new StringWriter();

        var exitCode = Program.Run(["check-artifacts", "--dir", temp.Path, "--forbidden", forbidden, "--build-only-license", "LicenseRef-BuildOnly"], output, output);

        Assert.Equal(2, exitCode);
    }

    [Fact]
    public void UnknownCommand_ReturnsTwo()
    {
        using var output = new StringWriter();

        Assert.Equal(2, Program.Run(["check-everything"], output, output));
    }

    // A build-only package, Some.Tool 1.0.0, holding tools/helper.exe, an override that gives it
    // the build-only licence, and a publish folder that holds a renamed copy of the helper or an
    // unrelated file. Returns the check-artifacts arguments.
    private static string[] WriteBuildOnlyInputs(TempDirectory temp, bool publishCopiesHelper)
    {
        var packagesRoot = Path.Combine(temp.Path, "packages");
        var tools = Directory.CreateDirectory(Path.Combine(packagesRoot, "some.tool", "1.0.0", "tools")).FullName;
        File.WriteAllBytes(Path.Combine(tools, "helper.exe"), [(byte)'M', (byte)'Z', 1, 2, 3]);

        var publish = Directory.CreateDirectory(Path.Combine(temp.Path, "publish", "bin")).FullName;
        File.WriteAllBytes(Path.Combine(publish, "helper.exe"), publishCopiesHelper ? [(byte)'M', (byte)'Z', 1, 2, 3] : [(byte)'M', (byte)'Z', 1, 2, 4]);

        var forbidden = Path.Combine(temp.Path, "forbidden-binaries.txt");
        File.WriteAllLines(forbidden, ["offreg.dll"]);
        var overrides = Path.Combine(temp.Path, "overrides.json");
        File.WriteAllText(overrides, """
            {"overrides":[
              {"id":"Some.Tool","version":"1.0.0","license":"LicenseRef-BuildOnly","justification":"Build time only."},
              {"id":"Some.Runtime","version":"2.0.0","license":"LicenseRef-Runtime","justification":"Ships."}
            ]}
            """);

        return
        [
            "check-artifacts", "--dir", Path.Combine(temp.Path, "publish"), "--forbidden", forbidden,
            "--overrides", overrides, "--build-only-license", "LicenseRef-BuildOnly", "--packages-root", packagesRoot,
        ];
    }

    // One package, Some.Package 1.2.3, whose nuspec declares the given expression, with an assets
    // file that lists it, the policy files and a notices path. Returns the check-packages arguments.
    private static string[] WriteCheckPackagesInputs(TempDirectory temp, string expression, out string notices)
    {
        var assets = Path.Combine(temp.Path, "project.assets.json");
        File.WriteAllText(assets, """{"version":3,"libraries":{"Some.Package/1.2.3":{"type":"package"}}}""");

        var packagesRoot = Path.Combine(temp.Path, "packages");
        var packageFolder = Directory.CreateDirectory(Path.Combine(packagesRoot, "some.package", "1.2.3")).FullName;
        File.WriteAllText(Path.Combine(packageFolder, "some.package.nuspec"), $"""
            <?xml version="1.0" encoding="utf-8"?>
            <package xmlns="http://schemas.microsoft.com/packaging/2012/06/nuspec.xsd">
              <metadata>
                <id>Some.Package</id>
                <version>1.2.3</version>
                <license type="expression">{expression}</license>
                <projectUrl>https://example.com/some-package</projectUrl>
              </metadata>
            </package>
            """);

        var allowed = Path.Combine(temp.Path, "allowed.json");
        File.WriteAllText(allowed, """{"allowed":["MIT"],"denied":["GPL-3.0-only"]}""");
        var overrides = Path.Combine(temp.Path, "overrides.json");
        File.WriteAllText(overrides, """{"overrides":[]}""");

        notices = Path.Combine(temp.Path, "out", "THIRD-PARTY-NOTICES.md");
        return
        [
            "check-packages", "--assets", assets, "--packages-root", packagesRoot,
            "--allowed", allowed, "--overrides", overrides, "--notices", notices,
        ];
    }
}
