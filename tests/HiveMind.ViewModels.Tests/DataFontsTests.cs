using HiveMind.Core.Storage;
using HiveMind.ViewModels.Settings;

namespace HiveMind.ViewModels.Tests;

public sealed class DataFontsTests
{
    private static readonly string[] _list =
        ["Cascadia Mono, Consolas", "Cascadia Mono", "Consolas", "Courier New", "Lucida Console"];

    [Fact]
    public void Choices_StartWithTheDefault()
    {
        var choices = DataFonts.Choices(new HiveMindSettings().DataFontFamily);

        Assert.Equal(_list, choices);
        Assert.Equal(new HiveMindSettings().DataFontFamily, choices[0]);
    }

    [Theory]
    [InlineData("Consolas")]
    [InlineData("consolas")]
    public void Choices_AFontInTheList_IsNotAddedAgain(string current)
    {
        var choices = DataFonts.Choices(current);

        Assert.Equal(_list.Length, choices.Count);
        Assert.Contains(current, choices); // As it is stored, so the picker finds it.
    }

    [Fact]
    public void Choices_AnotherFont_ComesLast() => Assert.Equal([.. _list, "Fira Code"], DataFonts.Choices("Fira Code"));
}
