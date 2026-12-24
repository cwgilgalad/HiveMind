using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Versioning;
using HiveMind.Core.Audit;
using HiveMind.Core.Journal;
using HiveMind.Core.Storage;
using HiveMind.Testing;
using Microsoft.Extensions.Time.Testing;

namespace HiveMind.Core.Tests.Storage;

public sealed class SettingsStoreTests
{
    private static FakeTimeProvider Clock() => new(new DateTimeOffset(2026, 12, 6, 10, 15, 0, TimeSpan.Zero));

    private static string SettingsFile(TempDirectory dir) => Path.Combine(dir.Path, "settings.json");

    [Fact]
    public void Load_NoFile_ReturnsDefaults()
    {
        using var dir = new TempDirectory();
        var audit = new RecordingAuditSink();
        var s = new SettingsStore(dir.Path, audit).Load();
        Assert.Equal(ThemeSetting.System, s.Theme);
        Assert.Equal(Density.Compact, s.Density);
        Assert.Equal(UiMode.Simple, s.Mode);
        Assert.True(s.UseAbbreviations);
        Assert.Equal("Cascadia Mono, Consolas", s.DataFontFamily);
        Assert.False(s.ShowTreeTimestamps);
        Assert.False(s.VerboseAudit);
        Assert.Equal(10_000, s.ExpandAllLimit);
        Assert.Equal(1, s.SchemaVersion);
        Assert.True(s.ShowStatusBar);
        Assert.True(s.ShowInspector);
        Assert.True(s.RestoreSession);
        Assert.True(s.ShowClipboardChip);
        Assert.False(s.FirstRunCompleted);
        Assert.Empty(s.TipsShown);
        Assert.Empty(s.ValueColumnWidths);
    }

    [Fact]
    public void SaveThenLoad_RoundTrips()
    {
        // No Equals override on the records (R127): the set and the map compare by content.
        using var dir = new TempDirectory();
        var store = new SettingsStore(dir.Path, new RecordingAuditSink());
        var saved = HiveMindSettings.Default with
        {
            Density = Density.Comfortable,
            TipsShown = ["tree.expand"],
            ValueColumnWidths = ImmutableDictionary<string, double>.Empty.Add("Name", 240),
        };
        store.Save(saved);
        var loaded = store.Load();
        Assert.Equal(saved with { TipsShown = loaded.TipsShown, ValueColumnWidths = loaded.ValueColumnWidths }, loaded);
        Assert.True(saved.TipsShown.SetEquals(loaded.TipsShown));
        Assert.Equal(saved.ValueColumnWidths, loaded.ValueColumnWidths);
        Assert.Null(store.LastLoadProblem);
    }

    [Fact]
    public void Save_JournalsEachChangedSettingAsConfiguration()
    {
        using var dir = new TempDirectory();
        var audit = new RecordingAuditSink();
        var store = new SettingsStore(dir.Path, audit);
        store.Save(HiveMindSettings.Default with { Density = Density.Comfortable });
        var r = Assert.Single(audit.Records);
        Assert.Equal(JournalAction.Configuration, r.Action);
        Assert.Equal(AuditKinds.SettingChanged, r.Body.Kind);
        Assert.Equal("Density", r.Body.Target);
        Assert.Equal("Compact", r.Body.Details!["old"]);
        Assert.Equal("Comfortable", r.Body.Details!["new"]);
    }

    [Fact]
    public void Save_BoolAndNumberSettings_JournalInvariantText()
    {
        // Bools are "true" and "false", numbers use the invariant culture (R140).
        using var dir = new TempDirectory();
        var audit = new RecordingAuditSink();
        var store = new SettingsStore(dir.Path, audit);
        store.Save(HiveMindSettings.Default with { UseAbbreviations = false, ExpandAllLimit = 25_000 });
        Assert.Collection(
            audit.Records,
            r =>
            {
                Assert.Equal("UseAbbreviations", r.Body.Target);
                Assert.Equal("true", r.Body.Details!["old"]);
                Assert.Equal("false", r.Body.Details!["new"]);
            },
            r =>
            {
                Assert.Equal("ExpandAllLimit", r.Body.Target);
                Assert.Equal("10000", r.Body.Details!["old"]);
                Assert.Equal("25000", r.Body.Details!["new"]);
            });
    }

