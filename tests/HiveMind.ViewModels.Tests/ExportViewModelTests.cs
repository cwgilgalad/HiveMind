using System.Globalization;
using HiveMind.Core.Export;
using HiveMind.Core.Journal;
using HiveMind.Core.Registry;
using HiveMind.Testing;
using HiveMind.Testing.Registry;
using HiveMind.ViewModels.Export;
using HiveMind.ViewModels.Services;

namespace HiveMind.ViewModels.Tests;

// The tests start an export on the UI thread, as the view does, and wait on its task; none sleeps.
// Shown text is built from the en-US .resw, never from an English literal (R122).
public sealed class ExportViewModelTests
{
    private const string ContosoPath = @"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso";

    // Bounds every wait on the source, so a broken export fails the test instead of hanging it.
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);

    private static readonly RegistryPath _hklm = RegistryPath.ForRoot(RootKey.LocalMachine);
    private static readonly RegistryPath _contoso = _hklm.Child("SOFTWARE").Child("Contoso");
    private static readonly ExportScope _scope = new(_contoso, RegistryBitness.Bits64, IncludeSubkeys: true);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Export_WritesTheFile_JournalsDataMovement()
    {
        using var t = new TestServices(NewFake());
        using var dir = new TempDirectory();
        var path = PickIn(t, dir, "contoso.reg");
        var segment = t.Journal.CurrentSegmentPath;

        var result = await ExportAsync(t, _scope, ExportKind.RegFile5);

        Assert.NotNull(result);
        Assert.Equal(0, t.Fake.CallsOnThread(t.Ui.UiThreadId));
        Assert.Equal(ExpectedBytes(t.Fake, _scope, ExportKind.RegFile5), File.ReadAllBytes(path));
        Assert.False(File.Exists(path + ".partial"));
        var record = Assert.Single(JournalReader.ReadRecords(segment));
        Assert.Equal(JournalAction.DataMovement, record.Action);
        var body = JournalReader.DecryptBody(record, t.JournalKey);
        Assert.Equal("export.reg", body.Kind);
        Assert.Null(body.Target);
        Assert.Null(body.Note);
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["scope"] = ContosoPath + " (with subkeys)",
                ["view"] = "64-bit",
                ["format"] = "REGEDIT5",
                ["destination"] = path,
                ["keys"] = result.KeysWritten.ToString(CultureInfo.InvariantCulture),
                ["values"] = result.ValuesWritten.ToString(CultureInfo.InvariantCulture),
                ["skipped"] = "0",
            },
            body.Details);
        var toast = Assert.Single(t.Notices.Toasts);
        Assert.Equal(NoticeSeverity.Success, toast.Severity);
        Assert.Equal(EnUs.Get("Export_Done_Title"), toast.Title);
        Assert.Equal(Format("Export_Done_Message", result.KeysWritten, result.ValuesWritten, path), toast.Message);
        Assert.Null(toast.Action);
        Assert.Empty(t.Notices.Shown);
    }

    [Theory]
    [InlineData(ExportKind.RegFile5, ".reg", "Export_FileType_RegFile5", "export.reg", "REGEDIT5")]
    [InlineData(ExportKind.RegFile4, ".reg", "Export_FileType_RegFile4", "export.reg", "REGEDIT4")]
    [InlineData(ExportKind.Csv, ".csv", "Export_FileType_Csv", "export.csv", "CSV")]
    [InlineData(ExportKind.Json, ".json", "Export_FileType_Json", "export.json", "JSON")]
    public async Task Export_Kind_PicksExporterExtensionAndRecord(
        ExportKind kind, string extension, string labelKey, string journalKind, string format)
    {
        using var t = new TestServices(NewFake());
        using var dir = new TempDirectory();
        var path = PickIn(t, dir, "contoso" + extension);
        var segment = t.Journal.CurrentSegmentPath;

        Assert.NotNull(await ExportAsync(t, _scope, kind));

        Assert.Equal("Contoso" + extension, t.FileDialogs.LastSaveName);
        Assert.Equal(new FileType(EnUs.Get(labelKey), extension), Assert.Single(t.FileDialogs.LastSaveTypes));
        Assert.Equal(ExpectedBytes(t.Fake, _scope, kind), File.ReadAllBytes(path));
        var body = JournalReader.DecryptBody(Assert.Single(JournalReader.ReadRecords(segment)), t.JournalKey);
        Assert.Equal(journalKind, body.Kind);
        Assert.Equal(format, body.Details!["format"]);
    }

    // The names of the values picked never reach the journal, only that some were.
    [Theory]
    [InlineData(true, false, " (with subkeys)")]
    [InlineData(false, false, " (this key only)")]
    [InlineData(false, true, " (selected values)")]
    public async Task Export_Scope_IsJournaledInWords(bool includeSubkeys, bool selectedValues, string suffix)
    {
        using var t = new TestServices(NewFake());
        using var dir = new TempDirectory();
        PickIn(t, dir, "contoso.reg");
        var segment = t.Journal.CurrentSegmentPath;
        var scope = new ExportScope(_contoso, RegistryBitness.Bits32, includeSubkeys, selectedValues ? ["Version"] : null);

        Assert.NotNull(await ExportAsync(t, scope, ExportKind.RegFile5));

        var body = JournalReader.DecryptBody(Assert.Single(JournalReader.ReadRecords(segment)), t.JournalKey);
        Assert.Equal(ContosoPath + suffix, body.Details!["scope"]);
        Assert.Equal("32-bit", body.Details["view"]);
        Assert.DoesNotContain(body.Details.Values, text => text.Contains("Version", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Export_Skipped_ToastOffersTheList()
    {
        var fake = NewFake();
        fake.Deny(_contoso.Child("Locked"));
        using var t = new TestServices(fake);
        using var dir = new TempDirectory();
        var path = PickIn(t, dir, "contoso.reg");

        var result = await ExportAsync(t, _scope, ExportKind.RegFile5);

        Assert.NotNull(result);
        var skipped = Assert.Single(result.Skipped);
        var toast = Assert.Single(t.Notices.Toasts);
        Assert.Equal(NoticeSeverity.Warning, toast.Severity);
        Assert.Equal(EnUs.Get("Export_Done_Title"), toast.Title);
        Assert.Equal(Format("Export_DoneSkipped_Message", result.KeysWritten, result.ValuesWritten, 1, path), toast.Message);
        Assert.Equal(EnUs.Get("Export_ShowSkipped_Label"), toast.ActionLabel);
        Assert.Empty(t.Notices.Shown);

        var list = await RunActionAsync(t, toast);
        Assert.Equal(NoticeSeverity.Warning, list.Severity);
        Assert.Equal(EnUs.Get("Export_Skipped_Title"), list.Title);
        Assert.Equal(Format("Export_Skipped_Message", ContosoPath, 1), list.Message);
        Assert.Equal(Format("Export_SkippedKey_Line", ContosoPath + @"\Locked", skipped.Reason), list.Details);
    }

    // A NUL in a name shows as U+2400 (R133), and the list stops at 1,000 lines.
    [Fact]
    public async Task Export_ManySkipped_ListsTheFirstThousand()
    {
        var fake = new FakeRegistrySource();
        for (var i = 0; i < 1_002; i++)
        {
            fake.SetValue(_contoso, $"v{i}\0", RegValueType.DWord, [1, 0, 0, 0]);
        }

        using var t = new TestServices(fake);
        using var dir = new TempDirectory();
        PickIn(t, dir, "contoso.reg");

        var result = await ExportAsync(t, _scope, ExportKind.RegFile5);

        Assert.NotNull(result);
        Assert.Equal(1_002, result.Skipped.Count);
        var list = await RunActionAsync(t, Assert.Single(t.Notices.Toasts));
        var lines = list.Details!.Split(Environment.NewLine);
        Assert.Equal(1_001, lines.Length);
        Assert.Equal(Format("Export_SkippedValue_Line", ContosoPath, "v0\u2400", result.Skipped[0].Reason), lines[0]);
        Assert.Equal(Format("Export_SkippedMore_Line", 2), lines[^1]);
    }

    [Fact]
    public async Task Export_Cancelled_DeletesThePartialFile_JournalsNothing()
    {
        var fake = NewFake();
        using var source = new WaitingSource(fake);
        using var t = new TestServices(fake, source);
        using var dir = new TempDirectory();
        var path = PickIn(t, dir, "contoso.reg");
        var segment = t.Journal.CurrentSegmentPath;

        var export = await StartAsync(t, _scope, ExportKind.RegFile5);
        await source.Reading.WaitAsync(_timeout, Token);
        t.Time.Advance(OperationRunner.ShowAfter);
        await t.Ui.DrainAsync();
        Assert.True(File.Exists(path + ".partial"));
        Assert.False(File.Exists(path));
        var operation = Assert.Single(t.Services.Operations.Running);
        var title = Format("Export_Running_Title", ContosoPath);
        Assert.Equal(title, operation.Title);
        Assert.Equal(new OperationProgress(title, null, Format("Export_Progress_Detail", 1, ContosoPath)), operation.Progress);
        operation.Cancel();
        source.Release();

        Assert.Null(await export.WaitAsync(_timeout, Token));
        await t.Ui.DrainAsync();
        Assert.False(File.Exists(path + ".partial"));
        Assert.False(File.Exists(path));
        Assert.Empty(JournalReader.ReadRecords(segment));
        Assert.Empty(t.Notices.Toasts);
        Assert.Empty(t.Notices.Shown);
    }

    [Fact]
    public async Task Export_UserCancelsTheDialog_DoesNothing()
    {
        using var t = new TestServices(NewFake());
        t.FileDialogs.SavePath = null;
        var segment = t.Journal.CurrentSegmentPath;

        Assert.Null(await ExportAsync(t, _scope, ExportKind.RegFile5));

        Assert.Equal(0, t.Fake.CallsFor(_hklm));
        Assert.Empty(JournalReader.ReadRecords(segment));
        Assert.Empty(t.Notices.Toasts);
        Assert.Empty(t.Notices.Shown);
    }

    [Fact]
    public async Task Export_KeyCannotBeRead_ShowsAnError_LeavesNoFile()
    {
        var fake = NewFake();
        fake.Deny(_contoso);
        using var t = new TestServices(fake);
        using var dir = new TempDirectory();
        PickIn(t, dir, "contoso.reg");
        var segment = t.Journal.CurrentSegmentPath;

        Assert.Null(await ExportAsync(t, _scope, ExportKind.RegFile5));

        AssertOneError(t);
        Assert.Empty(Directory.EnumerateFileSystemEntries(dir.Path));
        Assert.Empty(JournalReader.ReadRecords(segment));
    }

    // The export fails after it created its .partial file: the file it was to replace stays whole.
    [Fact]
    public async Task Export_FailsWhileWriting_KeepsTheOldFile()
    {
        var fake = NewFake();
        fake.Deny(_contoso);
        using var t = new TestServices(fake);
        using var dir = new TempDirectory();
        var path = PickIn(t, dir, "contoso.reg");
        File.WriteAllBytes(path, [1, 2, 3]);

        Assert.Null(await ExportAsync(t, _scope, ExportKind.RegFile5));

        Assert.Equal<byte>([1, 2, 3], File.ReadAllBytes(path));
        Assert.Equal([path], Directory.EnumerateFileSystemEntries(dir.Path));
    }

    [Fact]
    public async Task Export_WriteFails_KeepsTheOldFile()
    {
        using var t = new TestServices(NewFake());
        using var dir = new TempDirectory();
        var path = PickIn(t, dir, "contoso.reg");
        File.WriteAllBytes(path, [1, 2, 3]);
        Directory.CreateDirectory(path + ".partial");
        var segment = t.Journal.CurrentSegmentPath;

        Assert.Null(await ExportAsync(t, _scope, ExportKind.RegFile5));

        AssertOneError(t);
        Assert.Equal<byte>([1, 2, 3], File.ReadAllBytes(path));
        Assert.True(Directory.Exists(path + ".partial"));
        Assert.Empty(JournalReader.ReadRecords(segment));
    }

    [Fact]
    public async Task Export_LeftoverPartial_IsReplaced()
    {
        using var t = new TestServices(NewFake());
        using var dir = new TempDirectory();
        var path = PickIn(t, dir, "contoso.reg");
        File.WriteAllBytes(path + ".partial", new byte[100_000]);

        Assert.NotNull(await ExportAsync(t, _scope, ExportKind.RegFile5));

        Assert.Equal(ExpectedBytes(t.Fake, _scope, ExportKind.RegFile5), File.ReadAllBytes(path));
        Assert.False(File.Exists(path + ".partial"));
    }

    [Fact]
    public async Task Export_SentToBackground_ToastsOnce()
    {
        var fake = NewFake();
        using var source = new WaitingSource(fake);
        using var t = new TestServices(fake, source);
        using var dir = new TempDirectory();
        PickIn(t, dir, "contoso.reg");

        var export = await StartAsync(t, _scope, ExportKind.RegFile5);
        await source.Reading.WaitAsync(_timeout, Token);
        t.Time.Advance(OperationRunner.ShowAfter);
        await t.Ui.DrainAsync();
        Assert.Single(t.Services.Operations.Running).SendToBackground();
        source.Release();

        Assert.NotNull(await export.WaitAsync(_timeout, Token));
        await t.Ui.DrainAsync();
        Assert.Equal(EnUs.Get("Export_Done_Title"), Assert.Single(t.Notices.Toasts).Title);
        Assert.Empty(t.Notices.Shown);
    }

    [Theory]
    [InlineData("Contoso", "Contoso.reg")]
    [InlineData("a:b*?", "a_b__.reg")]
    [InlineData("a\u0001/b", "a__b.reg")]
    [InlineData("CON", "_CON.reg")]
    [InlineData("nul.txt", "_nul.txt.reg")]
    [InlineData("lpt9", "_lpt9.reg")]
    [InlineData("COM0", "COM0.reg")]
    [InlineData("Console", "Console.reg")]
    [InlineData("name. ", "name.reg")]
    [InlineData("...", "Export.reg")]
    [InlineData(null, "HKEY_LOCAL_MACHINE.reg")]
    public async Task Export_SuggestedName_IsASafeFileName(string? keyName, string expected)
    {
        using var t = new TestServices();
        var key = keyName is null ? _hklm : _hklm.Child("SOFTWARE").Child(keyName);

        await ExportAsync(t, new ExportScope(key, RegistryBitness.Bits64, IncludeSubkeys: true), ExportKind.RegFile5);

        Assert.Equal(expected, t.FileDialogs.LastSaveName);
    }

    [Fact]
    public async Task Export_SuggestedName_IsAtMost100Characters_AndKeepsSurrogatePairsWhole()
    {
        using var t = new TestServices();
        var start = new string('a', 99);
        var key = _hklm.Child(start + "\U0001F41D" + "b");

        await ExportAsync(t, new ExportScope(key, RegistryBitness.Bits64, IncludeSubkeys: true), ExportKind.Csv);

        Assert.Equal(start + ".csv", t.FileDialogs.LastSaveName);
    }

    [Fact]
    public async Task Export_BadArguments_ThrowBeforeTheDialog()
    {
        using var t = new TestServices();
        var export = new ExportViewModel(t.Services);

        await Assert.ThrowsAsync<ArgumentNullException>(() => t.AwaitOnUiAsync(() => export.ExportAsync(null!, ExportKind.Csv)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => t.AwaitOnUiAsync(() => export.ExportAsync(_scope, (ExportKind)99)));

        Assert.Null(t.FileDialogs.LastSaveName);
    }

    private static FakeRegistrySource NewFake()
    {
        var fake = new FakeRegistrySource();
        fake.SetValue(_contoso, "Version", RegValueType.DWord, [1, 0, 0, 0]);
        fake.SetValue(_contoso.Child("Settings"), "", RegValueType.DWord, [2, 0, 0, 0]);
        return fake;
    }

    private static string PickIn(TestServices t, TempDirectory dir, string name)
    {
        var path = Path.Combine(dir.Path, name);
        t.FileDialogs.SavePath = path;
        return path;
    }

    private static Task<Task<ExportResult?>> StartAsync(TestServices t, ExportScope scope, ExportKind kind)
    {
        var export = new ExportViewModel(t.Services);
        return t.RunOnUiAsync(() => export.ExportAsync(scope, kind));
    }

    private static async Task<ExportResult?> ExportAsync(TestServices t, ExportScope scope, ExportKind kind)
    {
        var result = await (await StartAsync(t, scope, kind)).WaitAsync(_timeout, Token);
        await t.Ui.DrainAsync();
        return result;
    }

    private static async Task<Notice> RunActionAsync(TestServices t, Notice toast)
    {
        Assert.NotNull(toast.Action);
        t.Ui.Post(toast.Action);
        await t.Ui.DrainAsync();
        return Assert.Single(t.Notices.Shown);
    }

    private static void AssertOneError(TestServices t)
    {
        var error = Assert.Single(t.Notices.Shown);
        Assert.Equal(NoticeSeverity.Error, error.Severity);
        Assert.Equal(EnUs.Get("Export_Failed_Title"), error.Title);
        Assert.Equal(Format("Export_Failed_Message", ContosoPath), error.Message);
        Assert.False(string.IsNullOrWhiteSpace(error.Details));
        Assert.Empty(t.Notices.Toasts);
    }

    private static byte[] ExpectedBytes(IRegistrySource source, ExportScope scope, ExportKind kind)
    {
        using var stream = new MemoryStream();
        _ = kind switch
        {
            ExportKind.RegFile5 => new RegFileExporter(source).Export(scope, RegFileFormat.Regedit5, stream, null, Token),
            ExportKind.RegFile4 => new RegFileExporter(source).Export(scope, RegFileFormat.Regedit4, stream, null, Token),
            ExportKind.Csv => new TabularExporter(source).Export(scope, TabularFormat.Csv, stream, null, Token),
            _ => new TabularExporter(source).Export(scope, TabularFormat.Json, stream, null, Token),
        };
        return stream.ToArray();
    }

    private static string Format(string key, params object[] arguments) =>
        string.Format(CultureInfo.CurrentCulture, EnUs.Get(key), arguments);

    /// <summary>Holds every read of values until the test releases it, so an export is caught midway.</summary>
    private sealed class WaitingSource(IRegistrySource inner) : IRegistrySource, IDisposable
    {
        private readonly ManualResetEventSlim _gate = new();
        private readonly TaskCompletionSource _reading = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Completes once a read of values waits.</summary>
        public Task Reading => _reading.Task;

        public string DisplayName => inner.DisplayName;

        public SourceCapabilities Capabilities => inner.Capabilities;

        public IReadOnlyList<RootKey> Roots => inner.Roots;

        public void Release() => _gate.Set();

        public KeyDetails QueryKey(RegistryPath path, RegistryBitness bitness) => inner.QueryKey(path, bitness);

        public IEnumerable<KeyEntry> EnumerateSubKeys(
            RegistryPath path, RegistryBitness bitness, CancellationToken cancellationToken = default) =>
            inner.EnumerateSubKeys(path, bitness, cancellationToken);

        public IReadOnlyList<ValueEntry> ReadValues(
            RegistryPath path, RegistryBitness bitness, CancellationToken cancellationToken = default)
        {
            _reading.TrySetResult();
            _gate.Wait(_timeout, CancellationToken.None);
            return inner.ReadValues(path, bitness, cancellationToken);
        }

        public byte[] ReadValueData(RegistryPath path, string valueName, RegistryBitness bitness) =>
            inner.ReadValueData(path, valueName, bitness);

        public KeySecuritySummary GetSecuritySummary(RegistryPath path, RegistryBitness bitness) =>
            inner.GetSecuritySummary(path, bitness);

        public IDisposable Watch(RegistryPath path, RegistryBitness bitness, Action changed) =>
            inner.Watch(path, bitness, changed);

        public void Dispose() => _gate.Dispose();
    }
}
