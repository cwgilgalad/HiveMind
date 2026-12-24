using HiveMind.Interop.Platform;

namespace HiveMind.Interop.Tests;

// No test here gets as far as a dialog (R120, R123): every call is refused before a thread starts.
// The UI tests open the real dialogs in CI.
public sealed class CommonFileDialogTests
{
    private static readonly (string Label, string Extension)[] _types =
        [("Registration entries", ".reg"), ("Comma-separated values", ".csv"), ("7-Zip archive", ".7z")];

    [Fact]
    public void Pick_NullArgument_Throws()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        Assert.Throws<ArgumentNullException>("suggestedName", () => { _ = CommonFileDialog.PickSaveAsync(0, null!, _types); });
        Assert.Throws<ArgumentNullException>("types", () => { _ = CommonFileDialog.PickSaveAsync(0, "Contoso", null!); });
        Assert.Throws<ArgumentNullException>("types", () => { _ = CommonFileDialog.PickOpenAsync(0, null!); });
    }

    [Fact]
    public void Pick_NoTypes_Throws()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        AssertRefused([]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Pick_EmptyLabel_Throws(string? label)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        AssertRefused([_types[0], (label!, ".csv")]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("reg")]
    [InlineData("*.reg")]
    [InlineData(".*")]
    [InlineData(".reg;*.exe")]
    [InlineData(".tar.gz")]
    [InlineData(".re g")]
    [InlineData(".reg\0")]
    [InlineData(".r\u00e9g")]
    public void Pick_BadExtension_Throws(string? extension)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        AssertRefused([_types[0], ("Label", extension!)]);
    }

    [Fact]
    public void Filters_OnePerType_InOrder_WithAStarPattern()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        Assert.Equal(
            [("Registration entries", "*.reg"), ("Comma-separated values", "*.csv"), ("7-Zip archive", "*.7z")],
            CommonFileDialog.Filters(_types));
    }

    private static void AssertRefused((string Label, string Extension)[] types)
    {
        Assert.Throws<ArgumentException>(nameof(types), () => { _ = CommonFileDialog.PickSaveAsync(0, "Contoso", types); });
        Assert.Throws<ArgumentException>(nameof(types), () => { _ = CommonFileDialog.PickOpenAsync(0, types); });
    }
}