    [Fact]
    public void Save_ColumnWidthsAndTips_AreNotJournaled()
    {
        // UI memory, not choices (R140).
        using var dir = new TempDirectory();
        var audit = new RecordingAuditSink();
        var store = new SettingsStore(dir.Path, audit);
        store.Load();
        store.Save(HiveMindSettings.Default with
        {
            TipsShown = ["tree.expand"],
            ValueColumnWidths = ImmutableDictionary<string, double>.Empty.Add("Name", 240),
        });
        Assert.Empty(audit.Records);
        Assert.Equal("tree.expand", Assert.Single(store.Load().TipsShown));
    }

    [Fact]
    public void Save_Unchanged_WritesTheFileAndJournalsNothing()
    {
        using var dir = new TempDirectory();
        var audit = new RecordingAuditSink();
        new SettingsStore(dir.Path, audit).Save(HiveMindSettings.Default);
        Assert.True(File.Exists(SettingsFile(dir)));
        Assert.Empty(audit.Records);
    }

    [Fact]
    public void Save_BeforeLoad_DiffsAgainstTheFile()
    {
        // The baseline is what the file holds, not the defaults (R140).
        using var dir = new TempDirectory();
        new SettingsStore(dir.Path, new RecordingAuditSink()).Save(HiveMindSettings.Default with { Density = Density.Comfortable });
        var audit = new RecordingAuditSink();
        var store = new SettingsStore(dir.Path, audit);
        store.Save(HiveMindSettings.Default with { Density = Density.Comfortable, Theme = ThemeSetting.Dark });
        var r = Assert.Single(audit.Records);
        Assert.Equal("Theme", r.Body.Target);
        Assert.Equal("System", r.Body.Details!["old"]);
        Assert.Equal("Dark", r.Body.Details!["new"]);
    }

    [Fact]
    public void Current_LoadsOnce_ThenFollowsSave()
    {
        using var dir = new TempDirectory();
        new SettingsStore(dir.Path, new RecordingAuditSink()).Save(HiveMindSettings.Default with { Density = Density.Comfortable });
        var store = new SettingsStore(dir.Path, new RecordingAuditSink());

        var first = store.Current;
        Assert.Equal(Density.Comfortable, first.Density);
        File.Delete(SettingsFile(dir));
        Assert.Same(first, store.Current);

        store.Save(store.Current with { ShowInspector = false });
        Assert.False(store.Current.ShowInspector);
        Assert.Equal(Density.Comfortable, store.Current.Density);
    }

