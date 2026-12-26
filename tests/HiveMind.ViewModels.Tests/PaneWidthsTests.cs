using HiveMind.ViewModels.Shell;
using HiveMind.ViewModels.Values;

namespace HiveMind.ViewModels.Tests;

public sealed class PaneWidthsTests
{
    [Fact]
    public void Fit_EnoughRoom_KeepsTheSavedWidths() =>
        Assert.Equal((300, 350), PaneWidths.Fit(1280, 300, 350, showInspector: true));

    [Fact]
    public void Fit_TooNarrow_ShrinksTheInspectorFirst()
    {
        // 900 - 240 for the values - 16 for the splitters leaves 644.
        Assert.Equal((320, 324), PaneWidths.Fit(900, 320, 400, showInspector: true));
    }

    [Fact]
    public void Fit_InspectorAtItsMinimum_ThenShrinksTheTree()
    {
        // 700 - 240 - 16 leaves 444: 200 for the inspector, 244 for the tree.
        Assert.Equal((244, 200), PaneWidths.Fit(700, 320, 320, showInspector: true));
    }

    [Fact]
    public void Fit_TheSmallestWindow_AllThreeFit()
    {
        var (tree, inspector) = PaneWidths.Fit(640, 320, 320, showInspector: true);

        Assert.Equal((184, 200), (tree, inspector));
        Assert.True(tree >= PaneWidths.MinTree);
        Assert.True(640 - tree - inspector - (2 * PaneWidths.SplitterWidth) >= PaneWidths.MinValues);
    }

    [Fact]
    public void Fit_InspectorHidden_TakesNoRoom()
    {
        Assert.Equal((392, 0), PaneWidths.Fit(640, 500, 320, showInspector: false));
        Assert.Equal((320, 0), PaneWidths.Fit(640, 320, 320, showInspector: false));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-100)]
    [InlineData(double.NaN)]
    [InlineData(300)]
    public void Fit_NoRoomAtAll_StopsAtTheMinimums(double available) =>
        Assert.Equal((PaneWidths.MinTree, PaneWidths.MinInspector), PaneWidths.Fit(available, 320, 320, showInspector: true));

    // The default window, and the narrow one of a 1024-pixel screen: part of the Data column shows in both.
    [Theory]
    [InlineData(1264, 340)]
    [InlineData(1008, 80)]
    public void Fit_TheDefaults_LeaveRoomForTheData(double available, double data)
    {
        var (tree, inspector) = PaneWidths.Fit(available, PaneWidths.Default, PaneWidths.Default, showInspector: true);
        var values = available - tree - inspector - (2 * PaneWidths.SplitterWidth);

        Assert.True(values - ValueColumnWidths.Default(ValueColumn.Name) - ValueColumnWidths.Default(ValueColumn.Type) >= data);
    }

    // The session file is the user's to edit.
    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1e300)]
    public void Fit_ABadSavedWidth_IsTheDefault(double saved) =>
        Assert.Equal((PaneWidths.Default, PaneWidths.Default), PaneWidths.Fit(1600, saved, saved, showInspector: true));

    [Fact]
    public void Limit_StopsAPaneWhereTheOthersNeedTheRoom()
    {
        // 1000 - 240 - 16 - 300 leaves 444 for the tree.
        Assert.Equal(444, PaneWidths.Limit(1000, 900, PaneWidths.MinTree, other: 300, showInspector: true));
        Assert.Equal(752, PaneWidths.Limit(1000, 900, PaneWidths.MinTree, other: 0, showInspector: false));
        Assert.Equal(PaneWidths.MinTree, PaneWidths.Limit(1000, 10, PaneWidths.MinTree, other: 300, showInspector: true));
    }
}
