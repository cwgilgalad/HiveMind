using System.Globalization;
using System.Text;
using HiveMind.Core.Registry;
using HiveMind.Core.Storage;
using HiveMind.Testing.Registry;
using HiveMind.ViewModels.Services;
using HiveMind.ViewModels.Values;

namespace HiveMind.ViewModels.Tests;

// The tests call the list on the UI thread, as the view does, and wait on its tasks or on the UI
// thread's queue. Only Load_EndsOnlyOnceEveryRowIsShown waits a set time, to see that a load has
// not ended; it passes however slow the machine, and an early end can only make it fail. Shown text is built from the en-US .resw, never from an English
// literal (R122, R128). Where Core's English could match the .resw by chance, the list gets a
// localize function that marks every string, so only text that came through it can pass.
public sealed class ValueListViewModelTests
{
    // Bounds every wait, so a broken list fails the test instead of hanging it.
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);

    private static readonly RegistryPath _software = RegistryPath.ForRoot(RootKey.CurrentUser).Child("Software");
    private static readonly RegistryPath _key = _software.Child("Contoso");
    private static readonly DateTimeOffset _keyTime = new(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);

    private static readonly ValueColumn[] _simpleColumns = [ValueColumn.Name, ValueColumn.Type, ValueColumn.Data];

    private static readonly ValueColumn[] _expertColumns =
        [ValueColumn.Name, ValueColumn.Type, ValueColumn.Data, ValueColumn.Decoded, ValueColumn.Size, ValueColumn.LastWrite];

    private static readonly string[] _apples = ["APPLESAUCE", "Color"];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Every sort the list offers, each way.
    public static TheoryData<ValueColumn, bool> EverySort
    {
        get
        {
            var sorts = new TheoryData<ValueColumn, bool>();
            foreach (var column in Enum.GetValues<ValueColumn>())
            {
                sorts.Add(column, false);
                sorts.Add(column, true);
            }

            return sorts;
        }
    }

    [Fact]
    public async Task Load_KeyWithoutDefault_AddsDefaultRowValueNotSet()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.SetValue(_key, "Version", RegValueType.Sz, Utf16("1.0"));
        var list = NewList(fake, ui);

        await LoadAsync(ui, list, _key);

        var first = list.Rows[0];
        Assert.Equal(
            (EnUs.Get("Values_DefaultName"), "REG_SZ", EnUs.Get("Values_ValueNotSet")),
            (first.Name, first.TypeName, first.Data));
        Assert.True(first.IsDefault);
        Assert.False(first.IsMalformed);
        Assert.Null(first.DataNote);
        Assert.Equal(2, list.Rows.Count);

        // R150: the placeholder is a row, not an entry.
        Assert.Equal("Version", Assert.Single(list.Entries).Name);
        Assert.Null(list.EmptyStateText);
        Assert.Null(list.LoadProblem);
    }

    [Fact]
    public async Task Load_DefaultRow_TextComesThroughLocalize()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.SetValue(_key, "Version", RegValueType.Sz, Utf16("1.0"));
        fake.SetValue(_software, string.Empty, RegValueType.Sz, Utf16("set"));
        var list = NewList(fake, ui, Marked);

        await LoadAsync(ui, list, _key);
        var placeholder = list.Rows[0];
        await LoadAsync(ui, list, _software);
        var realDefault = list.Rows[0];

        Assert.Equal((Marked("Values_DefaultName"), Marked("Values_ValueNotSet")), (placeholder.Name, placeholder.Data));
        Assert.Equal((Marked("Values_DefaultName"), "set"), (realDefault.Name, realDefault.Data));
        Assert.True(realDefault.IsDefault);
    }

    [Fact]
    public async Task Load_DefaultFirst_ThenNamesOrdinalIgnoreCase()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();

        // Names where ordinal, ignoring case, differs from a culture's order. The default value goes
        // in last, so the source lists it last.
        string[] names = ["b", "A", "_x", "a2", "Alpha", "B1", "[", "~z", "Zeta", "zeta2", "0"];
        foreach (var name in names)
        {
            fake.SetValue(_key, name, RegValueType.Sz, Utf16(name));
        }

        fake.SetValue(_key, string.Empty, RegValueType.Sz, Utf16("default data"));
        var list = NewList(fake, ui);

        await LoadAsync(ui, list, _key);

        Assert.True(list.Rows[0].IsDefault);
        Assert.Equal((EnUs.Get("Values_DefaultName"), "default data"), (list.Rows[0].Name, list.Rows[0].Data));
        Assert.Equal(names.Order(StringComparer.OrdinalIgnoreCase), list.Rows.Skip(1).Select(row => row.Name));
        Assert.Equal(names.Length + 1, list.Entries.Count);
    }

    [Fact]
    public async Task Load_NamesShowForDisplay()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.SetValue(_key, "a\0b", RegValueType.Sz, Utf16("x"));
        var list = NewList(fake, ui);

        await LoadAsync(ui, list, _key);

        Assert.Equal("a\u2400b", list.Rows[1].Name);
        Assert.Equal("a\0b", Assert.Single(list.Entries).Name);
    }

    [Fact]
    public void Columns_SimpleMode_NameTypeData()
    {
        using var ui = new TestDispatcher();
        var list = NewList(new FakeRegistrySource(), ui);

        Assert.Equal(UiMode.Simple, list.Mode);
        Assert.Equal(_simpleColumns, list.VisibleColumns);
    }

    [Fact]
    public void Columns_ExpertMode_AddsDecodedSizeLastWrite_NeverNote()
    {
        using var ui = new TestDispatcher();
        var list = NewList(new FakeRegistrySource(), ui);
        var changed = new List<string?>();
        list.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        list.Mode = UiMode.Expert;

        Assert.Equal(_expertColumns, list.VisibleColumns);
        Assert.DoesNotContain(ValueColumn.Note, list.VisibleColumns);
        Assert.Contains(nameof(ValueListViewModel.VisibleColumns), changed);

        changed.Clear();
        list.Mode = UiMode.Simple;
        Assert.Equal(_simpleColumns, list.VisibleColumns);
        Assert.Contains(nameof(ValueListViewModel.VisibleColumns), changed);
    }

    [Fact]
    public void LastWriteTooltip_SaysTheTimeIsTheKeys()
    {
        using var ui = new TestDispatcher();
        var list = NewList(new FakeRegistrySource(), ui);

        Assert.Equal(EnUs.Get("Values_Column_LastWrite_Tooltip"), list.LastWriteTooltip);
    }

    [Fact]
    public async Task Filter_MatchesNameOrDataIgnoringCase()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.SetValue(_key, "Color", RegValueType.Sz, Utf16("Apple red"));
        fake.SetValue(_key, "APPLESAUCE", RegValueType.Sz, Utf16("jar"));
        fake.SetValue(_key, "Banana", RegValueType.Sz, Utf16("yellow"));
        fake.SetValue(_key, "Cherry", RegValueType.Sz, Utf16("dark"));
        var list = NewList(fake, ui);
        await LoadAsync(ui, list, _key);

        await SetAsync(ui, () => list.FilterText = "apple");

        Assert.Equal(_apples, list.Rows.Select(row => row.Name));
        Assert.Null(list.EmptyStateText);

        await SetAsync(ui, () => list.FilterText = string.Empty);

        Assert.Equal(5, list.Rows.Count);
        Assert.True(list.Rows[0].IsDefault);
    }

    [Fact]
    public async Task Filter_NoMatches_EmptyStateSaysSo()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        for (var i = 0; i < 12; i++)
        {
            fake.SetValue(_key, string.Create(CultureInfo.InvariantCulture, $"Value{i}"), RegValueType.Sz, Utf16("data"));
        }

        var list = NewList(fake, ui);
        await LoadAsync(ui, list, _key);

        await SetAsync(ui, () => list.FilterText = "xyz");

        Assert.Empty(list.Rows);
        Assert.Equal(Format(EnUs.Get("Values_NoMatches"), "xyz", 12), list.EmptyStateText);

        await SetAsync(ui, () => list.FilterText = string.Empty);

        Assert.Null(list.EmptyStateText);
    }

    [Fact]
    public async Task Filter_NoMatches_OneValue_EmptyStateSaysItsOneValue()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.SetValue(_key, "Only", RegValueType.Sz, Utf16("data"));
        var list = NewList(fake, ui);
        await LoadAsync(ui, list, _key);

        await SetAsync(ui, () => list.FilterText = "xyz");

        Assert.Empty(list.Rows);
        Assert.Equal(Format(EnUs.Get("Values_NoMatchesOne"), "xyz"), list.EmptyStateText);
    }

    [Fact]
    public async Task Filter_HidingTheSelectedRow_ClearsTheSelection()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.SetValue(_key, "Keep", RegValueType.Sz, Utf16("a"));
        fake.SetValue(_key, "Hide", RegValueType.Sz, Utf16("b"));
        var list = NewList(fake, ui);
        await LoadAsync(ui, list, _key);
        var keep = list.Rows.Single(row => row.Name == "Keep");
        var hide = list.Rows.Single(row => row.Name == "Hide");

        await SetAsync(ui, () => list.Selected = keep);
        await SetAsync(ui, () => list.FilterText = "kee");
        Assert.Same(keep, list.Selected);

        await SetAsync(ui, () => list.FilterText = string.Empty);
        await SetAsync(ui, () => list.Selected = hide);
        await SetAsync(ui, () => list.FilterText = "kee");
        Assert.Null(list.Selected);
    }

    [Fact]
    public async Task Load_EmptyKey_EmptyStatePointsToSubkeys()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.AddKey(_key.Child("One"));
        fake.AddKey(_key.Child("Two"));
        fake.AddKey(_key.Child("Three"));
        var list = NewList(fake, ui);

        await LoadAsync(ui, list, _key);

        // R150: the placeholder row stays, and counts count entries only.
        Assert.True(Assert.Single(list.Rows).IsDefault);
        Assert.Empty(list.Entries);
        Assert.Equal(Format(EnUs.Get("Values_NoValues"), 3), list.EmptyStateText);
    }

    [Fact]
    public async Task Load_EmptyKey_OneSubkey_EmptyStateSaysItsOneSubkey()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.AddKey(_key.Child("One"));
        var list = NewList(fake, ui);

        await LoadAsync(ui, list, _key);

        Assert.Equal(EnUs.Get("Values_NoValuesOneSubkey"), list.EmptyStateText);
    }

    [Fact]
    public async Task Load_EmptyKey_NoSubkeys_EmptyStateSaysNoValues()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.AddKey(_key);
        var list = NewList(fake, ui);

        await LoadAsync(ui, list, _key);

        Assert.Equal(EnUs.Get("Values_NoValuesOnly"), list.EmptyStateText);
    }

    [Fact]
    public async Task Load_EmptyKey_SubkeyCountUnreadable_EmptyStateSaysNoValues()
    {
        using var ui = new TestDispatcher();

        // The values read as none, then the key is gone before its subkeys can be counted.
        var source = new ScriptedValuesSource(new FakeRegistrySource());
        source.SetValues(_key, []);
        var list = NewList(source, ui);

        await LoadAsync(ui, list, _key);

        Assert.Equal(EnUs.Get("Values_NoValuesOnly"), list.EmptyStateText);
        Assert.Null(list.LoadProblem);
    }

    [Fact]
    public async Task Load_EmptyKey_FilterHidesThePlaceholder_EmptyStateStillSaysNoValues()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.AddKey(_key);
        var list = NewList(fake, ui);
        await LoadAsync(ui, list, _key);

        await SetAsync(ui, () => list.FilterText = "xyz");

        Assert.Empty(list.Rows);
        Assert.Equal(EnUs.Get("Values_NoValuesOnly"), list.EmptyStateText);
    }

    [Fact]
    public async Task Sort_BySizeDescending()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.SetValue(_key, "small", RegValueType.Binary, new byte[2]);
        fake.SetValue(_key, "big", RegValueType.Binary, new byte[100]);
        fake.SetValue(_key, "zero", RegValueType.Binary, []);
        fake.SetValue(_key, "mid", RegValueType.Binary, new byte[10]);
        fake.SetValue(_key, string.Empty, RegValueType.Binary, new byte[50]);
        var list = NewList(fake, ui);
        await LoadAsync(ui, list, _key);

        await SetAsync(ui, () =>
        {
            list.SortColumn = ValueColumn.Size;
            list.SortDescending = true;
        });

        // R150: the default row stays first, though its 50 bytes would put it second.
        Assert.Equal(
            new[] { (EnUs.Get("Values_DefaultName"), 50L), ("big", 100L), ("mid", 10L), ("small", 2L), ("zero", 0L) },
            list.Rows.Select(row => (row.Name, row.Size)));
    }

    [Theory]
    [MemberData(nameof(EverySort))]
    public async Task Sort_DefaultRowStaysFirst(ValueColumn column, bool descending)
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();

        // A default value with a value on each side of it in most columns: by name, type, data, decoded
        // text and size, one way or the other, an unpinned default row would move.
        fake.SetValue(_key, string.Empty, RegValueType.Sz, Utf16("m"));
        fake.SetValue(_key, "!", RegValueType.Binary, []);
        fake.SetValue(_key, "~", RegValueType.ExpandSz, Utf16("zz%"));
        var list = NewList(fake, ui);
        await LoadAsync(ui, list, _key);

        await SetAsync(ui, () =>
        {
            list.SortColumn = column;
            list.SortDescending = descending;
        });

        Assert.Equal(3, list.Rows.Count);
        Assert.Equal((true, "m"), (list.Rows[0].IsDefault, list.Rows[0].Data));
    }

    [Fact]
    public async Task Mode_Simple_HidesTheSortColumn_SortsByNameAgain()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.SetValue(_key, "a", RegValueType.Binary, new byte[1]);
        fake.SetValue(_key, "b", RegValueType.Binary, new byte[9]);
        var list = NewList(fake, ui);
        await LoadAsync(ui, list, _key);
        await SetAsync(ui, () =>
        {
            list.Mode = UiMode.Expert;
            list.SortColumn = ValueColumn.Size;
            list.SortDescending = true;
        });
        Assert.Equal("b", list.Rows[1].Name);

        await SetAsync(ui, () => list.Mode = UiMode.Simple);

        Assert.Equal((ValueColumn.Name, false), (list.SortColumn, list.SortDescending));
        Assert.Equal("a b", string.Join(' ', list.Rows.Skip(1).Select(row => row.Name)));

        // A column both modes show keeps its sort.
        await SetAsync(ui, () =>
        {
            list.SortColumn = ValueColumn.Type;
            list.SortDescending = true;
            list.Mode = UiMode.Expert;
        });
        Assert.Equal((ValueColumn.Type, true), (list.SortColumn, list.SortDescending));
    }

    [Fact]
    public async Task Load_AccessDenied_SetsLoadProblem_NoException()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var denied = _software.Child("Denied");
        fake.SetValue(_key, "Shown", RegValueType.Sz, Utf16("a"));
        fake.SetValue(denied, "Hidden", RegValueType.Sz, Utf16("b"));
        fake.Deny(denied);
        var list = NewList(fake, ui);
        await LoadAsync(ui, list, _key);

        await LoadAsync(ui, list, denied);

        var problem = Assert.IsType<Notice>(list.LoadProblem);
        Assert.Equal(NoticeSeverity.Warning, problem.Severity);
        Assert.Equal((EnUs.Get("Values_Denied_Title"), EnUs.Get("Values_Denied_Message")), (problem.Title, problem.Message));
        Assert.Empty(list.Rows);
        Assert.Empty(list.Entries);
        Assert.Null(list.EmptyStateText);

        // The next key clears the problem.
        await LoadAsync(ui, list, _key);
        Assert.Null(list.LoadProblem);
        Assert.Equal(2, list.Rows.Count);
    }

    [Fact]
    public async Task Load_MissingKey_SetsLoadProblem_NoException()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var list = NewList(fake, ui);

        await LoadAsync(ui, list, _key);

        var problem = Assert.IsType<Notice>(list.LoadProblem);
        Assert.Equal(NoticeSeverity.Warning, problem.Severity);
        Assert.Equal((EnUs.Get("Values_NotFound_Title"), EnUs.Get("Values_NotFound_Message")), (problem.Title, problem.Message));
        Assert.Empty(list.Rows);
    }

    [Fact]
    public async Task Load_ProtectedHive_NeverCallsTheSource_SaysLocked()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var sam = RegistryPath.ForRoot(RootKey.LocalMachine).Child("SAM");
        fake.SetValue(sam.Child("SAM"), "Secret", RegValueType.Binary, [1]);
        var list = NewList(fake, ui);

        await LoadAsync(ui, list, sam.Child("SAM"));

        var problem = Assert.IsType<Notice>(list.LoadProblem);
        Assert.Equal((EnUs.Get("Values_Locked_Title"), EnUs.Get("Values_Locked_Message")), (problem.Title, problem.Message));
        Assert.Empty(list.Rows);
        Assert.Equal(0, fake.CallsFor(sam));
    }

    [Fact]
    public async Task Load_CalledTwiceQuickly_OnlyTheLastKeyIsShown()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var other = _software.Child("Other");
        fake.SetValue(_key, "FromFirst", RegValueType.Sz, Utf16("1"));
        fake.SetValue(other, "FromSecond", RegValueType.Sz, Utf16("2"));
        var source = new ScriptedValuesSource(fake);
        var gate = source.Hold(_key);
        var list = NewList(source, ui);

        var first = await RunOnUiAsync(ui, () => list.LoadAsync(_key, RegistryBitness.Bits64, _keyTime, Token));
        await gate.Entered.WaitAsync(_timeout, Token);
        await AwaitOnUiAsync(ui, () => list.LoadAsync(other, RegistryBitness.Bits64, _keyTime, Token));

        // The first read now returns, after the second key is shown; the first load ends quietly.
        gate.Open();
        await first.WaitAsync(_timeout, Token);
        await ui.DrainAsync();

        Assert.Equal("FromSecond", Assert.Single(list.Entries).Name);
        Assert.Equal("FromSecond", list.Rows[1].Name);
        Assert.Equal(2, list.Rows.Count);
        Assert.Null(list.LoadProblem);
    }

    [Fact]
    public async Task Load_LastWriteColumn_IsTheKeysLastWriteTime()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.SetValue(_key, "One", RegValueType.Sz, Utf16("1"));
        fake.SetValue(_key, "Two", RegValueType.DWord, [2, 0, 0, 0]);
        var list = NewList(fake, ui);

        await LoadAsync(ui, list, _key);

        Assert.Equal(3, list.Rows.Count);
        Assert.All(list.Rows, row => Assert.Equal(_keyTime, row.LastWrite));

        // The guide's note arrives in M4; M1 leaves it empty.
        Assert.All(list.Rows, row => Assert.Null(row.Note));
    }

    [Fact]
    public async Task Load_SizeIsTheFullDataLength()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.SetValue(_key, "Big", RegValueType.Binary, new byte[ValueEntry.PreviewLimit + 10]);
        fake.SetValue(_key, "Number", RegValueType.QWord, new byte[8]);
        var list = NewList(fake, ui);

        await LoadAsync(ui, list, _key);

        Assert.Equal(ValueEntry.PreviewLimit + 10L, list.Rows.Single(row => row.Name == "Big").Size);
        Assert.Equal(8L, list.Rows.Single(row => row.Name == "Number").Size);
    }

    [Fact]
    public async Task Load_MalformedValue_RowIsMarked()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.SetValue(_key, "Bad", RegValueType.DWord, [1, 2, 3]);
        var list = NewList(fake, ui);

        await LoadAsync(ui, list, _key);

        var row = list.Rows.Single(r => r.Name == "Bad");
        Assert.True(row.IsMalformed);
        Assert.Equal(Format(EnUs.Get("Values_Note_Malformed"), "REG_DWORD", 3), row.DataNote);
        Assert.Equal("01 02 03", row.Data);

        // A screen reader hears the note too.
        Assert.Equal(Spoken("Bad", "REG_DWORD", "01 02 03", row.DataNote!), row.AutomationName);
    }

    [Fact]
    public async Task Load_MalformedOneByte_SaysOneByte()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.SetValue(_key, "Bad", RegValueType.QWord, [7]);
        var list = NewList(fake, ui, Marked);

        await LoadAsync(ui, list, _key);

        var row = list.Rows.Single(r => r.Name == "Bad");
        Assert.True(row.IsMalformed);
        Assert.Equal(Format(Marked("Values_Note_MalformedOneByte"), "REG_QWORD"), row.DataNote);
    }

    [Theory]
    [InlineData(ValueNoteKind.Truncated, "Values_Note_Truncated")]
    [InlineData(ValueNoteKind.NotResolved, "Values_Note_NotResolved")]
    [InlineData(ValueNoteKind.NotNulTerminated, "Values_Note_NotNulTerminated")]
    [InlineData(ValueNoteKind.MissingFinalEmptyString, "Values_Note_MissingFinalEmptyString")]
    public async Task Load_DataNote_ComesFromResources(ValueNoteKind kind, string resourceKey)
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var (type, data) = kind switch
        {
            ValueNoteKind.Truncated => (RegValueType.Binary, new byte[ValueEntry.PreviewLimit + 100]),
            ValueNoteKind.NotResolved => (RegValueType.Sz, Utf16("@shell32.dll,-21787")),
            ValueNoteKind.NotNulTerminated => (RegValueType.Sz, Encoding.Unicode.GetBytes("abc")),
            _ => (RegValueType.MultiSz, Encoding.Unicode.GetBytes("a\0b\0")),
        };
        fake.SetValue(_key, "Noted", type, data);

        // No resolver, so an indirect string stays unresolved.
        var list = NewList(fake, ui, Marked);

        await LoadAsync(ui, list, _key);

        var row = list.Rows.Single(r => r.Name == "Noted");
        var expected = kind == ValueNoteKind.Truncated
            ? Format(Marked(resourceKey), ValueEntry.PreviewLimit, ValueEntry.PreviewLimit + 100)
            : Marked(resourceKey);
        Assert.Equal(expected, row.DataNote);
        Assert.False(row.IsMalformed);
    }

    [Fact]
    public async Task Load_UnknownType_IsNotMalformed_HasNoNote()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var vendorType = new RegValueType(0x2A);
        fake.SetValue(_key, "Vendor", vendorType, [1, 2, 3]);
        var list = NewList(fake, ui);

        await LoadAsync(ui, list, _key);

        var row = list.Rows.Single(r => r.Name == "Vendor");
        Assert.Equal(vendorType.Name, row.TypeName);
        Assert.Equal("01 02 03", row.Data);
        Assert.False(row.IsMalformed);
        Assert.Null(row.DataNote);
        Assert.Equal(Spoken("Vendor", vendorType.Name, "01 02 03"), row.AutomationName);
    }

    [Fact]
    public async Task Load_MultiString_DecodedSummaryComesFromResources()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.SetValue(_key, "List", RegValueType.MultiSz, Encoding.Unicode.GetBytes("a\0b c\0\0"));
        var list = NewList(fake, ui, Marked);

        await LoadAsync(ui, list, _key);

        var row = list.Rows.Single(r => r.Name == "List");
        Assert.Equal(Format(Marked("Values_MultiStringSummary"), 2, "a | b c"), row.Decoded);
        Assert.Null(row.DataNote);
    }

    [Theory]
    [InlineData(1, "Values_MultiStringSummaryOne")]
    [InlineData(0, "Values_MultiStringSummaryNone")]
    public async Task Load_MultiString_OneOrNoItems_HaveTheirOwnSummaries(int items, string resourceKey)
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var data = items == 1 ? "a\0\0" : "\0";
        fake.SetValue(_key, "List", RegValueType.MultiSz, Encoding.Unicode.GetBytes(data));
        var list = NewList(fake, ui, Marked);

        await LoadAsync(ui, list, _key);

        Assert.Equal(Format(Marked(resourceKey), "a"), list.Rows.Single(r => r.Name == "List").Decoded);
    }

    [Fact]
    public async Task Load_20000Values_NoPostedActionAddsMoreThan256Rows()
    {
        using var inner = new TestDispatcher();
        var ui = new RowCountingDispatcher(inner);
        var source = new ScriptedValuesSource(new FakeRegistrySource());
        source.SetValues(_key, [.. Enumerable.Range(0, 20_000).Select(i => new ValueEntry(
            string.Create(CultureInfo.InvariantCulture, $"Value{i:D5}"), RegValueType.DWord, 4, BitConverter.GetBytes(i)))]);
        var list = NewList(source, ui);
        await RunOnUiAsync(ui, () => ui.Watch(list.Rows));

        await AwaitOnUiAsync(ui, () => list.LoadAsync(_key, RegistryBitness.Bits64, _keyTime, Token));
        Assert.Equal(20_001, await RunOnUiAsync(ui, () => list.Rows.Count));
        Assert.Equal(20_000, list.Entries.Count);

        // Filtering and sorting rows already loaded refill the list in batches too.
        await SetAsync(ui, () => list.FilterText = "value1");
        await inner.DrainAsync();
        Assert.Equal(10_000, list.Rows.Count);

        await SetAsync(ui, () => list.SortDescending = true);
        await inner.DrainAsync();
        Assert.Equal("Value19999", list.Rows[0].Name);
        Assert.Equal(10_000, list.Rows.Count);

        Assert.InRange(ui.MostAddedByOneAction, 1, ValueListViewModel.BatchSize);
        Assert.Equal(0, ui.AddedOutsideActions);
        Assert.Equal(256, ValueListViewModel.BatchSize);
    }

    [Fact]
    public async Task Load_EndsOnlyOnceEveryRowIsShown()
    {
        using var inner = new TestDispatcher();
        var ui = new HoldingDispatcher(inner);
        var source = new ScriptedValuesSource(new FakeRegistrySource());
        source.SetValues(_key, [.. Enumerable.Range(0, 1_000).Select(i => new ValueEntry(
            string.Create(CultureInfo.InvariantCulture, $"Value{i:D4}"), RegValueType.DWord, 4, BitConverter.GetBytes(i)))]);
        var list = NewList(source, ui);
        await RunOnUiAsync(inner, () => ui.HoldAfterFirstRow(list.Rows));

        var load = await RunOnUiAsync(inner, () => list.LoadAsync(_key, RegistryBitness.Bits64, _keyTime, Token));
        await ui.Holding.WaitAsync(_timeout, Token);
        await inner.DrainAsync();

        // The first batch is in and the later ones wait, so the load hasn't ended: a caller that
        // awaits it, to select a row say, finds every row there (R150).
        Assert.Equal(ValueListViewModel.BatchSize, await RunOnUiAsync(inner, () => list.Rows.Count));
        Assert.NotSame(load, await Task.WhenAny(load, Task.Delay(TimeSpan.FromMilliseconds(250), Token)));

        await RunOnUiAsync(inner, ui.Release);
        await load.WaitAsync(_timeout, Token);
        Assert.Equal(1_001, await RunOnUiAsync(inner, () => list.Rows.Count));
    }

    [Fact]
    public async Task Load_NeverCallsTheSourceOnTheUiThread()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var empty = _software.Child("Empty");
        var denied = _software.Child("Denied");
        fake.SetValue(_key, "One", RegValueType.Sz, Utf16("1"));
        fake.AddKey(empty.Child("Sub"));
        fake.Deny(denied);
        var list = NewList(fake, ui);

        await LoadAsync(ui, list, _key);
        await SetAsync(ui, () => list.FilterText = "o");
        await SetAsync(ui, () => list.SortColumn = ValueColumn.Data);
        await LoadAsync(ui, list, empty);
        await LoadAsync(ui, list, denied);
        await LoadAsync(ui, list, _software.Child("Missing"));

        Assert.NotEqual(0, fake.CallsFor(_software));
        Assert.Equal(0, fake.CallsOnThread(ui.UiThreadId));
    }

    // R150 as amended: a 64 KiB binary is about 196,000 characters of hex, which no cell can show
    // and no screen reader should speak.
    [Fact]
    public async Task Load_LongBinary_CellIsShortened_FilterMatchesPastTheCut()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var bytes = new byte[ValueEntry.PreviewLimit];
        bytes[^2] = 0xCD;
        bytes[^1] = 0xAB;
        fake.SetValue(_key, "Blob", RegValueType.Binary, bytes);
        var list = NewList(fake, ui);

        await LoadAsync(ui, list, _key);

        var hex = string.Join(' ', bytes.Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
        var row = list.Rows.Single(r => r.Name == "Blob");
        var shown = Format(EnUs.Get("Values_Shortened"), hex[..ValueListViewModel.CellTextLimit]);
        Assert.Equal(shown, row.Data);
        Assert.Equal(Spoken("Blob", RegValueType.Binary.Name, shown), row.AutomationName);

        // The filter matches the whole data, so bytes past the cut still find the row.
        await SetAsync(ui, () => list.FilterText = "CD AB");
        Assert.Same(row, Assert.Single(list.Rows));
    }

    [Fact]
    public async Task Load_LongText_IsCutThroughLocalize_NeverInsideASurrogatePair()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var exact = new string('e', ValueListViewModel.CellTextLimit);
        var before = new string('a', ValueListViewModel.CellTextLimit - 1);
        fake.SetValue(_key, "Exact", RegValueType.Sz, Utf16(exact));
        fake.SetValue(_key, "Smile", RegValueType.Sz, Utf16(before + "\U0001F600" + "bbb"));
        var list = NewList(fake, ui, Marked);

        await LoadAsync(ui, list, _key);

        Assert.Equal(exact, list.Rows.Single(r => r.Name == "Exact").Data);
        Assert.Equal(Format(Marked("Values_Shortened"), before), list.Rows.Single(r => r.Name == "Smile").Data);
    }

    [Fact]
    public async Task Load_LongMultiStringSummary_IsShortened()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        string[] items = [new string('x', 800), new string('y', 800)];
        fake.SetValue(_key, "Lines", RegValueType.MultiSz, Encoding.Unicode.GetBytes(string.Join('\0', items) + "\0\0"));
        var list = NewList(fake, ui, Marked);

        await LoadAsync(ui, list, _key);

        var summary = Format(Marked("Values_MultiStringSummary"), 2, string.Join(" | ", items));
        Assert.Equal(
            Format(Marked("Values_Shortened"), summary[..ValueListViewModel.CellTextLimit]),
            list.Rows.Single(r => r.Name == "Lines").Decoded);
    }

    [Fact]
    public async Task Reload_KeepsTheOldRows_UntilTheNewOnesArrive()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.SetValue(_key, "Start", RegValueType.DWord, [2, 0, 0, 0]);
        fake.SetValue(_key, "Version", RegValueType.Sz, Utf16("1.0"));
        var source = new ScriptedValuesSource(fake);
        var list = NewList(source, ui);
        await LoadAsync(ui, list, _key);
        await SetAsync(ui, () => list.Selected = list.Rows.Single(r => r.Name == "Version"));
        var rows = list.Rows.ToList();
        var entries = list.Entries;
        var selected = list.Selected;

        var gate = source.Hold(_key);
        var reload = await RunOnUiAsync(ui, () => list.ReloadAsync(_key, RegistryBitness.Bits64, _keyTime, Token));
        await gate.Entered.WaitAsync(_timeout, Token);
        await ui.DrainAsync();

        // While the values are read again, the list still shows the old ones.
        Assert.Equal<object>(rows, list.Rows, ReferenceEqualityComparer.Instance);
        Assert.Same(entries, list.Entries);
        Assert.Same(selected, list.Selected);

        fake.SetValue(_key, "Version", RegValueType.Sz, Utf16("2.0.0"));
        gate.Open();
        await reload.WaitAsync(_timeout, Token);
        await ui.DrainAsync();

        Assert.Equal(Utf16("2.0.0"), list.Entries.Single(e => e.Name == "Version").Preview.ToArray());
        Assert.NotNull(list.Selected);
        Assert.NotSame(selected, list.Selected);
        Assert.Equal("Version", list.Selected.Name);
    }

    [Fact]
    public async Task Reload_AfterAProblem_ShowsTheRowsWithoutTheProblem()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var list = NewList(fake, ui);
        await LoadAsync(ui, list, _key);
        Assert.NotNull(list.LoadProblem);

        fake.SetValue(_key, "Only", RegValueType.Sz, Utf16("1"));
        await AwaitOnUiAsync(ui, () => list.ReloadAsync(_key, RegistryBitness.Bits64, _keyTime, Token));
        await ui.DrainAsync();

        Assert.Null(list.LoadProblem);
        Assert.Equal("Only", Assert.Single(list.Entries).Name);
    }

    private static ValueListViewModel NewList(
        IRegistrySource source, IUiDispatcher ui, Func<string, string>? localize = null) =>
        new(source, ui, resolver: null, localize ?? EnUs.Get);

    // Marks a .resw string, so text that came through the list's localize function is told apart
    // from Core's English, which matches some en-US strings word for word.
    private static string Marked(string key) => "<<" + EnUs.Get(key) + ">>";

    private static string Format(string format, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, CompositeFormat.Parse(format), args);

    // A row's screen-reader name, joined as the .resw joins it.
    private static string Spoken(params string[] parts) =>
        parts.Aggregate((name, part) => Format(EnUs.Get("Values_Row_Join"), name, part));

    // A REG_SZ's data, with its terminating NUL.
    private static byte[] Utf16(string text) => Encoding.Unicode.GetBytes(text + "\0");

    private static async Task LoadAsync(TestDispatcher ui, ValueListViewModel list, RegistryPath key)
    {
        await AwaitOnUiAsync(ui, () => list.LoadAsync(key, RegistryBitness.Bits64, _keyTime, Token));
        await ui.DrainAsync();
    }

    // Changes the list on the UI thread, as the view does, then waits for what that posted.
    private static async Task SetAsync(IUiDispatcher ui, Action change)
    {
        await RunOnUiAsync(ui, () =>
        {
            change();
            return true;
        });
        if (ui is TestDispatcher test)
        {
            await test.DrainAsync();
        }
    }

    // Runs a call on the UI thread, as the view makes it, and returns what it returned.
    private static async Task<T> RunOnUiAsync<T>(IUiDispatcher ui, Func<T> call)
    {
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(() =>
        {
            try
            {
                result.SetResult(call());
            }
            catch (Exception ex)
            {
                result.SetException(ex);
            }
        });
        return await result.Task.WaitAsync(_timeout, Token);
    }

    private static async Task RunOnUiAsync(IUiDispatcher ui, Action call) => await RunOnUiAsync(ui, () =>
    {
        call();
        return true;
    });

    // Starts a list call on the UI thread and waits for the task it returns.
    private static async Task AwaitOnUiAsync(IUiDispatcher ui, Func<Task> call) =>
        await (await RunOnUiAsync(ui, call)).WaitAsync(_timeout, Token);
}
