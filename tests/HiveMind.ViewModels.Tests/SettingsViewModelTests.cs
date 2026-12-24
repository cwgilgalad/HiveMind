using System.Collections.Concurrent;
using HiveMind.Core.Journal;
using HiveMind.Core.Storage;
using HiveMind.ViewModels.Services;
using HiveMind.ViewModels.Settings;

namespace HiveMind.ViewModels.Tests;

// The settings page over a real store and a real journal. The tests call it on the UI thread, as the
// view does. Shown text is read from the en-US .resw (R122).
public sealed class SettingsViewModelTests
{
    private readonly ConcurrentQueue<HiveMindSettings> _applied = new();

    [Fact]
    public async Task Settings_DensityChange_AppliesAndJournals()
    {
        using var t = new TestServices();
        var page = await NewAsync(t);
        var segment = t.Journal.CurrentSegmentPath;

        await t.RunOnUiAsync(() =>
        {
            page.Density = Density.Comfortable;
            Assert.Empty(_applied);
            page.Save();
            return true;
        });

        Assert.Equal(Density.Comfortable, Assert.Single(_applied).Density);
        Assert.Equal(Density.Comfortable, new SettingsStore(DataRoot(t), t.Journal).Load().Density);
        var record = Assert.Single(JournalReader.ReadRecords(segment));
        Assert.Equal(JournalAction.Configuration, record.Action);
        var body = JournalReader.DecryptBody(record, t.JournalKey);
        Assert.Equal("settings.changed", body.Kind);
        Assert.Equal("Density", body.Target);
        Assert.NotNull(body.Details);
        Assert.Equal("Compact", body.Details["old"]);
        Assert.Equal("Comfortable", body.Details["new"]);
        Assert.Empty(t.Notices.Shown);
    }

    [Fact]
    public async Task Settings_Save_WritesEverySettingOfThePage()
    {
        using var t = new TestServices();
        var page = await NewAsync(t);

        await t.RunOnUiAsync(() =>
        {
            page.Theme = ThemeSetting.Dark;
            page.Density = Density.Comfortable;
            page.Mode = UiMode.Expert;
            page.UseAbbreviations = false;
            page.DataFontFamily = " Consolas ";
            page.ShowStatusBar = false;
            page.ShowInspector = false;
            page.ShowTreeTimestamps = true;
            page.VerboseAudit = true;
            page.ExpandAllLimit = 500;
            page.RestoreSession = false;
            page.ShowClipboardChip = false;
            page.Save();
            return true;
        });

        var expected = HiveMindSettings.Default with
        {
            Theme = ThemeSetting.Dark,
            Density = Density.Comfortable,
            Mode = UiMode.Expert,
            UseAbbreviations = false,
            DataFontFamily = "Consolas",
            ShowStatusBar = false,
            ShowInspector = false,
            ShowTreeTimestamps = true,
            VerboseAudit = true,
            ExpandAllLimit = 500,
            RestoreSession = false,
            ShowClipboardChip = false,
        };
        Assert.Equal(expected, t.Settings.Current);
    }

    [Fact]
    public async Task Settings_Save_KeepsWhatThePageDoesNotEdit()
    {
        using var t = new TestServices();
        var page = await NewAsync(t);
        t.Settings.Save(t.Settings.Current with { FirstRunCompleted = true });

        await t.RunOnUiAsync(() =>
        {
            page.Theme = ThemeSetting.Dark;
            page.Save();
            return true;
        });

        var saved = new SettingsStore(DataRoot(t), t.Journal).Load();
        Assert.True(saved.FirstRunCompleted);
        Assert.Equal(ThemeSetting.Dark, saved.Theme);
    }

    [Fact]
    public async Task Settings_Change_UpdatesThePage()
    {
        using var t = new TestServices();
        var page = await NewAsync(t);
        var changed = new ConcurrentQueue<string?>();
        page.PropertyChanged += (_, e) => changed.Enqueue(e.PropertyName);

        Assert.True(await t.RunOnUiAsync(() => page.Change(s => s with { ShowInspector = false })));

        Assert.False(page.ShowInspector);
        Assert.Equal([nameof(SettingsViewModel.ShowInspector)], changed);
        Assert.False(Assert.Single(_applied).ShowInspector);
    }

    [Fact]
    public async Task Settings_SaveFails_ShowsAnErrorAndTheStoredValues()
    {
        using var t = new TestServices();
        var page = await NewAsync(t);
        var segment = t.Journal.CurrentSegmentPath;
        Directory.CreateDirectory(Path.Combine(DataRoot(t), "settings.json.tmp"));

        await t.RunOnUiAsync(() =>
        {
            page.Density = Density.Comfortable;
            page.Save();
            return true;
        });

        var error = Assert.Single(t.Notices.Shown);
        Assert.Equal(NoticeSeverity.Error, error.Severity);
        Assert.Equal(EnUs.Get("Settings_SaveFailed_Title"), error.Title);
        Assert.Equal(EnUs.Get("Settings_SaveFailed_Message"), error.Message);
        Assert.False(string.IsNullOrWhiteSpace(error.Details));
        Assert.Equal(Density.Compact, page.Density);
        Assert.Equal(Density.Compact, Assert.Single(_applied).Density);
        Assert.Empty(JournalReader.ReadRecords(segment));
        Assert.False(await t.RunOnUiAsync(() => page.Change(s => s with { ShowInspector = false })));
        Assert.True(page.ShowInspector);
    }

    [Fact]
    public async Task Settings_BlankFontOrLimitBelowOne_SavesTheDefaults()
    {
        using var t = new TestServices();
        t.Settings.Save(HiveMindSettings.Default with { DataFontFamily = "Consolas", ExpandAllLimit = 5 });
        var page = await NewAsync(t);

        await t.RunOnUiAsync(() =>
        {
            page.DataFontFamily = "  ";
            page.ExpandAllLimit = 0;
            page.Save();
            return true;
        });

        Assert.Equal(HiveMindSettings.Default, t.Settings.Current);
        Assert.Equal(HiveMindSettings.Default.DataFontFamily, page.DataFontFamily);
        Assert.Equal(HiveMindSettings.Default.ExpandAllLimit, page.ExpandAllLimit);
    }

    private static string DataRoot(TestServices t) => t.Services.Host.DataRoot.Path;

    private Task<SettingsViewModel> NewAsync(TestServices t) =>
        t.RunOnUiAsync(() => new SettingsViewModel(t.Settings, _applied.Enqueue, t.Notices, EnUs.Get));
}
