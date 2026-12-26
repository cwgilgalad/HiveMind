using HiveMind.ViewModels.Commands;

namespace HiveMind.ViewModels.Tests;

public sealed class MenuTableTests
{
    [Fact]
    public void All_IsTheSevenMenusInOrder() =>
        Assert.Equal(
            ["File", "Edit", "View", "Go", "Favorites", "Tools", "Help"],
            MenuTable.All.Select(menu => menu.Name));

    [Fact]
    public void All_HoldsEveryCommandOnce_ExceptTheFavoriteHotkeys()
    {
        var expected = CommandTable.All.Where(command => command.Id is < CommandId.Favorite1 or > CommandId.Favorite9);

        Assert.Equal(expected, MenuTable.All.SelectMany(menu => Commands(menu.Entries)));
    }

    [Fact]
    public void All_CommandsSitInTheMenuAndSubmenuTheCommandTableNames() =>
        Assert.All(MenuTable.All, menu =>
        {
            Assert.All(Commands(menu.Entries), command => Assert.Equal(menu.Name, command.Menu));
            Assert.All(menu.Entries.OfType<MenuCommand>(), entry => Assert.Null(entry.Command.Submenu));
            Assert.All(menu.Entries.OfType<MenuSubmenu>(), submenu =>
            {
                Assert.NotEmpty(submenu.Commands);
                Assert.All(submenu.Commands, entry => Assert.Equal(EnUs.Get(submenu.LabelKey), entry.Command.Submenu));
            });
        });

    // One line per menu: a command's id, a submenu's key in brackets, | for a separator, * for the favorites.
    [Theory]
    [InlineData("File", "NewTab CloseTab | Export [Menu_ExportAs_Label] | Exit")]
    [InlineData("Edit", "CopyPath [Menu_CopyPathAs_Label]")]
    [InlineData("View", "ToggleInspector ToggleStatusBar ToggleExpertMode | Columns Font [Menu_Density_Label] [Menu_Theme_Label]"
        + " | [Menu_RegistryView_Label] | ExpandAllBelow Refresh")]
    [InlineData("Go", "Back Forward Parent | AddressBar CommandPalette | NextTab PreviousTab | [Menu_Sources_Label]")]
    [InlineData("Favorites", "AddFavorite RemoveFavorite OrganizeFavorites | ImportRegeditFavorites | *")]
    [InlineData("Tools", "Settings")]
    [InlineData("Help", "KeyboardShortcuts ShowTipsAgain HelpTopics | About")]
    public void Entries_AreGroupedAsTheMockupsShow(string name, string expected) =>
        Assert.Equal(expected, string.Join(' ', MenuTable.All.Single(menu => menu.Name == name).Entries.Select(Describe)));

    [Fact]
    public void Entries_NoSeparatorIsFirstLastOrDoubled() =>
        Assert.All(MenuTable.All, menu =>
        {
            Assert.IsNotType<MenuSeparator>(menu.Entries[0]);
            Assert.IsNotType<MenuSeparator>(menu.Entries[^1]);
            Assert.DoesNotContain(
                menu.Entries.Zip(menu.Entries.Skip(1)), pair => pair is { First: MenuSeparator, Second: MenuSeparator });
        });

    [Fact]
    public void Keys_AllExistInEnUs()
    {
        var keys = MenuTable.All.SelectMany(menu =>
            menu.Entries.OfType<MenuSubmenu>().Select(submenu => submenu.LabelKey).Append(menu.LabelKey).Append(menu.AccessKeyKey));

        Assert.All(keys, key => Assert.True(EnUs.Has(key), key));
        Assert.All(MenuTable.All, menu => Assert.Equal(
            ($"Menu_{menu.Name}_Label", $"Menu_{menu.Name}_AccessKey"), (menu.LabelKey, menu.AccessKeyKey)));
    }

    [Fact]
    public void AccessKeys_AreOneLetterEach_AndUnique()
    {
        var accessKeys = MenuTable.All.Select(menu => EnUs.Get(menu.AccessKeyKey)).ToList();

        Assert.All(accessKeys, key => Assert.True(key.Length == 1 && char.IsAsciiLetterUpper(key[0]), key));
        Assert.Distinct(accessKeys);
    }

    private static IEnumerable<CommandDefinition> Commands(IEnumerable<MenuEntry> entries) =>
        entries.SelectMany(entry => entry switch
        {
            MenuCommand command => [command.Command],
            MenuSubmenu submenu => submenu.Commands.Select(command => command.Command),
            _ => Enumerable.Empty<CommandDefinition>(),
        });

    private static string Describe(MenuEntry entry) => entry switch
    {
        MenuCommand command => command.Command.Id.ToString(),
        MenuSubmenu submenu => $"[{submenu.LabelKey}]",
        MenuSeparator => "|",
        MenuFavorites => "*",
        _ => throw new ArgumentOutOfRangeException(nameof(entry), entry, "Not a kind of entry this test knows."),
    };
}
