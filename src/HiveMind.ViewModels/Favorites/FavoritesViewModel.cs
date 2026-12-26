using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using HiveMind.Core.Audit;
using HiveMind.Core.Journal;
using HiveMind.Core.Registry;
using HiveMind.Core.Storage;
using HiveMind.ViewModels.Services;

namespace HiveMind.ViewModels.Favorites;

/// <summary>
/// The user's favorite keys (NAV-06): adding, removing and editing them, the regedit import and
/// the JSON export and import.
/// </summary>
/// <remarks>
/// Call every member on the UI thread. <see cref="Items"/> changes only there, and only after the
/// save that makes the change has succeeded; a save that fails leaves it as it was and shows an
/// error. Registry reads, the export and import files and the journal are handled on the thread
/// pool (R72), and their results come back through the dispatcher. Every shown text comes from
/// <c>localize</c> (R122).
/// </remarks>
public sealed class FavoritesViewModel : ObservableObject
{
    /// <summary>The largest file <see cref="ImportJsonAsync"/> reads (R142).</summary>
    public const int MaxImportBytes = 4 * 1024 * 1024;

    private const string ExportFileName = "favorites.json";
    private const string JsonExtension = ".json";

    private static readonly UTF8Encoding _utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly FavoritesStore _store;
    private readonly IAuditSink _audit;
    private readonly INotificationService _notices;
    private readonly IFileDialogs _dialogs;
    private readonly IUiDispatcher _dispatcher;
    private readonly Func<string, string> _localize;