    [Fact]
    public void JournaledSettings_AreEverySettingButTipsAndColumnWidths()
    {
        // A setting added later is journaled too, or this test names it.
        var settings = typeof(HiveMindSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.Name)
            .Except(["SchemaVersion", "TipsShown", "ValueColumnWidths"])
            .Order(StringComparer.Ordinal);
        Assert.Equal(settings, SettingsStore.JournaledSettingNames.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Save_DataRootMissing_CreatesIt()
    {
        using var dir = new TempDirectory();
        var root = Path.Combine(dir.Path, "HiveMind");
        new SettingsStore(root, new RecordingAuditSink()).Save(HiveMindSettings.Default with { Theme = ThemeSetting.Dark });
        Assert.True(File.Exists(Path.Combine(root, "settings.json")));
    }

    [Theory]
    [InlineData("{ \"Theme\": ")]
    [InlineData("not json")]
    [InlineData("{ \"SchemaVersion\": 99 }")]
    [InlineData("{ \"Theme\": \"Purple\" }")]
    public void Load_CorruptFile_KeepsCopyAndReturnsDefaults(string content)
    {
        using var dir = new TempDirectory();
        var store = new SettingsStore(dir.Path, new RecordingAuditSink());
        File.WriteAllText(Path.Combine(dir.Path, "settings.json"), content);
        var s = store.Load();
        Assert.Equal(HiveMindSettings.Default, s);
        Assert.Single(Directory.GetFiles(dir.Path, "settings.json.corrupt-*"));
        Assert.NotNull(store.LastLoadProblem);
    }

    [Theory]
    [InlineData("{ \"SchemaVersion\": 1, \"DataFontFamily\": null }")]
    [InlineData("{ \"SchemaVersion\": 1, \"TipsShown\": [\"tree.expand\", null] }")]
    [InlineData("{ \"SchemaVersion\": 1, \"Theme\": 7 }")]
    [InlineData("{ \"SchemaVersion\": 1, \"Theme\": \"Dark\", \"Theme\": \"Light\" }")]
    [InlineData("{ \"SchemaVersion\": 1, \"ValueColumnWidths\": { \"Name\": 240, \"Name\": 300 } }")]
    [InlineData("{ \"Theme\": \"Dark\" }")]
    [InlineData("null")]
    [InlineData("[]")]
    public void Load_NullUnknownOrRepeatedValue_KeepsCopyAndReturnsDefaults(string content)
    {
        // A null where the type says non-null and an enum number HiveMind doesn't know are damage
        // (R141), and so is a property given twice, since either value could be the one meant. A
        // missing setting takes its default, but a missing format version is never assumed.
        using var dir = new TempDirectory();
        var store = new SettingsStore(dir.Path, new RecordingAuditSink());
        File.WriteAllText(SettingsFile(dir), content);
        Assert.Same(HiveMindSettings.Default, store.Load());
        Assert.Single(Directory.GetFiles(dir.Path, "settings.json.corrupt-*"));
        Assert.NotNull(store.LastLoadProblem);
    }

    [Fact]
    public void Load_MissingAndUnknownSettings_MissingKeepDefaultsUnknownAreIgnored()
    {
        using var dir = new TempDirectory();
        var store = new SettingsStore(dir.Path, new RecordingAuditSink());
        File.WriteAllText(SettingsFile(dir), "{ \"SchemaVersion\": 1, \"Theme\": \"Dark\", \"AddedLater\": [1, 2] }");
        var s = store.Load();
        Assert.Equal(HiveMindSettings.Default with { Theme = ThemeSetting.Dark, TipsShown = s.TipsShown, ValueColumnWidths = s.ValueColumnWidths }, s);
        Assert.Empty(s.TipsShown);
        Assert.Empty(s.ValueColumnWidths);
        Assert.Null(store.LastLoadProblem);
        Assert.Empty(Directory.GetFiles(dir.Path, "settings.json.corrupt-*"));
    }

    [Fact]
    public void Load_DamagedTwiceInOneSecond_KeepsBothCopies()
    {
        // The copy is named for the UTC second; a second copy in the same second gets -2 (R141).
        using var dir = new TempDirectory();
        var store = new SettingsStore(dir.Path, new RecordingAuditSink(), Clock());
        File.WriteAllText(SettingsFile(dir), "first");
        store.Load();
        File.WriteAllText(SettingsFile(dir), "second");
        store.Load();
        Assert.Equal("first", File.ReadAllText(Path.Combine(dir.Path, "settings.json.corrupt-20261206T101500Z")));
        Assert.Equal("second", File.ReadAllText(Path.Combine(dir.Path, "settings.json.corrupt-20261206T101500Z-2")));
        Assert.False(File.Exists(SettingsFile(dir)));
        Assert.Contains("settings.json.corrupt-20261206T101500Z-2", store.LastLoadProblem, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_AfterADamagedFile_GoodFileClearsTheProblem()
    {
        using var dir = new TempDirectory();
        var store = new SettingsStore(dir.Path, new RecordingAuditSink());
        File.WriteAllText(SettingsFile(dir), "not json");
        store.Load();
        Assert.NotNull(store.LastLoadProblem);
        store.Save(HiveMindSettings.Default with { Theme = ThemeSetting.Light });
        Assert.Equal(ThemeSetting.Light, store.Load().Theme);
        Assert.Null(store.LastLoadProblem);
    }

    [Fact, SupportedOSPlatform("windows")]
    public void Load_DamagedFileCannotBeSetAside_ReturnsDefaultsAndSaysSo()
    {
        // Another handle without delete sharing blocks the rename; Load still returns (R141).
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var dir = new TempDirectory();
        var store = new SettingsStore(dir.Path, new RecordingAuditSink());
        File.WriteAllText(SettingsFile(dir), "not json");
        using (new FileStream(SettingsFile(dir), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Same(HiveMindSettings.Default, store.Load());
        }

        Assert.Contains("couldn't move the file aside", store.LastLoadProblem, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(dir.Path, "settings.json.corrupt-*"));
        Assert.Equal("not json", File.ReadAllText(SettingsFile(dir)));
    }
}
