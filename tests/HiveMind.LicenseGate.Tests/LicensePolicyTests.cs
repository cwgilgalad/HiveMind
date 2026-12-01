using HiveMind.Testing;

namespace HiveMind.LicenseGate.Tests;

public sealed class LicensePolicyTests
{
    private const string AllowedJson = """{"allowed":["MIT","Apache-2.0"],"denied":["GPL-3.0-only"]}""";

    private static readonly PackageRef _package = new("Some.Package", "1.2.3");

    [Fact]
    public void Evaluate_AllowedExpression_IsAllowed()
    {
        using var temp = new TempDirectory();

        var decision = LoadPolicy(temp, """{"overrides":[]}""").Evaluate(new PackageLicense(_package, "MIT", null, null));

        Assert.True(decision.Allowed);
        Assert.Equal("MIT", decision.EffectiveLicense);
    }

    [Fact]
    public void Evaluate_DeniedLicense_ReasonNamesIt()
    {
        using var temp = new TempDirectory();

        var decision = LoadPolicy(temp, """{"overrides":[]}""").Evaluate(new PackageLicense(_package, "GPL-3.0-only", null, null));

        Assert.False(decision.Allowed);
        Assert.Equal("denied license GPL-3.0-only", decision.Reason);
    }

    [Fact]
    public void Evaluate_NoExpressionNoOverride_IsViolationWithOverrideHint()
    {
        using var temp = new TempDirectory();

        var decision = LoadPolicy(temp, """{"overrides":[]}""")
            .Evaluate(new PackageLicense(_package, null, "https://example.com/license", null));

        Assert.False(decision.Allowed);
        Assert.Equal("no SPDX license expression; add a reviewed override to eng/licenses/overrides.json", decision.Reason);
    }

    [Theory]
    [InlineData("1.2.3")]
    [InlineData("*")]
    public void Evaluate_Override_AllowsWithJustificationAsReason(string version)
    {
        using var temp = new TempDirectory();
        var overrides = $$"""{"overrides":[{"id":"some.package","version":"{{version}}","license":"LicenseRef-Example","justification":"Reviewed: build time only."}]}""";

        var decision = LoadPolicy(temp, overrides).Evaluate(new PackageLicense(_package, "GPL-3.0-only", null, null));

        Assert.True(decision.Allowed);
        Assert.Equal("LicenseRef-Example", decision.EffectiveLicense);
        Assert.Equal("Reviewed: build time only.", decision.Reason);
    }

    [Fact]
    public void Evaluate_OverrideForAnotherVersion_DoesNotApply()
    {
        using var temp = new TempDirectory();
        const string Overrides = """{"overrides":[{"id":"Some.Package","version":"1.2.2","license":"LicenseRef-Example","justification":"Reviewed for 1.2.2 only."}]}""";

        var decision = LoadPolicy(temp, Overrides).Evaluate(new PackageLicense(_package, null, null, null));

        Assert.False(decision.Allowed);
    }

    [Fact]
    public void AssetsReader_ReadsOnlyPackageLibraries()
    {
        using var temp = new TempDirectory();
        var assets = Path.Combine(temp.Path, "project.assets.json");
        File.WriteAllText(assets, """
            {
              "version": 3,
              "libraries": {
                "Some.Package/1.2.3": { "type": "package", "path": "some.package/1.2.3" },
                "HiveMind.Core/0.0.0-dev": { "type": "project", "path": "../HiveMind.Core/HiveMind.Core.csproj" }
              }
            }
            """);

        var packages = AssetsReader.ReadPackages(assets);

        Assert.Equal(_package, Assert.Single(packages));
    }

    [Fact]
    public void NuspecReader_ReadsExpressionFromLowercasePath()
    {
        using var temp = new TempDirectory();
        var folder = Directory.CreateDirectory(Path.Combine(temp.Path, "some.package", "1.2.3-beta")).FullName;
        File.WriteAllText(Path.Combine(folder, "some.package.nuspec"), """
            <?xml version="1.0" encoding="utf-8"?>
            <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
              <metadata>
                <id>Some.Package</id>
                <version>1.2.3-Beta</version>
                <license type="expression">MIT OR Apache-2.0</license>
                <licenseUrl>https://licenses.nuget.org/MIT%20OR%20Apache-2.0</licenseUrl>
                <projectUrl>https://example.com/some-package</projectUrl>
              </metadata>
            </package>
            """);
        var package = new PackageRef("Some.Package", "1.2.3-Beta");

        var license = NuspecReader.Read(package, temp.Path);

        Assert.Equal(new PackageLicense(package, "MIT OR Apache-2.0", "https://licenses.nuget.org/MIT%20OR%20Apache-2.0", "https://example.com/some-package"), license);
    }

    [Fact]
    public void Notices_SortedByIdAndIncludeLicense()
    {
        PackageLicense[] licenses =
        [
            new(new PackageRef("zeta.lib", "1.0.0"), "MIT", null, "https://example.com/zeta"),
            new(new PackageRef("Alpha.Lib", "2.0.0"), null, null, "https://example.com/alpha"),
            new(new PackageRef("beta.lib", "3.0.0"), "Apache-2.0", null, null),
        ];
        LicenseDecision[] decisions =
        [
            new(licenses[0].Package, true, "MIT", "allowed"),
            new(licenses[1].Package, true, "BSD-3-Clause", "Reviewed override."),
            new(licenses[2].Package, true, "Apache-2.0", "allowed"),
        ];

        var lines = NoticesWriter.Render(decisions, licenses).Split('\n');

        Assert.Equal("# Third-party notices", lines[0]);
        Assert.Equal(
            [
                "| Package | Version | License | Project |",
                "|---|---|---|---|",
                "| Alpha.Lib | 2.0.0 | BSD-3-Clause | https://example.com/alpha |",
                "| beta.lib | 3.0.0 | Apache-2.0 |  |",
                "| zeta.lib | 1.0.0 | MIT | https://example.com/zeta |",
            ],
            lines.Where(line => line.StartsWith('|')));
    }

    private static LicensePolicy LoadPolicy(TempDirectory temp, string overridesJson)
    {
        var allowed = Path.Combine(temp.Path, "allowed.json");
        var overrides = Path.Combine(temp.Path, "overrides.json");
        File.WriteAllText(allowed, AllowedJson);
        File.WriteAllText(overrides, overridesJson);
        return LicensePolicy.Load(allowed, overrides);
    }
}
