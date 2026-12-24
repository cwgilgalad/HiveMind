using System.Globalization;
using System.Text.Json;
using HiveMind.Core.Registry;

namespace HiveMind.Core.Storage;

/// <summary>
/// Reads and writes <c>favorites.json</c> in the data root (NAV-06, UX-11), and exports and imports
/// favorites in the same format (R142).
/// </summary>
public sealed class FavoritesStore
{
    private const string FileName = "favorites.json";

    private readonly JsonStore<FavoritesFile> _file;

    // What the last Load or Save left; null when neither ran.
    private IReadOnlyList<Favorite>? _current;

    /// <summary>Creates a store for the favorites in <paramref name="dataRoot"/>.</summary>
    /// <param name="dataRoot">The data root (<see cref="DataRoot"/>).</param>
    public FavoritesStore(string dataRoot)
        : this(dataRoot, TimeProvider.System)
    {
    }

    internal FavoritesStore(string dataRoot, TimeProvider clock)
    {
        _file = new JsonStore<FavoritesFile>(dataRoot, FileName, StorageJsonContext.Default.FavoritesFile, FindProblem, "an empty favorites list", clock);
    }

    /// <summary>
    /// What went wrong in the last <see cref="Load"/>, in words a user can act on, or null when the
    /// favorites loaded or there was no file.
    /// </summary>
    public string? LastLoadProblem => _file.LastLoadProblem;

    /// <summary>
    /// The favorites the last <see cref="Load"/> or <see cref="Save"/> left, in menu order; the first
    /// use loads them when neither ran. Windows that share the store share these.
    /// </summary>
    public IReadOnlyList<Favorite> Current => _current ?? Load();

    /// <summary>
    /// Reads the favorites. A missing file gives an empty list. A damaged one, including one that
    /// <see cref="Save"/> would refuse, gives an empty list and is kept as
    /// <c>favorites.json.corrupt-&lt;UTC stamp&gt;</c> (R141, R142).
    /// </summary>
    /// <returns>The favorites, in menu order.</returns>
    public IReadOnlyList<Favorite> Load() => _current = _file.Load()?.Favorites ?? [];

    /// <summary>Writes the favorites.</summary>
    /// <param name="favorites">The favorites, in menu order.</param>
    /// <exception cref="ArgumentException">
    /// A hotkey is outside 1 to 9, two favorites share a hotkey or an id, or an id, name or path is
    /// empty (R142).
    /// </exception>
    /// <exception cref="IOException">The file couldn't be written; the old one is as it was.</exception>
    /// <exception cref="UnauthorizedAccessException">Access was denied; the old file is as it was.</exception>
    public void Save(IReadOnlyList<Favorite> favorites)
    {
        ArgumentNullException.ThrowIfNull(favorites);
        IReadOnlyList<Favorite> saved = [.. favorites];
        _file.Save(new FavoritesFile(FavoritesFile.CurrentSchemaVersion, saved));
        _current = saved;
    }

    /// <summary>Writes the favorites as an export file, in the format of <c>favorites.json</c>.</summary>
    /// <param name="favorites">The favorites to export.</param>
    /// <returns>The file's text.</returns>
    public string ExportJson(IReadOnlyList<Favorite> favorites)
    {
        ArgumentNullException.ThrowIfNull(favorites);
        return _file.ToJson(new FavoritesFile(FavoritesFile.CurrentSchemaVersion, favorites));
    }

    /// <summary>
    /// Reads an export file, which is untrusted, into a list <see cref="Save"/> accepts. An entry whose
    /// path isn't a registry path is skipped; a path is kept as its key's full form; a hotkey out of
    /// range or taken by an earlier entry is dropped; an empty name becomes the key's name; an empty
    /// or repeated id gets a new one (R142). Nothing is written.
    /// </summary>
    /// <param name="json">The file's text.</param>
    /// <returns>The favorites to merge, in the file's order.</returns>
    /// <exception cref="FormatException">The text isn't a favorites file this HiveMind can read.</exception>
    public IReadOnlyList<Favorite> ImportJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        FavoritesFile? file;
        try
        {
            file = _file.FromJson(json);
        }
        catch (JsonException ex)
        {
            throw new FormatException("This isn't a HiveMind favorites file: it isn't valid JSON, or a value in it isn't one HiveMind accepts.", ex);
        }

        if (file?.Favorites is null)
        {
            throw new FormatException("This isn't a HiveMind favorites file: it has no list of favorites.");
        }

        if (file.SchemaVersion != FavoritesFile.CurrentSchemaVersion)
        {
            throw new FormatException(string.Create(CultureInfo.InvariantCulture, $"This favorites file is in format {file.SchemaVersion}, which this version of HiveMind doesn't know."));
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var hotkeys = new HashSet<int>();
        var imported = new List<Favorite>();
        foreach (var entry in file.Favorites)
        {
            if (entry?.Path is null || PathParser.ParseSaved(entry.Path) is not { } parsed)
            {
                continue;
            }

            // A favorite is a key, so a value name in the text is dropped.
            var key = parsed.Key;
            var id = !string.IsNullOrEmpty(entry.Id) && ids.Add(entry.Id) ? entry.Id : NewId(ids);
            var name = string.IsNullOrEmpty(entry.Name) ? key.Leaf : entry.Name;
            int? hotkey = entry.Hotkey is { } h && IsHotkey(h) && hotkeys.Add(h) ? h : null;
            imported.Add(entry with { Id = id, Name = name, Path = key.ToString(), Hotkey = hotkey });
        }

        return imported;
    }

    private static bool IsHotkey(int hotkey) => hotkey is >= 1 and <= 9;

    private static string NewId(HashSet<string> taken)
    {
        string id;
        do
        {
            id = Guid.NewGuid().ToString("N");
        }
        while (!taken.Add(id));

        return id;
    }

    // Save's checks, which Load also applies (R142); a failure on Load means damage (R141).
    private static string? FindProblem(FavoritesFile file)
    {
        if (file.SchemaVersion != FavoritesFile.CurrentSchemaVersion)
        {
            return string.Create(CultureInfo.InvariantCulture, $"it is in format {file.SchemaVersion}, which this version of HiveMind doesn't know");
        }

        if (file.Favorites is null)
        {
            return "it has no list of favorites";
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var hotkeys = new HashSet<int>();
        for (var i = 0; i < file.Favorites.Count; i++)
        {
            var number = (i + 1).ToString(CultureInfo.InvariantCulture);
            var favorite = file.Favorites[i];
            if (favorite is null)
            {
                return $"favorite {number} is null";
            }

            if (string.IsNullOrEmpty(favorite.Id))
            {
                return $"favorite {number} has no id";
            }

            if (!ids.Add(favorite.Id))
            {
                return $"favorite {number} has the same id as an earlier one";
            }

            if (string.IsNullOrEmpty(favorite.Name))
            {
                return $"favorite {number} has no name";
            }

            if (string.IsNullOrEmpty(favorite.Path))
            {
                return $"favorite {number} has no path";
            }

            if (favorite.Hotkey is { } hotkey)
            {
                if (!IsHotkey(hotkey))
                {
                    return $"favorite {number} has a hotkey outside Ctrl+1 to Ctrl+9";
                }

                if (!hotkeys.Add(hotkey))
                {
                    return $"favorite {number} has the same hotkey as an earlier one";
                }
            }
        }

        return null;
    }
}
