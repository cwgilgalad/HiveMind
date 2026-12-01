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

    // Proprietary binaries that must never reach a release (spec 7.13, spec 8.3).
    [Theory]
    [InlineData("offreg.dll")]
    [InlineData("KernelTraceControl.dll")]
    [InlineData("KernelTraceControl.Win61.dll")]
    [InlineData("msdia140.dll")]
    public void ForbiddenBinaries_ContainProprietaryRuntimeHelpers(string fileName) =>
        Assert.Contains(fileName, RepoFiles.ReadLines("eng/licenses/forbidden-binaries.txt").Select(line => line.Trim()));
}
