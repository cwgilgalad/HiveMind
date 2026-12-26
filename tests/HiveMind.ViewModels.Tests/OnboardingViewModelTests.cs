using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using HiveMind.Core.Crypto;
using HiveMind.Core.Journal;
using HiveMind.Core.Registry;
using HiveMind.Core.Storage;
using HiveMind.Testing;
using HiveMind.ViewModels.Favorites;
using HiveMind.ViewModels.Services;
using HiveMind.ViewModels.Settings;
using HiveMind.ViewModels.Shell;

namespace HiveMind.ViewModels.Tests;

// Onboarding over real stores and a real journal. The tests call it on the UI thread, as the view
// does. Shown text is read from the en-US .resw (R122). No assertion prints a passphrase.
public sealed class OnboardingViewModelTests
{
    // Spaces at both ends: the passphrase is used exactly as typed.
    private const string Passphrase = " copper lantern orbit ";

    private const string FileName = "backup.hmkey";

    private static readonly RegistryPath _regeditKey = PathParser.Parse(RegeditFavoritesImporter.FavoritesKey)!.Key;

    private readonly ConcurrentQueue<HiveMindSettings> _applied = new();
    private readonly ConcurrentQueue<int> _exportThreads = new();

    [Fact]
    public async Task Onboarding_FirstRun_OffersImportDensityAndRecoveryBackup()
    {
        using var t = new TestServices();
        t.Fake.SetValue(
            _regeditKey, "Contoso", RegValueType.Sz, Encoding.Unicode.GetBytes("Computer\\HKEY_LOCAL_MACHINE\\SOFTWARE\\Contoso\0"));
        var favorites = await NewFavoritesAsync(t);
        var onboarding = await NewAsync(t, t.Services, favorites);
        Assert.True(await t.RunOnUiAsync(() => onboarding.IsFirstRun));
        Assert.Null(onboarding.BackupNotice);

        await t.AwaitOnUiAsync(onboarding.ImportRegeditFavoritesAsync);
        await RunAsync(t, () => onboarding.ChooseDensity(Density.Comfortable));
        await RunAsync(t, onboarding.Finish);

        Assert.Equal("Contoso", Assert.Single(await t.RunOnUiAsync(() => favorites.Items.ToList())).Name);
        Assert.False(await t.RunOnUiAsync(() => onboarding.IsFirstRun));
        var loaded = Reload(t);
        Assert.True(loaded.FirstRunCompleted);
        Assert.Equal(Density.Comfortable, loaded.Density);

        // Finishing again saves nothing.
        var saves = _applied.Count;
        await RunAsync(t, onboarding.Finish);
        Assert.Equal(saves, _applied.Count);
    }

    [Fact]
    public async Task Onboarding_RecoveryBackup_MismatchedConfirmation_Refused()
    {
        using var t = new TestServices();
        using var dir = new TempDirectory();
        PickIn(t, dir);
        var segment = t.Journal.CurrentSegmentPath;
        var onboarding = await NewAsync(t, WithExport(t, _ => [1]));

        Assert.False(await BackUpAsync(t, onboarding, Passphrase, Passphrase.ToUpperInvariant()));

        AssertRefused(t, onboarding, EnUs.Get("Onboarding_Backup_Mismatch"));
        Assert.Empty(JournalReader.ReadRecords(segment));
    }

    // The theory takes a length and a character, so no passphrase shows up in a test's name.
    [Theory]
    [InlineData(0, ' ')]
    [InlineData(12, ' ')]
    [InlineData(11, 'x')]
    public async Task Onboarding_RecoveryBackup_ShortOrBlankPassphrase_Refused(int length, char character)
    {
        using var t = new TestServices();
        var segment = t.Journal.CurrentSegmentPath;
        var onboarding = await NewAsync(t, WithExport(t, _ => [1]));
        var refused = new string(character, length);

        Assert.False(await BackUpAsync(t, onboarding, refused, refused));

        AssertRefused(t, onboarding, Format("Onboarding_Backup_TooShort", OnboardingViewModel.MinPassphraseLength));
        Assert.Empty(JournalReader.ReadRecords(segment));

        // Twelve characters are enough to get to the dialog, and the refusal goes away.
        var accepted = new string('x', 12);
        Assert.False(await BackUpAsync(t, onboarding, accepted, accepted));
        Assert.NotNull(t.FileDialogs.LastSaveName);
        Assert.Null(onboarding.BackupNotice);
    }

