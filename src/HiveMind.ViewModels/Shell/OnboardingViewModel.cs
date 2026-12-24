using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using HiveMind.Core.Audit;
using HiveMind.Core.Journal;
using HiveMind.Core.Storage;
using HiveMind.ViewModels.Export;
using HiveMind.ViewModels.Favorites;
using HiveMind.ViewModels.Services;
using HiveMind.ViewModels.Settings;

namespace HiveMind.ViewModels.Shell;

/// <summary>
/// The first run's offers (UX-04): regedit's favorites, the density and a backup of the recovery key;
/// and the teaching tips, each shown once. Every member is called on the UI thread.
/// </summary>
public sealed class OnboardingViewModel : ObservableObject
{
    /// <summary>
    /// The fewest characters a recovery passphrase has. It is the only rule: length is what protects a
    /// file someone can take away and guess against (R27).
    /// </summary>
    public const int MinPassphraseLength = 12;

    private const string BackupExtension = ".hmkey";

    private readonly ShellServices _services;
    private readonly FavoritesViewModel _favorites;
    private readonly SettingsViewModel _settings;
    private Notice? _backupNotice;

    /// <summary>Creates the onboarding over the app's favorites and settings.</summary>
    /// <param name="services">The app's services.</param>
    /// <param name="favorites">Where regedit's favorites are added.</param>
    /// <param name="settings">Saves every setting onboarding changes.</param>
    public OnboardingViewModel(ShellServices services, FavoritesViewModel favorites, SettingsViewModel settings)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(favorites);
        ArgumentNullException.ThrowIfNull(settings);
        _services = services;
        _favorites = favorites;
        _settings = settings;
    }

    /// <summary>Whether onboarding hasn't been finished yet.</summary>
    public bool IsFirstRun => !_services.Settings.Current.FirstRunCompleted;

    /// <summary>
    /// How the last backup went, or <see langword="null"/>. The onboarding dialog shows it inside
    /// itself, because it covers the app's own notices.
    /// </summary>
    public Notice? BackupNotice
    {
        get => _backupNotice;
        private set => SetProperty(ref _backupNotice, value);
    }

    /// <summary>Adds regedit's favorites to HiveMind's.</summary>
    /// <returns>A task that completes when the import has finished.</returns>
    public Task ImportRegeditFavoritesAsync() => _favorites.ImportRegeditAsync(_services.Source);

    /// <summary>Saves how tall rows are.</summary>
    /// <param name="density">The density the user picked.</param>
    public void ChooseDensity(Density density) => _settings.Change(current => current with { Density = density });

    /// <summary>
    /// Saves the recovery key, sealed with a passphrase, to a file the user picks, and journals it as
    /// data movement. <see cref="BackupNotice"/> tells how it went.
    /// </summary>
    /// <param name="passphrase">The passphrase, used exactly as typed.</param>
    /// <param name="confirmation">The passphrase typed again.</param>
    /// <returns>Whether the backup was saved; false when it was refused, cancelled or failed.</returns>
    /// <exception cref="IOException">The backup was saved, but the journal couldn't record it.</exception>
    public Task<bool> BackUpRecoveryKeyAsync(string passphrase, string confirmation)
    {
        ArgumentNullException.ThrowIfNull(passphrase);
        ArgumentNullException.ThrowIfNull(confirmation);
        return BackUpAsync(passphrase, confirmation);
    }

    /// <summary>Ends the first run, so onboarding isn't offered again.</summary>
    public void Finish()
    {
        if (IsFirstRun)
        {
            _settings.Change(current => current with { FirstRunCompleted = true });
        }
    }

    /// <summary>The next tip to show, or <see langword="null"/> when every tip was shown.</summary>
    /// <returns>The first tip of the catalog that wasn't shown yet.</returns>
    public TeachingTip? NextTip()
    {
        var shown = _services.Settings.Current.TipsShown;
        return TeachingTipCatalog.All.FirstOrDefault(tip => !shown.Contains(tip.Id));
    }

    /// <summary>Remembers that a tip was shown, so it isn't shown again.</summary>
    /// <param name="id">The tip's id.</param>
    /// <exception cref="ArgumentException">The catalog has no such tip.</exception>
    public void MarkTipShown(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (!TeachingTipCatalog.All.Any(tip => tip.Id == id))
        {
            throw new ArgumentException($"There is no teaching tip '{id}'.", nameof(id));
        }

        if (!_services.Settings.Current.TipsShown.Contains(id))
        {
            _settings.Change(current => current with { TipsShown = current.TipsShown.Add(id) });
        }
    }

    /// <summary>Makes every tip of the catalog show once more. Other ids in the settings stay.</summary>
    public void ShowTipsAgain()
    {
        var ids = TeachingTipCatalog.All.Select(tip => tip.Id);
        if (_services.Settings.Current.TipsShown.Overlaps(ids))
        {
            _settings.Change(current => current with { TipsShown = current.TipsShown.Except(ids) });
        }
    }

    private async Task<bool> BackUpAsync(string passphrase, string confirmation)
    {
        BackupNotice = null;

        // Looked up here, on the UI thread: what follows the dialog runs on the thread pool.
        var title = _services.Localize("Onboarding_Backup_Title");
        if (string.IsNullOrWhiteSpace(passphrase) || passphrase.Length < MinPassphraseLength)
        {
            BackupNotice = new Notice(
                NoticeSeverity.Warning, title, Format(_services.Localize("Onboarding_Backup_TooShort"), MinPassphraseLength));
            return false;
        }

        if (!string.Equals(passphrase, confirmation, StringComparison.Ordinal))
        {
            BackupNotice = new Notice(NoticeSeverity.Warning, title, _services.Localize("Onboarding_Backup_Mismatch"));
            return false;
        }

        var failed = _services.Localize("Onboarding_Backup_Failed");
        var done = _services.Localize("Onboarding_Backup_Done");
        var type = new FileType(_services.Localize("Onboarding_Backup_FileType"), BackupExtension);
        var path = await _services.FileDialogs
            .PickSaveFileAsync(_services.Localize("Onboarding_Backup_FileName") + BackupExtension, [type]).ConfigureAwait(false);
        if (path is null)
        {
            return false;
        }

        // Outside the try: only a file that couldn't be written is the user's to fix.
        var backup = await Task.Run(() => _services.ExportRecoveryKey(passphrase)).ConfigureAwait(false);
        try
        {
            await Task.Run(() => PartialFile.Write(path, stream =>
            {
                stream.Write(backup);
                return true;
            })).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await ShowAsync(new Notice(NoticeSeverity.Error, title, failed, ex.Message)).ConfigureAwait(false);
            return false;
        }

        // Where the file went and nothing else: never the passphrase, its length or anything of the key.
        var details = new Dictionary<string, string>(StringComparer.Ordinal) { ["destination"] = path };
        await Task.Run(() => _services.Audit.Record(
            JournalAction.DataMovement, new JournalBody(AuditKinds.ExportRecoveryKey, Details: details))).ConfigureAwait(false);
        await ShowAsync(new Notice(NoticeSeverity.Success, title, Format(done, path))).ConfigureAwait(false);
        return true;
    }

    private Task ShowAsync(Notice notice) => _services.Dispatcher.RunAsync(() => { BackupNotice = notice; });

    private static string Format(string format, object argument) =>
        string.Format(CultureInfo.CurrentCulture, format, argument);
}
