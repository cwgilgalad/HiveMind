using HiveMind.Core.Journal;

namespace HiveMind.Core.Audit;

/// <summary>The <see cref="JournalBody.Kind"/> strings M1 writes.</summary>
public static class AuditKinds
{
    /// <summary>Keys exported to a <c>.reg</c> file.</summary>
    public const string ExportRegFile = "export.reg";

    /// <summary>Values exported to a CSV file.</summary>
    public const string ExportCsv = "export.csv";

    /// <summary>Keys or values exported to a JSON file.</summary>
    public const string ExportJson = "export.json";

    /// <summary>Favorites exported to a file.</summary>
    public const string ExportFavorites = "export.favorites";

    /// <summary>The master-key recovery backup written to a file.</summary>
    public const string ExportRecoveryKey = "export.recovery-key";

    /// <summary>A setting changed.</summary>
    public const string SettingChanged = "settings.changed";

    /// <summary>Favorites imported from a file.</summary>
    public const string FavoritesImported = "favorites.imported";

    /// <summary>A key navigated to, recorded only in Verbose audit mode.</summary>
    public const string Navigate = "navigate";
}
