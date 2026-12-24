using HiveMind.Core.Registry;
using HiveMind.ViewModels.Commands;
using HiveMind.ViewModels.Favorites;
using HiveMind.ViewModels.Palette;

namespace HiveMind.ViewModels.Tests;

// The palette is called on the UI thread, as the view does. Every expected label comes from the
// en-US .resw or from CommandTable, never from an English literal (R122).
public sealed class CommandPaletteTests
{
    private static readonly RegistryPath _contoso = RegistryPath.ForRoot(RootKey.LocalMachine).Child("SOFTWARE").Child("Contoso");
    private static readonly RegistryPath _fabrikam = RegistryPath.ForRoot(RootKey.LocalMachine).Child("SOFTWARE").Child("Fabrikam");

    [Fact]
    public void FuzzyMatcher_PrefixBeatsWordStartBeatsSubsequence()
    {
        Assert.True(FuzzyMatcher.Score("tab", "Tab next") > FuzzyMatcher.Score("tab", "New tab"));
        Assert.True(FuzzyMatcher.Score("tab", "New tab") > FuzzyMatcher.Score("tab", "Toggle status bar"));
        Assert.Null(FuzzyMatcher.Score("tab", "Exit"));
    }

    [Fact]
    public void FuzzyMatcher_EmptyQuery_MatchesEverything_AndCaseIsIgnored()
    {
        Assert.Equal(0, FuzzyMatcher.Score("", "Exit"));
        Assert.Equal(0, FuzzyMatcher.Score("  ", "Exit"));
        Assert.Equal(3, FuzzyMatcher.Score("EXIT", "exit"));
    }

    [Fact]
    public async Task Palette_ListsCommandsWithGestures_AndFavorites()
    {
        using var t = new TestServices();
        var favorites = await NewFavoritesAsync(t);
        var contoso = await t.RunOnUiAsync(() =>
        {
            var added = favorites.Add(_contoso)!;
            favorites.Update(added with { Hotkey = 1 });
            return favorites.Items.Single();
        });
        var palette = await t.RunOnUiAsync(() => new CommandPaletteViewModel(_ => true, favorites, t.Services.Localize));

        var (first, selected) = await t.RunOnUiAsync(() =>
        {
            palette.Query = "New tab";
            return (palette.Results[0], palette.Selected);
        });

        Assert.Equal(EnUs.Get("Command_NewTab_Label"), first.Label);
        Assert.Equal(CommandTable.Get(CommandId.NewTab).Gesture?.ToString(), first.GestureText);
        Assert.Equal(CommandId.NewTab, first.Command);
        Assert.True(first.IsEnabled);
        Assert.Same(first, selected);

        var results = await t.RunOnUiAsync(() =>
        {
            palette.Query = "Contoso";
            return palette.Results;
        });

        var favorite = Assert.Single(results, r => r.Favorite is not null);
        Assert.Equal(contoso, favorite.Favorite);
        Assert.Null(favorite.Command);
        Assert.Equal("Contoso", favorite.Label);
        Assert.Equal("Ctrl+1", favorite.GestureText);
    }

    [Fact]
    public async Task Palette_LeavesOutCommandsNotInThePalette()
    {
        using var t = new TestServices();
        var favorites = await NewFavoritesAsync(t);
        var results = await t.RunOnUiAsync(() => new CommandPaletteViewModel(_ => true, favorites, t.Services.Localize).Results);

        Assert.DoesNotContain(results, r => r.Command == CommandId.CommandPalette);
        Assert.DoesNotContain(results, r => r.Command == CommandId.Favorite1);
        foreach (var definition in CommandTable.All.Where(d => d.InPalette))
        {
            Assert.Single(results, r => r.Command == definition.Id);
        }
    }

    [Fact]
    public async Task Palette_DisabledCommand_IsShownDisabled()
    {
        using var t = new TestServices();
        var favorites = await NewFavoritesAsync(t);
        var palette = await t.RunOnUiAsync(() => new CommandPaletteViewModel(id => id != CommandId.NewTab, favorites, t.Services.Localize));

        var (results, selected) = await t.RunOnUiAsync(() =>
        {
            palette.Query = "New tab";
            return (palette.Results, palette.Selected);
        });

        var newTab = Assert.Single(results, r => r.Command == CommandId.NewTab);
        Assert.False(newTab.IsEnabled);
        Assert.NotSame(newTab, selected);
        Assert.Equal(results.FirstOrDefault(r => r.IsEnabled), selected);
    }

    [Fact]
    public async Task Palette_TiesAreBrokenByLabel()
    {
        using var t = new TestServices();
        var favorites = await NewFavoritesAsync(t);
        var labels = await t.RunOnUiAsync(() =>
            new CommandPaletteViewModel(_ => true, favorites, t.Services.Localize).Results.Select(r => r.Label).ToList());

        Assert.Equal(labels.OrderBy(l => l, StringComparer.CurrentCultureIgnoreCase), labels);
    }

    [Fact]
    public async Task Palette_Refresh_PicksUpANewFavorite_AndANewCommandState()
    {
        using var t = new TestServices();
        var favorites = await NewFavoritesAsync(t);
        var newTabEnabled = true;
        var palette = await t.RunOnUiAsync(() => new CommandPaletteViewModel(id => id != CommandId.NewTab || newTabEnabled, favorites, t.Services.Localize));

        var (before, after) = await t.RunOnUiAsync(() =>
        {
            favorites.Add(_fabrikam);
            newTabEnabled = false;
            var stale = palette.Results;
            palette.Refresh();
            return (stale, palette.Results);
        });

        Assert.DoesNotContain(before, r => r.Favorite is not null);
        Assert.True(before.Single(r => r.Command == CommandId.NewTab).IsEnabled);
        Assert.Equal("Fabrikam", Assert.Single(after, r => r.Favorite is not null).Label);
        Assert.False(after.Single(r => r.Command == CommandId.NewTab).IsEnabled);
    }

    private static Task<FavoritesViewModel> NewFavoritesAsync(TestServices t)
    {
        var s = t.Services;
        return t.RunOnUiAsync(() => new FavoritesViewModel(s.Favorites, s.Audit, s.Notices, s.FileDialogs, s.Dispatcher, s.Localize));
    }
}