    /// <summary>Shows the store's favorites in <see cref="Items"/>, loading them if nothing has yet.</summary>
    /// <param name="store">Where the favorites are saved.</param>
    /// <param name="audit">The journal that records exports and imports.</param>
    /// <param name="notices">Where outcomes and errors are shown.</param>
    /// <param name="dialogs">The save and open dialogs for the JSON export and import.</param>
    /// <param name="dispatcher">The UI thread.</param>
    /// <param name="localize">Looks up a shown text by its <c>.resw</c> key.</param>
    public FavoritesViewModel(
        FavoritesStore store,
        IAuditSink audit,
        INotificationService notices,
        IFileDialogs dialogs,
        IUiDispatcher dispatcher,
        Func<string, string> localize)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(notices);
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(localize);
        _store = store;
        _audit = audit;
        _notices = notices;
        _dialogs = dialogs;
        _dispatcher = dispatcher;
        _localize = localize;
        Items = new ObservableCollection<Favorite>(store.Current);
    }

    /// <summary>The favorites, in the user's order.</summary>
    public ObservableCollection<Favorite> Items { get; }

    /// <summary>
    /// Makes <see cref="Items"/> equal to what the store holds, which another window may have changed.
    /// When they are equal already, nothing changes.
    /// </summary>
    public void Reload()
    {
        var current = _store.Current;
        if (Items.SequenceEqual(current))
        {
            return;
        }

        Items.Clear();
        foreach (var favorite in current)
        {
            Items.Add(favorite);
        }
    }

    /// <summary>
    /// Adds a favorite for a key, named after the key unless a name is given. A key that is already
    /// a favorite is not added twice.
    /// </summary>
    /// <param name="path">The key.</param>
    /// <param name="name">The favorite's name, or <see langword="null"/> for the key's name.</param>
    /// <returns>
    /// The new favorite, or the one that already has this key; <see langword="null"/> when the save
    /// failed, which shows an error.
    /// </returns>
    public Favorite? Add(RegistryPath path, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (ForKey(path) is { } existing)
        {
            return existing;
        }

        var favorite = new Favorite(NewId(), name ?? path.Leaf, PathFormatter.Format(path, PathFormat.Full), null, null, null, null);
        if (!TrySave([.. Items, favorite]))
        {
            return null;
        }

        Items.Add(favorite);
        return favorite;
    }

    /// <summary>Removes a favorite. An unknown id does nothing.</summary>
    /// <param name="id">The favorite's id.</param>
    public void Remove(string id)
    {
        var index = IndexOf(id);
        if (index < 0)
        {
            return;
        }

        var favorites = Items.ToList();
        favorites.RemoveAt(index);
        if (TrySave(favorites))
        {
            Items.RemoveAt(index);
        }
    }

    /// <summary>Replaces the favorite with the same id. An unknown id does nothing.</summary>
    /// <param name="favorite">The favorite as it should be.</param>
    /// <exception cref="ArgumentException">
    /// The favorite's hotkey is outside 1 to 9 or another favorite has it, or its name or path is
    /// empty; <see cref="Items"/> stays as it was.
    /// </exception>
    public void Update(Favorite favorite)
    {
        ArgumentNullException.ThrowIfNull(favorite);
        var index = IndexOf(favorite.Id);
        if (index < 0)
        {
            return;
        }

        var favorites = Items.ToList();
        favorites[index] = favorite;
        if (TrySave(favorites))
        {
            Items[index] = favorite;
        }
    }

    /// <summary>The favorite with a hotkey (Ctrl+1 to Ctrl+9).</summary>
    /// <param name="hotkey">The hotkey's number.</param>
    /// <returns>The favorite, or <see langword="null"/> when none has that hotkey.</returns>
    public Favorite? ForHotkey(int hotkey) => Items.FirstOrDefault(f => f.Hotkey == hotkey);

    /// <summary>Returns the favorite for a key, whatever form or case its path was saved in.</summary>
    /// <param name="path">The key.</param>
    /// <returns>The first favorite with that key, or <see langword="null"/>.</returns>
    public Favorite? ForKey(RegistryPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var fullPath = PathFormatter.Format(path, PathFormat.Full);
        return Items.FirstOrDefault(f => string.Equals(FullForm(f.Path), fullPath, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Adds regedit's favorites that aren't favorites yet, journals the import when it added any,
    /// and shows one notice with what it added and skipped.
    /// </summary>
    /// <param name="source">The registry to read regedit's favorites from.</param>
    /// <returns>A task that completes when the import has finished.</returns>
    public async Task ImportRegeditAsync(IRegistrySource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        IReadOnlyList<Favorite> imported;
        int skipped;
        try
        {
            (imported, skipped) = await Task.Run(() => RegeditFavoritesImporter.Read(source)).ConfigureAwait(false);
        }
        catch (RegistrySourceException ex)
        {
            await _dispatcher.RunAsync(() => ShowError("Favorites_RegeditReadFailed", ex)).ConfigureAwait(false);
            return;
        }

        var added = await _dispatcher.RunAsync(() => Merge(imported)).ConfigureAwait(false);
        if (added is not { } count)
        {
            return;
        }

        if (count > 0)
        {
            var details = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["source"] = "regedit",
                ["added"] = Invariant(count),
                ["skipped"] = Invariant(skipped),
            };
            await Task.Run(() => _audit.Record(
                JournalAction.Configuration,
                new JournalBody(AuditKinds.FavoritesImported, Target: RegeditFavoritesImporter.FavoritesKey, Details: details))).ConfigureAwait(false);
        }

        await _dispatcher.RunAsync(() => ShowRegeditOutcome(imported.Count, count, skipped)).ConfigureAwait(false);
    }

    /// <summary>
    /// Saves the favorites to a JSON file the user picks, and journals the export as data movement.
    /// </summary>
    /// <returns>A task that completes when the export has finished or the user cancelled.</returns>
    public async Task ExportJsonAsync()
    {
        var path = await _dialogs.PickSaveFileAsync(ExportFileName, [JsonFileType()]).ConfigureAwait(false);
        if (path is null)
        {
            return;
        }

        var favorites = await _dispatcher.RunAsync(() => Items.ToList()).ConfigureAwait(false);
        try
        {
            await Task.Run(() => File.WriteAllText(path, _store.ExportJson(favorites), _utf8)).ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            await _dispatcher.RunAsync(() => ShowError("Favorites_ExportFailed", ex)).ConfigureAwait(false);
            return;
        }
        catch (UnauthorizedAccessException ex)
        {
            await _dispatcher.RunAsync(() => ShowError("Favorites_ExportFailed", ex)).ConfigureAwait(false);
            return;
        }

        var details = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["scope"] = "favorites",
            ["count"] = Invariant(favorites.Count),
            ["format"] = "json",
            ["destination"] = path,
        };
        await Task.Run(() => _audit.Record(JournalAction.DataMovement, new JournalBody(AuditKinds.ExportFavorites, Details: details))).ConfigureAwait(false);
        await _dispatcher.RunAsync(() => ShowCount(NoticeSeverity.Success, favorites.Count, "Favorites_ExportedOne", "Favorites_Exported")).ConfigureAwait(false);
    }

    /// <summary>
    /// Adds the favorites in a JSON file the user picks that aren't favorites yet, and journals the
    /// import when it added any. The file is not trusted (R142): one over
    /// <see cref="MaxImportBytes"/> is not read, and one the store refuses adds nothing.
    /// </summary>
    /// <returns>A task that completes when the import has finished or the user cancelled.</returns>
    public async Task ImportJsonAsync()
    {
        var path = await _dialogs.PickOpenFileAsync([JsonFileType()]).ConfigureAwait(false);
        if (path is null)
        {
            return;
        }

        string? text;
        try
        {
            text = await Task.Run(() => ReadImportFile(path)).ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            await _dispatcher.RunAsync(() => ShowError("Favorites_ImportReadFailed", ex)).ConfigureAwait(false);
            return;
        }
        catch (UnauthorizedAccessException ex)
        {
            await _dispatcher.RunAsync(() => ShowError("Favorites_ImportReadFailed", ex)).ConfigureAwait(false);
            return;
        }

        if (text is null)
        {
            await _dispatcher.RunAsync(() => Show(NoticeSeverity.Warning, _localize("Favorites_ImportTooBig"))).ConfigureAwait(false);
            return;
        }

        IReadOnlyList<Favorite> imported;
        try
        {
            imported = await Task.Run(() => _store.ImportJson(text)).ConfigureAwait(false);
        }
        catch (FormatException)
        {
            await _dispatcher.RunAsync(() => Show(NoticeSeverity.Warning, _localize("Favorites_ImportNotFavorites"))).ConfigureAwait(false);
            return;
        }

        var added = await _dispatcher.RunAsync(() => Merge(imported)).ConfigureAwait(false);
        if (added is not { } count)
        {
            return;
        }

        if (count > 0)
        {
            var details = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["source"] = "json",
                ["added"] = Invariant(count),
            };
            await Task.Run(() => _audit.Record(
                JournalAction.Configuration,
                new JournalBody(AuditKinds.FavoritesImported, Target: path, Details: details))).ConfigureAwait(false);
        }

        await _dispatcher.RunAsync(() =>
        {
            if (count == 0)
            {
                Show(NoticeSeverity.Info, _localize("Favorites_ImportedNone"));
            }
            else
            {
                ShowCount(NoticeSeverity.Success, count, "Favorites_ImportedOne", "Favorites_Imported");
            }
        }).ConfigureAwait(false);
    }

    // Thread pool. The file's text, or null when it is too big to be a favorites file.
    private static string? ReadImportFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaxImportBytes)
        {
            return null;
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    // A path in its full form, for comparing favorites; text that isn't a path stays as it is.
    private static string FullForm(string path) =>
        PathParser.ParseSaved(path) is { } parsed ? PathFormatter.Format(parsed.Key, PathFormat.Full) : path;

    private static string NewId() => Guid.NewGuid().ToString("N");

    private static string Invariant(int count) => count.ToString(CultureInfo.InvariantCulture);

    private int IndexOf(string id)
    {
        for (var i = 0; i < Items.Count; i++)
        {
            if (string.Equals(Items[i].Id, id, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    // Saves the whole list. The store's ArgumentException for a list it refuses propagates.
    private bool TrySave(IReadOnlyList<Favorite> favorites)
    {
        try
        {
            _store.Save(favorites);
            return true;
        }
        catch (IOException ex)
        {
            ShowError("Favorites_SaveFailed", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            ShowError("Favorites_SaveFailed", ex);
        }

        return false;
    }

    // Appends each imported favorite whose key isn't a favorite yet (or earlier in the import),
    // with a new id when its id is taken and without its hotkey when another favorite has it, in
    // one save. Returns how many it added, or null when the save failed.
    private int? Merge(IReadOnlyList<Favorite> imported)
    {
        var favorites = Items.ToList();
        var paths = new HashSet<string>(favorites.Select(f => FullForm(f.Path)), StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<string>(favorites.Select(f => f.Id), StringComparer.Ordinal);
        var hotkeys = new HashSet<int>(favorites.Select(f => f.Hotkey).OfType<int>());
        var added = new List<Favorite>();
        foreach (var candidate in imported)
        {
            if (!paths.Add(FullForm(candidate.Path)))
            {
                continue;
            }

            var favorite = candidate;
            while (!ids.Add(favorite.Id))
            {
                favorite = favorite with { Id = NewId() };
            }

            if (favorite.Hotkey is { } hotkey && !hotkeys.Add(hotkey))
            {
                favorite = favorite with { Hotkey = null };
            }

            added.Add(favorite);
        }

        if (added.Count == 0)
        {
            return 0;
        }

        if (!TrySave([.. favorites, .. added]))
        {
            return null;
        }

        foreach (var favorite in added)
        {
            Items.Add(favorite);
        }

        return added.Count;
    }

    private void ShowRegeditOutcome(int found, int added, int skipped)
    {
        if (found == 0 && skipped == 0)
        {
            Show(NoticeSeverity.Info, _localize("Favorites_RegeditNone"));
        }
        else if (added == 0)
        {
            Show(NoticeSeverity.Info, _localize(skipped == 0 ? "Favorites_RegeditAlreadyHere" : "Favorites_RegeditNothingImported"));
        }
        else
        {
            var key = (added, skipped) switch
            {
                (1, 0) => "Favorites_RegeditImportedOne",
                (1, 1) => "Favorites_RegeditImportedOneSkippedOne",
                (1, _) => "Favorites_RegeditImportedOneSkipped",
                (_, 0) => "Favorites_RegeditImported",
                (_, 1) => "Favorites_RegeditImportedSkippedOne",
                _ => "Favorites_RegeditImportedSkipped",
            };

            // With one favorite added, the text's only count is the skipped count.
            object[] counts = added == 1 ? [skipped] : [added, skipped];
            Show(NoticeSeverity.Success, string.Format(CultureInfo.CurrentCulture, _localize(key), counts));
        }
    }

    private void ShowCount(NoticeSeverity severity, int count, string oneKey, string manyKey) =>
        Show(severity, count == 1 ? _localize(oneKey) : string.Format(CultureInfo.CurrentCulture, _localize(manyKey), count));

    private void Show(NoticeSeverity severity, string message) =>
        _notices.Show(new Notice(severity, _localize("Favorites_NoticeTitle"), message));

    private void ShowError(string messageKey, Exception ex) =>
        _notices.Show(new Notice(NoticeSeverity.Error, _localize("Favorites_NoticeTitle"), _localize(messageKey), ex.Message));

    private FileType JsonFileType() => new(_localize("Favorites_FileType"), JsonExtension);
}
