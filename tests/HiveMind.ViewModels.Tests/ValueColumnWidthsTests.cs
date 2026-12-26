using HiveMind.Core.Storage;
using HiveMind.ViewModels.Values;

namespace HiveMind.ViewModels.Tests;

public sealed class ValueColumnWidthsTests
{
    [Theory]
    [InlineData(ValueColumn.Name, 200)]
    [InlineData(ValueColumn.Type, 140)]
    [InlineData(ValueColumn.Data, 400)]
    [InlineData(ValueColumn.Decoded, 240)]
    [InlineData(ValueColumn.Size, 90)]
    [InlineData(ValueColumn.LastWrite, 170)]
    public void NothingSaved_IsTheDefault(ValueColumn column, double expected)
    {
        Assert.Equal(expected, ValueColumnWidths.Default(column));
        Assert.Equal(expected, ValueColumnWidths.For(HiveMindSettings.Default, column));
    }

    [Theory]
    [InlineData(ValueColumnWidths.Min)]
    [InlineData(123.5)]
    [InlineData(ValueColumnWidths.Max)]
    public void ASavedWidth_IsUsed(double saved) =>
        Assert.Equal(saved, ValueColumnWidths.For(With(ValueColumn.Type, saved), ValueColumn.Type));

    // The settings file is the user's to edit.
    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(-5)]
    [InlineData(0)]
    [InlineData(47.9)]
    [InlineData(2000.1)]
    [InlineData(1e300)]
    public void AWidthOutOfRange_IsTheDefault(double saved) =>
        Assert.Equal(140, ValueColumnWidths.For(With(ValueColumn.Type, saved), ValueColumn.Type));

    [Fact]
    public void Save_KeepsTheOtherColumns_AndResetDropsOne()
    {
        var settings = ValueColumnWidths.With(With(ValueColumn.Type, 100), ValueColumn.Name, 300);
        Assert.Equal(100, ValueColumnWidths.For(settings, ValueColumn.Type));
        Assert.Equal(300, ValueColumnWidths.For(settings, ValueColumn.Name));
    }

    private static HiveMindSettings With(ValueColumn column, double width) =>
        ValueColumnWidths.With(HiveMindSettings.Default, column, width);
}