    [Fact]
    public async Task Onboarding_RecoveryBackup_WritesFile_JournalsDataMovement()
    {
        using var t = new TestServices();
        using var dir = new TempDirectory();
        var path = PickIn(t, dir);
        var segment = t.Journal.CurrentSegmentPath;
        var keyBytes = Enumerable.Range(1, MasterKey.SizeInBytes).Select(i => (byte)i).ToArray();
        using var masterKey = MasterKey.FromBytes(keyBytes);
        var onboarding = await NewAsync(t, WithExport(t, passphrase => MasterKeyBackup.Export(masterKey, passphrase)));
        var changedOn = new ConcurrentQueue<int>();
        onboarding.PropertyChanged += (_, e) =>
        {
            Assert.Equal(nameof(OnboardingViewModel.BackupNotice), e.PropertyName);
            changedOn.Enqueue(Environment.CurrentManagedThreadId);
        };

        Assert.True(await BackUpAsync(t, onboarding, Passphrase, Passphrase));

        Assert.Equal(EnUs.Get("Onboarding_Backup_FileName") + ".hmkey", t.FileDialogs.LastSaveName);
        Assert.Equal(new FileType(EnUs.Get("Onboarding_Backup_FileType"), ".hmkey"), Assert.Single(t.FileDialogs.LastSaveTypes));
        using (var restored = MasterKeyBackup.Import(File.ReadAllBytes(path), Passphrase))
        {
            // The key's bytes are internal to Core; the same key derives the same store key.
            Assert.True(KeyDerivation.DeriveStoreKey(masterKey, StoreKind.Journal).AsSpan().SequenceEqual(
                KeyDerivation.DeriveStoreKey(restored, StoreKind.Journal)));
        }

        Assert.Equal([path], Directory.EnumerateFileSystemEntries(dir.Path));
        var record = Assert.Single(JournalReader.ReadRecords(segment));
        Assert.Equal(JournalAction.DataMovement, record.Action);
        var body = JournalReader.DecryptBody(record, t.JournalKey);
        Assert.Equal("export.recovery-key", body.Kind);
        Assert.Null(body.Target);
        Assert.Null(body.Note);
        Assert.Equal(new Dictionary<string, string> { ["destination"] = path }, body.Details);
        Assert.False(JsonSerializer.Serialize(body).Contains(Passphrase.Trim(), StringComparison.OrdinalIgnoreCase));

        var notice = onboarding.BackupNotice;
        Assert.NotNull(notice);
        Assert.Equal(NoticeSeverity.Success, notice.Severity);
        Assert.Equal(EnUs.Get("Onboarding_Backup_Title"), notice.Title);
        Assert.Equal(Format("Onboarding_Backup_Done", path), notice.Message);
        Assert.NotEqual(t.Ui.UiThreadId, Assert.Single(_exportThreads));
        Assert.Equal(t.Ui.UiThreadId, Assert.Single(changedOn));
        Assert.Empty(t.Notices.Shown);
        Assert.Empty(t.Notices.Toasts);
    }

    [Fact]
    public async Task Onboarding_RecoveryBackup_DialogCancelled_DoesNothing()
    {
        using var t = new TestServices();
        var segment = t.Journal.CurrentSegmentPath;
        var onboarding = await NewAsync(t, WithExport(t, _ => [1]));

        Assert.False(await BackUpAsync(t, onboarding, Passphrase, Passphrase));

        Assert.NotNull(t.FileDialogs.LastSaveName);
        Assert.Empty(_exportThreads);
        Assert.Null(onboarding.BackupNotice);
        Assert.Empty(JournalReader.ReadRecords(segment));
        Assert.Empty(t.Notices.Shown);
    }

    [Fact]
    public async Task Onboarding_RecoveryBackup_WriteFails_ShowsAnError_JournalsNothing()
    {
        using var t = new TestServices();
        using var dir = new TempDirectory();
        var path = PickIn(t, dir);
        Directory.CreateDirectory(path + ".partial");
        var segment = t.Journal.CurrentSegmentPath;
        var onboarding = await NewAsync(t, WithExport(t, _ => [1]));

        Assert.False(await BackUpAsync(t, onboarding, Passphrase, Passphrase));

        var notice = onboarding.BackupNotice;
        Assert.NotNull(notice);
        Assert.Equal(NoticeSeverity.Error, notice.Severity);
        Assert.Equal(EnUs.Get("Onboarding_Backup_Title"), notice.Title);
        Assert.Equal(EnUs.Get("Onboarding_Backup_Failed"), notice.Message);
        Assert.False(string.IsNullOrWhiteSpace(notice.Details));
        Assert.False(File.Exists(path));
        Assert.Empty(JournalReader.ReadRecords(segment));
        Assert.Empty(t.Notices.Shown);
    }

