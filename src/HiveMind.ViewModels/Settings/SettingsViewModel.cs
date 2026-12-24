using CommunityToolkit.Mvvm.ComponentModel;
using HiveMind.Core.Storage;
using HiveMind.ViewModels.Services;

namespace HiveMind.ViewModels.Settings;

/// <summary>
/// The settings page (UX-11, VIEW-06), and the one way settings are saved: whatever changes a setting
/// goes through <see cref="Change"/>, so the file, the page and the app stay the same. Every member
/// runs on the UI thread and saves at once, as favorites do (R163), which keeps two saves in order.
/// </summary>
public sealed class SettingsViewModel : ObservableObject
{
    // The settings the page edits, by property name.
    private static readonly (string Name, Func<HiveMindSettings, object> Value)[] _edited =
    [
        (nameof(Theme), s => s.Theme),
        (nameof(Density), s => s.Density),
        (nameof(Mode), s => s.Mode),
        (nameof(UseAbbreviations), s => s.UseAbbreviations),
        (nameof(DataFontFamily), s => s.DataFontFamily),
        (nameof(ShowStatusBar), s => s.ShowStatusBar),
        (nameof(ShowInspector), s => s.ShowInspector),
        (nameof(ShowTreeTimestamps), s => s.ShowTreeTimestamps),
        (nameof(VerboseAudit), s => s.VerboseAudit),
        (nameof(ExpandAllLimit), s => s.ExpandAllLimit),
        (nameof(RestoreSession), s => s.RestoreSession),
        (nameof(ShowClipboardChip), s => s.ShowClipboardChip),
    ];

    private readonly SettingsStore _store;
    private readonly Action<HiveMindSettings> _apply;
    private readonly INotificationService _notices;
    private readonly Func<string, string> _localize;

    // What the page shows: the store's settings with the edits not saved yet.
    private HiveMindSettings _page;

    /// <summary>Creates the page over the store's current settings.</summary>
    /// <param name="store">The settings file.</param>
    /// <param name="apply">Makes the app follow the settings; called after every save, failed or not.</param>
    /// <param name="notices">Where a save that failed is shown.</param>
    /// <param name="localize">Maps a <c>.resw</c> key to its text (R122).</param>
    public SettingsViewModel(
        SettingsStore store, Action<HiveMindSettings> apply, INotificationService notices, Func<string, string> localize)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(apply);
        ArgumentNullException.ThrowIfNull(notices);
        ArgumentNullException.ThrowIfNull(localize);
        _store = store;
        _apply = apply;
        _notices = notices;
        _localize = localize;
        _page = store.Current;
    }

    /// <summary>Light, dark or the system's theme.</summary>
    public ThemeSetting Theme
    {
        get => _page.Theme;
        set => ShowPage(_page with { Theme = value });
    }

    /// <summary>How tall rows are.</summary>
    public Density Density
    {
        get => _page.Density;
        set => ShowPage(_page with { Density = value });
    }

    /// <summary>Simple or Expert mode.</summary>
    public UiMode Mode
    {
        get => _page.Mode;
        set => ShowPage(_page with { Mode = value });
    }

    /// <summary>Whether paths show short root names, such as HKLM.</summary>
    public bool UseAbbreviations
    {
        get => _page.UseAbbreviations;
        set => ShowPage(_page with { UseAbbreviations = value });
    }

    /// <summary>The font of value data. A blank one saves the default font.</summary>
    public string DataFontFamily
    {
        get => _page.DataFontFamily;
        set => ShowPage(_page with { DataFontFamily = value });
    }

    /// <summary>Whether the status bar shows.</summary>
    public bool ShowStatusBar
    {
        get => _page.ShowStatusBar;
        set => ShowPage(_page with { ShowStatusBar = value });
    }

    /// <summary>Whether the inspector shows.</summary>
    public bool ShowInspector
    {
        get => _page.ShowInspector;
        set => ShowPage(_page with { ShowInspector = value });
    }

    /// <summary>Whether tree rows show when their key was last written.</summary>
    public bool ShowTreeTimestamps
    {
        get => _page.ShowTreeTimestamps;
        set => ShowPage(_page with { ShowTreeTimestamps = value });
    }

    /// <summary>Whether the journal records navigation and searches too.</summary>
    public bool VerboseAudit
    {
        get => _page.VerboseAudit;
        set => ShowPage(_page with { VerboseAudit = value });
    }

    /// <summary>The most keys Expand all opens. One below 1 saves the default limit.</summary>
    public int ExpandAllLimit
    {
        get => _page.ExpandAllLimit;
        set => ShowPage(_page with { ExpandAllLimit = value });
    }

    /// <summary>Whether the last session's tabs open at startup.</summary>
    public bool RestoreSession
    {
        get => _page.RestoreSession;
        set => ShowPage(_page with { RestoreSession = value });
    }

    /// <summary>Whether a registry path on the clipboard is offered as a place to go.</summary>
    public bool ShowClipboardChip
    {
        get => _page.ShowClipboardChip;
        set => ShowPage(_page with { ShowClipboardChip = value });
    }

    /// <summary>
    /// Saves a change to the stored settings, then shows and applies what the store holds, whether or
    /// not the save succeeded. A save that failed shows an error notice.
    /// </summary>
    /// <param name="change">Returns the settings to save, as a new record made from the current ones.</param>
    /// <returns>Whether the change was saved and journaled.</returns>
    public bool Change(Func<HiveMindSettings, HiveMindSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var saved = true;
        try
        {
            _store.Save(change(_store.Current));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            saved = false;
            _notices.Show(new Notice(
                NoticeSeverity.Error, _localize("Settings_SaveFailed_Title"), _localize("Settings_SaveFailed_Message"), ex.Message));
        }

        // Not what was asked for: when only the journal record failed, the file did change.
        var current = _store.Current;
        ShowPage(current);
        _apply(current);
        return saved;
    }

    /// <summary>
    /// Saves what the page shows; the view calls it after each edit. Settings the page doesn't edit
    /// keep their stored values.
    /// </summary>
    public void Save()
    {
        var page = _page;
        var defaults = HiveMindSettings.Default;
        Change(current => current with
        {
            Theme = page.Theme,
            Density = page.Density,
            Mode = page.Mode,
            UseAbbreviations = page.UseAbbreviations,
            DataFontFamily = string.IsNullOrWhiteSpace(page.DataFontFamily) ? defaults.DataFontFamily : page.DataFontFamily.Trim(),
            ShowStatusBar = page.ShowStatusBar,
            ShowInspector = page.ShowInspector,
            ShowTreeTimestamps = page.ShowTreeTimestamps,
            VerboseAudit = page.VerboseAudit,
            ExpandAllLimit = page.ExpandAllLimit < 1 ? defaults.ExpandAllLimit : page.ExpandAllLimit,
            RestoreSession = page.RestoreSession,
            ShowClipboardChip = page.ShowClipboardChip,
        });
    }

    /// <summary>Shows what the store holds, which another window may have changed.</summary>
    internal void Reload() => ShowPage(_store.Current);

    private void ShowPage(HiveMindSettings page)
    {
        var before = _page;
        _page = page;
        foreach (var (name, value) in _edited)
        {
            if (!Equals(value(before), value(page)))
            {
                OnPropertyChanged(name);
            }
        }
    }
}
