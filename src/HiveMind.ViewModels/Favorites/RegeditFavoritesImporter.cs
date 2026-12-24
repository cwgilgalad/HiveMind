using System.Text;
using HiveMind.Core.Registry;
using HiveMind.Core.Storage;

namespace HiveMind.ViewModels.Favorites;

/// <summary>
/// Reads regedit's favorites (NAV-06): the values of its Favorites key, each a display name holding
/// a registry path.
/// </summary>
public static class RegeditFavoritesImporter
{
    /// <summary>The key where regedit keeps its favorites, one string value each.</summary>
    public const string FavoritesKey =
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Applets\Regedit\Favorites";

    private static readonly RegistryPath _favoritesPath = PathParser.Parse(FavoritesKey)!.Key;

    /// <summary>
    /// Reads regedit's favorites in the 64-bit view, and never writes. Call it on the thread pool
    /// (R72).
    /// </summary>
    /// <param name="source">The registry to read.</param>
    /// <returns>
    /// The favorites, in the source's order, each with a new id and its key's full path, and the
    /// number of values that weren't whole strings holding a registry path. A missing key gives none.
    /// </returns>
    /// <exception cref="RegistrySourceException">The key exists but couldn't be read.</exception>
    public static (IReadOnlyList<Favorite> Imported, int Skipped) Read(IRegistrySource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        IReadOnlyList<ValueEntry> values;
        try
        {
            values = source.ReadValues(_favoritesPath, RegistryBitness.Bits64);
        }
        catch (RegistrySourceException ex) when (ex.Failure == RegistrySourceFailure.NotFound)
        {
            return ([], 0);
        }

        var imported = new List<Favorite>();
        var skipped = 0;
        foreach (var value in values)
        {
            if (Parse(value) is { } key)
            {
                var name = value.Name.Length == 0 ? key.Leaf : value.Name;
                imported.Add(new Favorite(Guid.NewGuid().ToString("N"), name, PathFormatter.Format(key, PathFormat.Full), null, null, null, null));
            }
            else
            {
                skipped++;
            }
        }

        return (imported, skipped);
    }

    // The key a whole REG_SZ or REG_EXPAND_SZ value names, never expanded; a value name it carries
    // is dropped. Null for any other value.
    private static RegistryPath? Parse(ValueEntry value)
    {
        if ((value.Type != RegValueType.Sz && value.Type != RegValueType.ExpandSz) || value.Preview.Length != value.DataLength)
        {
            return null;
        }

        // UTF-16LE up to the first NUL; an odd last byte is not part of a character.
        var bytes = value.Preview.Span;
        var text = Encoding.Unicode.GetString(bytes[..(bytes.Length & ~1)]);
        var end = text.IndexOf('\0', StringComparison.Ordinal);
        return PathParser.ParseSaved(end < 0 ? text : text[..end])?.Key;
    }
}
