using System.Text.Json;
using HiveMind.Testing;

namespace HiveMind.Policy.Tests;

public sealed class LicenseFilesPolicyTests
{
    // Spec section 8.3 and the plan's global constraints: exactly these licences are allowed.
    [Fact]
    public void AllowedLicenses_MatchSpecExactly()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(RepoFiles.Path("eng/licenses/allowed.json")));

        var allowed = document.RootElement.GetProperty("allowed").EnumerateArray().Select(item => item.GetString());

        Assert.Equal(["MIT", "Apache-2.0", "BSD-2-Clause", "BSD-3-Clause", "ISC", "Zlib"], allowed);
    }

    // R70: the owner approved exactly these overrides. A new one needs the owner's review first
    // (handoff section 7), so adding one also means changing this list.
    [Fact]
    public void Overrides_AreTheOwnerApprovedPackages()
    {
        var ids = ReadOverrides().Select(item => item.GetProperty("id").GetString()).Order(StringComparer.Ordinal);

        Assert.Equal(
            [
                "Microsoft.Web.WebView2",
                "Microsoft.Windows.SDK.BuildTools",
                "Microsoft.Windows.SDK.BuildTools.MSIX",
                "Microsoft.Windows.SDK.Win32Docs",
                "Microsoft.Windows.SDK.Win32Metadata",
                "Microsoft.Windows.WDK.Win32Metadata",
                "Microsoft.WindowsAppSDK.Base",
                "Microsoft.WindowsAppSDK.Foundation",
                "Microsoft.WindowsAppSDK.InteractiveExperiences",
                "Microsoft.WindowsAppSDK.WinUI",
            ],
            ids);
    }

    // R70: every override is pinned to one version, so each package update is reviewed again.
    [Fact]
    public void Overrides_PinExactVersions() =>
        Assert.All(ReadOverrides(), item =>
        {
            var version = item.GetProperty("version").GetString();
            Assert.False(
                string.IsNullOrWhiteSpace(version) || version.Contains('*', StringComparison.Ordinal),
                $"The override for {item.GetProperty("id").GetString()} needs an exact version, not '{version}'.");
        });

    // Proprietary binaries that must never reach a release (spec 7.13, spec 8.3).
    [Theory]
    [InlineData("offreg.dll")]
    [InlineData("KernelTraceControl.dll")]
    [InlineData("KernelTraceControl.Win61.dll")]
    [InlineData("msdia140.dll")]
    public void ForbiddenBinaries_ContainProprietaryRuntimeHelpers(string fileName) =>
        Assert.Contains(fileName, RepoFiles.ReadLines("eng/licenses/forbidden-binaries.txt").Select(line => line.Trim()));

    private static List<JsonElement> ReadOverrides()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(RepoFiles.Path("eng/licenses/overrides.json")));
        return document.RootElement.GetProperty("overrides").EnumerateArray().Select(item => item.Clone()).ToList();
    }
}
