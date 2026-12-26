using HiveMind.ViewModels.Address;

namespace HiveMind.ViewModels.Tests;

public sealed class BreadcrumbOverflowTests
{
    private const double Button = 30;

    [Theory]
    [InlineData(300, 0)] // Everything fits, to the last pixel.
    [InlineData(299, 1)] // One level makes room for the button too.
    [InlineData(230, 1)]
    [InlineData(229, 2)]
    [InlineData(130, 2)]
    [InlineData(129, 2)] // The last level always stays.
    [InlineData(0, 2)]
    public void CountHidden_HidesTheFirstLevels_UntilTheRestAndTheButtonFit(double available, int expected) =>
        Assert.Equal(expected, BreadcrumbOverflow.CountHidden([100, 100, 100], available, Button));

    [Fact]
    public void CountHidden_CountsTheButton()
    {
        // Without the button, hiding the first level would do.
        Assert.Equal(2, BreadcrumbOverflow.CountHidden([20, 100, 100], 210, Button));
    }

    [Theory]
    [InlineData(200)]
    [InlineData(10)]
    [InlineData(-5)]
    public void CountHidden_OneLevel_NeverHidesIt(double available) =>
        Assert.Equal(0, BreadcrumbOverflow.CountHidden([100], available, Button));

    [Fact]
    public void CountHidden_NoLevels_HidesNothing() => Assert.Equal(0, BreadcrumbOverflow.CountHidden([], 0, Button));

    [Fact]
    public void CountHidden_AVeryDeepPath_KeepsWhatFits()
    {
        // 512 levels is the registry's limit.
        var widths = Enumerable.Repeat(10d, 512).ToArray();

        Assert.Equal(512 - 7, BreadcrumbOverflow.CountHidden(widths, 100, Button));
    }
}