    [Fact]
    public async Task Tips_InspectorOnce_ThenShowTipsAgainResets()
    {
        using var t = new TestServices();
        t.Settings.Save(t.Settings.Current with { TipsShown = ["other"] });
        var onboarding = await NewAsync(t, t.Services);

        Assert.Equal("inspector", (await t.RunOnUiAsync(onboarding.NextTip))?.Id);
        await RunAsync(t, () => onboarding.MarkTipShown("inspector"));
        Assert.Null(await t.RunOnUiAsync(onboarding.NextTip));
        Assert.True(Reload(t).TipsShown.SetEquals(["other", "inspector"]));

        // Marking it again saves nothing, and an unknown tip is a mistake in the caller.
        await RunAsync(t, () => onboarding.MarkTipShown("inspector"));
        Assert.Single(_applied);
        await Assert.ThrowsAsync<ArgumentException>(() => RunAsync(t, () => onboarding.MarkTipShown("other")));

        await RunAsync(t, onboarding.ShowTipsAgain);
        Assert.Equal("inspector", (await t.RunOnUiAsync(onboarding.NextTip))?.Id);
        Assert.True(Reload(t).TipsShown.SetEquals(["other"]));

        // With no tip to bring back, nothing is saved.
        await RunAsync(t, onboarding.ShowTipsAgain);
        Assert.Equal(2, _applied.Count);
    }

    [Fact]
    public void Tips_EveryKeyHasText()
    {
        Assert.NotEmpty(TeachingTipCatalog.All);
        Assert.All(TeachingTipCatalog.All, tip =>
        {
            Assert.NotEmpty(EnUs.Get(tip.TitleKey));
            Assert.NotEmpty(EnUs.Get(tip.BodyKey));
        });
    }

    private static Task<FavoritesViewModel> NewFavoritesAsync(TestServices t)
    {
        var s = t.Services;
        return t.RunOnUiAsync(() => new FavoritesViewModel(s.Favorites, s.Audit, s.Notices, s.FileDialogs, s.Dispatcher, s.Localize));
    }

    private async Task<OnboardingViewModel> NewAsync(TestServices t, ShellServices services, FavoritesViewModel? favorites = null)
    {
        favorites ??= await NewFavoritesAsync(t);
        return await t.RunOnUiAsync(() => new OnboardingViewModel(
            services, favorites, new SettingsViewModel(t.Settings, _applied.Enqueue, t.Notices, EnUs.Get)));
    }

    /// <summary>The services with an export that notes the thread each call runs on.</summary>
    private ShellServices WithExport(TestServices t, Func<string, byte[]> export) => t.Services with
    {
        ExportRecoveryKey = passphrase =>
        {
            _exportThreads.Enqueue(Environment.CurrentManagedThreadId);
            return export(passphrase);
        },
    };

    private static string PickIn(TestServices t, TempDirectory dir)
    {
        var path = Path.Combine(dir.Path, FileName);
        t.FileDialogs.SavePath = path;
        return path;
    }

    private static Task<bool> BackUpAsync(TestServices t, OnboardingViewModel onboarding, string passphrase, string confirmation) =>
        t.AwaitOnUiAsync(() => onboarding.BackUpRecoveryKeyAsync(passphrase, confirmation));

    private static Task<bool> RunAsync(TestServices t, Action call) => t.RunOnUiAsync(() =>
    {
        call();
        return true;
    });

    private static HiveMindSettings Reload(TestServices t) =>
        new SettingsStore(t.Services.Host.DataRoot.Path, t.Journal).Load();

    private void AssertRefused(TestServices t, OnboardingViewModel onboarding, string message)
    {
        Assert.Equal(
            new Notice(NoticeSeverity.Warning, EnUs.Get("Onboarding_Backup_Title"), message), onboarding.BackupNotice);
        Assert.Empty(_exportThreads);
        Assert.Null(t.FileDialogs.LastSaveName);
        Assert.Empty(t.Notices.Shown);
    }

    private static string Format(string key, params object[] arguments) =>
        string.Format(CultureInfo.CurrentCulture, EnUs.Get(key), arguments);
}
