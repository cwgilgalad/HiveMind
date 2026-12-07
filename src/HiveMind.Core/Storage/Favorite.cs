namespace HiveMind.Core.Storage;

/// <summary>A bookmarked key (NAV-06).</summary>
/// <param name="Id">A unique id, so a renamed or moved favorite stays the same favorite.</param>
/// <param name="Name">The name shown in the Favorites menu and pane.</param>
/// <param name="Path">The key's path in full form, such as <c>HKEY_LOCAL_MACHINE\SOFTWARE</c>.</param>
/// <param name="Folder">The folder it is filed in, or null for the top level.</param>
/// <param name="Note">The user's note, or null.</param>
/// <param name="Color">The user's colour tag, or null.</param>
/// <param name="Hotkey">1 to 9 for Ctrl+1 to Ctrl+9, or null.</param>
public sealed record Favorite(string Id, string Name, string Path, string? Folder, string? Note, string? Color, int? Hotkey);

/// <summary>
/// The format of <c>favorites.json</c> and of an exported favorites file, which are the same (R142).
/// </summary>
/// <param name="SchemaVersion">The format version; this HiveMind knows only 1.</param>
/// <param name="Favorites">The favorites, in menu order.</param>
internal sealed record FavoritesFile(int SchemaVersion, IReadOnlyList<Favorite> Favorites)
{
    /// <summary>The format version this HiveMind reads and writes.</summary>
    public const int CurrentSchemaVersion = 1;
}
