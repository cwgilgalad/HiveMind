using System.Globalization;
using HiveMind.Core.Audit;
using HiveMind.Core.Journal;

namespace HiveMind.Core.Storage;

/// <summary>
/// Reads and writes <c>settings.json</c> in the data root (UX-11) and journals every setting the
/// user changes as <see cref="JournalAction.Configuration"/> (spec 7.10, R140).
/// </summary>
public sealed class SettingsStore
{
    private const string FileName = "settings.json";

    // Every setting Save journals, in declaration order, with its text for the journal: enums by
    // name, bools as "true" or "false", numbers in the invariant culture, strings verbatim. The tips
    // already shown and the column widths are UI memory, not choices, so they are left out (R140).
    private static readonly (string Name, Func<HiveMindSettings, string> Text)[] _journaled =
    [
        (nameof(HiveMindSettings.Theme), s => s.Theme.ToString()),
        (nameof(HiveMindSettings.Density), s => s.Density.ToString()),
        (nameof(HiveMindSettings.Mode), s => s.Mode.ToString()),
        (nameof(HiveMindSettings.UseAbbreviations), s => Text(s.UseAbbreviations)),
        (nameof(HiveMindSettings.DataFontFamily), s => s.DataFontFamily),
        (nameof(HiveMindSettings.ShowStatusBar), s => Text(s.ShowStatusBar)),
        (nameof(HiveMindSettings.ShowInspector), s => Text(s.ShowInspector)),
        (nameof(HiveMindSettings.ShowTreeTimestamps), s => Text(s.ShowTreeTimestamps)),
        (nameof(HiveMindSettings.VerboseAudit), s => Text(s.VerboseAudit)),
        (nameof(HiveMindSettings.ExpandAllLimit), s => s.ExpandAllLimit.ToString(CultureInfo.InvariantCulture)),
        (nameof(HiveMindSettings.RestoreSession), s => Text(s.RestoreSession)),
        (nameof(HiveMindSettings.ShowClipboardChip), s => Text(s.ShowClipboardChip)),
        (nameof(HiveMindSettings.FirstRunCompleted), s => Text(s.FirstRunCompleted)),
    ];

    private readonly JsonStore<HiveMindSettings> _file;
    private readonly IAuditSink _audit;

    // What the file held at the last Load or Save: the baseline Save journals against (R140).
    private HiveMindSettings? _baseline;

    /// <summary>Creates a store for the settings in <paramref name="dataRoot"/>.</summary>
    /// <param name="dataRoot">The data root (<see cref="DataRoot"/>).</param>
    /// <param name="audit">Where each changed setting is journaled.</param>
    public SettingsStore(string dataRoot, IAuditSink audit)
        : this(dataRoot, audit, TimeProvider.System)
    {
    }

    internal SettingsStore(string dataRoot, IAuditSink audit, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(audit);
        _audit = audit;
        _file = new JsonStore<HiveMindSettings>(dataRoot, FileName, StorageJsonContext.Default.HiveMindSettings, FindProblem, "the default settings", clock, HiveMindSettings.Default);
    }

    /// <summary>
    /// What went wrong in the last <see cref="Load"/>, in words a user can act on, or null when the
    /// settings loaded or there was no file.
    /// </summary>
    public string? LastLoadProblem => _file.LastLoadProblem;

    /// <summary>
    /// The settings as the last <see cref="Load"/> or <see cref="Save"/> left them. The first use
    /// loads the file when neither ran; later ones don't read it again, so a file that can't be read
    /// for a moment never turns the settings in use into the defaults.
    /// </summary>
    public HiveMindSettings Current => _baseline ?? Load();

    /// <summary>The names of the settings <see cref="Save"/> journals when they change.</summary>
    internal static IEnumerable<string> JournaledSettingNames => _journaled.Select(j => j.Name);

    /// <summary>
    /// Reads the settings. A missing or damaged file gives <see cref="HiveMindSettings.Default"/>
    /// itself; a damaged one is kept as <c>settings.json.corrupt-&lt;UTC stamp&gt;</c> (R141).
    /// </summary>
    /// <returns>The settings.</returns>
    public HiveMindSettings Load()
    {
        _baseline = _file.Load() ?? HiveMindSettings.Default;
        return _baseline;
    }

    /// <summary>
    /// Writes the settings, then journals each setting that differs from what the file held as one
    /// <see cref="AuditKinds.SettingChanged"/> record, with the old and new values (R140).
    /// </summary>
    /// <param name="settings">The settings to keep.</param>
    /// <exception cref="ArgumentException">
    /// The settings have a format version or an enum value this HiveMind doesn't know, or a null
    /// where they need a value.
    /// </exception>
    /// <exception cref="IOException">The file couldn't be written; the old one is as it was.</exception>
    /// <exception cref="UnauthorizedAccessException">Access was denied; the old file is as it was.</exception>
    public void Save(HiveMindSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var before = Current;
        _file.Save(settings);
        _baseline = settings;

        foreach (var (name, text) in _journaled)
        {
            var old = text(before);
            var now = text(settings);
            if (!string.Equals(old, now, StringComparison.Ordinal))
            {
                var details = new Dictionary<string, string>(StringComparer.Ordinal) { ["old"] = old, ["new"] = now };
                _audit.Record(JournalAction.Configuration, new JournalBody(AuditKinds.SettingChanged, name, Details: details));
            }
        }
    }

    private static string Text(bool value) => value ? "true" : "false";

    private static string? FindProblem(HiveMindSettings settings)
    {
        if (settings.SchemaVersion != HiveMindSettings.CurrentSchemaVersion)
        {
            return string.Create(CultureInfo.InvariantCulture, $"it is in format {settings.SchemaVersion}, which this version of HiveMind doesn't know");
        }

        // The string enum converter also takes numbers, so an undefined one is caught here (R141).
        if (!Enum.IsDefined(settings.Theme))
        {
            return UnknownValue(nameof(HiveMindSettings.Theme));
        }

        if (!Enum.IsDefined(settings.Density))
        {
            return UnknownValue(nameof(HiveMindSettings.Density));
        }

        if (!Enum.IsDefined(settings.Mode))
        {
            return UnknownValue(nameof(HiveMindSettings.Mode));
        }

        // The file can't hold these nulls (RespectNullableAnnotations), but a caller's object can,
        // and the contract doesn't look inside a collection.
        if (settings.DataFontFamily is null)
        {
            return "DataFontFamily is null";
        }

        if (settings.TipsShown is null || settings.TipsShown.Any(tip => tip is null))
        {
            return "TipsShown is or holds a null";
        }

        return settings.ValueColumnWidths is null ? "ValueColumnWidths is null" : null;
    }

    private static string UnknownValue(string setting) => $"{setting} has a value HiveMind doesn't know";
}
