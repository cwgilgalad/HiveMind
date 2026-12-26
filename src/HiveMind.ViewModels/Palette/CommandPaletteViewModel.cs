using CommunityToolkit.Mvvm.ComponentModel;
using HiveMind.Core.Storage;
using HiveMind.ViewModels.Commands;
using HiveMind.ViewModels.Favorites;

namespace HiveMind.ViewModels.Palette;

/// <summary>
/// The command palette (NAV-11, Ctrl+Shift+P): every palette command and every favorite, filtered
/// and ordered by <see cref="FuzzyMatcher"/> as the user types.
/// </summary>
/// <remarks>
/// Call every member on the UI thread. The palette does no I/O and starts no background work
/// (R72). Labels come through the localize function (R122); whether a command can run comes from
/// the shell (R127).
/// </remarks>
public sealed class CommandPaletteViewModel : ObservableObject
{
    // The command each favorite hotkey runs, indexed by hotkey - 1.
    private static readonly CommandId[] _favoriteCommands =
    [
        CommandId.Favorite1,
        CommandId.Favorite2,
        CommandId.Favorite3,
        CommandId.Favorite4,
        CommandId.Favorite5,
        CommandId.Favorite6,
        CommandId.Favorite7,
        CommandId.Favorite8,
        CommandId.Favorite9,
    ];

    private readonly Func<CommandId, bool> _canExecute;
    private readonly FavoritesViewModel _favorites;
    private readonly Func<string, string> _localize;
    private string _query = string.Empty;
    private IReadOnlyList<PaletteItem> _results = [];
    private PaletteItem? _selected;

    /// <summary>Creates the palette and lists every item for the empty query.</summary>
    /// <param name="canExecute">Whether a command can run now; a command it refuses is shown disabled.</param>
    /// <param name="favorites">The favorites the palette lists.</param>
    /// <param name="localize">Returns the text for a <c>.resw</c> key.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public CommandPaletteViewModel(Func<CommandId, bool> canExecute, FavoritesViewModel favorites, Func<string, string> localize)
    {
        ArgumentNullException.ThrowIfNull(canExecute);
        ArgumentNullException.ThrowIfNull(favorites);
        ArgumentNullException.ThrowIfNull(localize);
        _canExecute = canExecute;
        _favorites = favorites;
        _localize = localize;
        Refresh();
    }

    /// <summary>What the user typed. Null is stored as an empty string; a change rebuilds <see cref="Results"/>.</summary>
    public string Query
    {
        get => _query;
        set
        {
            if (SetProperty(ref _query, value ?? string.Empty))
            {
                Refresh();
            }
        }
    }

    /// <summary>The items matching <see cref="Query"/>, best first. Replaced as a whole on each rebuild.</summary>
    public IReadOnlyList<PaletteItem> Results
    {
        get => _results;
        private set => SetProperty(ref _results, value);
    }

    /// <summary>The item Enter acts on. Each rebuild sets it to the first enabled result, or null.</summary>
    public PaletteItem? Selected
    {
        get => _selected;
        set => SetProperty(ref _selected, value);
    }

    /// <summary>
    /// Rebuilds <see cref="Results"/> for the current <see cref="Query"/>, reading command states
    /// and favorites afresh. The shell calls this each time the palette opens.
    /// </summary>
    public void Refresh()
    {
        var commands = CommandTable.All
            .Where(c => c.InPalette)
            .Select(c => new PaletteItem(_localize(c.LabelKey), c.Gesture?.ToString(), c.Id, null, _canExecute(c.Id)));
        var favorites = _favorites.Items
            .Select(f => new PaletteItem(f.Name, FavoriteGesture(f), null, f, true));

        var results = commands
            .Concat(favorites)
            .Select(item => (Item: item, Score: FuzzyMatcher.Score(_query, item.Label)))
            .Where(scored => scored.Score is not null)
            .OrderByDescending(scored => scored.Score)
            .ThenBy(scored => scored.Item.Label, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(scored => scored.Item.Command is null)
            .ThenBy(scored => scored.Item.Command)
            .ThenBy(scored => scored.Item.Favorite?.Path, StringComparer.OrdinalIgnoreCase)
            .Select(scored => scored.Item)
            .ToList();

        Results = results;
        Selected = results.FirstOrDefault(item => item.IsEnabled);
    }

    private static string? FavoriteGesture(Favorite favorite) =>
        favorite.Hotkey is int hotkey && hotkey >= 1 && hotkey <= _favoriteCommands.Length
            ? CommandTable.Get(_favoriteCommands[hotkey - 1]).Gesture?.ToString()
            : null;
}
