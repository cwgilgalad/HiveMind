using HiveMind.Core.Registry;
using HiveMind.Testing.Registry;
using HiveMind.ViewModels.Address;

namespace HiveMind.ViewModels.Tests;

// The address bar reads nothing from the .resw: every text it holds is a path or a key name.
public sealed class AddressBarViewModelTests
{
    private const string Sid = FakeRegistrySource.CurrentUserSid;

    private static readonly RegistryPath _hklm = RegistryPath.ForRoot(RootKey.LocalMachine);
    private static readonly RegistryPath _software = _hklm.Child("SOFTWARE");
    private static readonly RegistryPath _contoso = _software.Child("Contoso");
    private static readonly RegistryPath _sam = _hklm.Child("SAM");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Suggestions_PrefixIgnoringCase_AtMost50()
    {
        var fake = new FakeRegistrySource();
        for (var i = 0; i < 60; i++)
        {
            fake.AddKey(_software.Child($"Contoso{i:D2}"));
        }

        fake.AddKey(_software.Child("Fabrikam"));
        var bar = new AddressBarViewModel(fake, Sid);

        // The typed text is kept up to its last backslash; each name is added to it as stored.
        var keys = await bar.GetSuggestionsAsync(@"hklm\software\CONTOSO", RegistryBitness.Bits64, Token);

        Assert.Equal(AddressBarViewModel.MaxSuggestions, keys.Count);
        Assert.Equal(50, AddressBarViewModel.MaxSuggestions);
        Assert.Equal(@"hklm\software\Contoso00", keys[0]);
        Assert.Equal(@"hklm\software\Contoso49", keys[^1]);
        Assert.Equal(keys.Order(StringComparer.OrdinalIgnoreCase), keys);

        var fabrikam = await bar.GetSuggestionsAsync(@"HKLM\SOFTWARE\f", RegistryBitness.Bits64, Token);
        Assert.Equal([@"HKLM\SOFTWARE\Fabrikam"], fabrikam);

        // A name that ends in a space is another key than its twin without one.
        fake.AddKey(_software.Child("Fabrikam ").Child("Spaced"));
        Assert.Equal(
            [@"HKLM\SOFTWARE\Fabrikam \Spaced"],
            await bar.GetSuggestionsAsync(@"HKLM\SOFTWARE\Fabrikam \", RegistryBitness.Bits64, Token));

        // With no backslash, the roots: matched by full or short name, offered by full name.
        var byFullName = await bar.GetSuggestionsAsync("hkey_l", RegistryBitness.Bits64, Token);
        Assert.Equal(["HKEY_LOCAL_MACHINE"], byFullName);
        var byShortName = await bar.GetSuggestionsAsync("hkc", RegistryBitness.Bits64, Token);
        Assert.Equal(["HKEY_CLASSES_ROOT", "HKEY_CURRENT_CONFIG", "HKEY_CURRENT_USER"], byShortName);
    }

    [Fact]
    public async Task Suggestions_NotAPath_Missing_OrBelowSamOrSecurity_AreEmpty()
    {
        var fake = new FakeRegistrySource();
        fake.AddKey(_sam.Child("SAM").Child("Domains"));
        fake.AddKey(_hklm.Child("SECURITY").Child("Policy"));
        var bar = new AddressBarViewModel(fake, Sid);

        Assert.Empty(await bar.GetSuggestionsAsync(@"not a path\x", RegistryBitness.Bits64, Token));
        Assert.Empty(await bar.GetSuggestionsAsync(@"HKLM\Missing\x", RegistryBitness.Bits64, Token));
        Assert.Empty(await bar.GetSuggestionsAsync("nothing", RegistryBitness.Bits64, Token));

        // SEC-06: SAM and SECURITY are never listed.
        Assert.Empty(await bar.GetSuggestionsAsync(@"HKLM\SAM\", RegistryBitness.Bits64, Token));
        Assert.Empty(await bar.GetSuggestionsAsync(@"HKLM\SAM\SAM\D", RegistryBitness.Bits64, Token));
        Assert.Empty(await bar.GetSuggestionsAsync(@"HKLM\security\P", RegistryBitness.Bits64, Token));
        Assert.Equal(0, fake.CallsFor(_sam));
        Assert.Equal(0, fake.CallsFor(_hklm.Child("SECURITY")));
    }

    [Fact]
    public async Task Suggestions_Cancelled_Throw()
    {
        var fake = new FakeRegistrySource();
        fake.AddKey(_contoso);
        var bar = new AddressBarViewModel(fake, Sid);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => bar.GetSuggestionsAsync(@"HKLM\SOFTWARE\", RegistryBitness.Bits64, new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task Siblings_ListTheSegmentsParentsChildren()
    {
        var fake = new FakeRegistrySource();
        fake.AddKey(_contoso.Child("Sub"));
        fake.AddKey(_software.Child("Fabrikam"));
        fake.AddKey(_software.Child("adatum"));
        fake.AddKey(_software.Child("Nul\0Name"));
        fake.AddKey(_hklm.Child("SYSTEM"));
        fake.AddKey(_sam.Child("SAM"));
        var bar = new AddressBarViewModel(fake, Sid);
        bar.Show(_contoso.Child("Sub"));

        var segments = bar.Segments;
        Assert.Equal(4, segments.Count);

        // Sorted ignoring case; a NUL shows as U+2400 (R133).
        var contoso = await bar.GetSiblingsAsync(segments[2], RegistryBitness.Bits64, Token);
        Assert.Equal(["adatum", "Contoso", "Fabrikam", "Nul\u2400Name"], contoso);

        var software = await bar.GetSiblingsAsync(segments[1], RegistryBitness.Bits64, Token);
        Assert.Equal(["SAM", "SOFTWARE", "SYSTEM"], software);

        var sub = await bar.GetSiblingsAsync(segments[3], RegistryBitness.Bits64, Token);
        Assert.Equal(["Sub"], sub);

        // A root's siblings are the roots, named as the root segment is.
        var roots = await bar.GetSiblingsAsync(segments[0], RegistryBitness.Bits64, Token);
        Assert.Equal(["HKCC", "HKCR", "HKCU", "HKLM", "HKU"], roots);
    }

    [Fact]
    public async Task Siblings_BelowSam_OrUnreadable_AreEmpty()
    {
        var fake = new FakeRegistrySource();
        fake.AddKey(_sam.Child("SAM").Child("Domains"));
        fake.AddKey(_contoso.Child("Sub"));
        var bar = new AddressBarViewModel(fake, Sid);

        bar.Show(_sam.Child("SAM").Child("Domains"));
        Assert.Empty(await bar.GetSiblingsAsync(bar.Segments[2], RegistryBitness.Bits64, Token));
        Assert.Empty(await bar.GetSiblingsAsync(bar.Segments[3], RegistryBitness.Bits64, Token));
        Assert.Equal(0, fake.CallsFor(_sam));

        bar.Show(_contoso.Child("Sub"));
        fake.Deny(_contoso);
        Assert.Empty(await bar.GetSiblingsAsync(bar.Segments[3], RegistryBitness.Bits64, Token));
        fake.Remove(_software);
        Assert.Empty(await bar.GetSiblingsAsync(bar.Segments[2], RegistryBitness.Bits64, Token));
    }

    [Fact]
    public void Show_SetsTextAndSegments_InTheDisplayFormat()
    {
        var bar = new AddressBarViewModel(new FakeRegistrySource(), Sid);
        Assert.Equal(PathFormat.Abbreviated, bar.DisplayFormat);
        var changed = new List<string?>();
        bar.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        bar.Show(_contoso);

        Assert.Equal(@"HKLM\SOFTWARE\Contoso", bar.Text);
        Assert.Equal(
            [new BreadcrumbSegment("HKLM", _hklm), new BreadcrumbSegment("SOFTWARE", _software), new BreadcrumbSegment("Contoso", _contoso)],
            bar.Segments);
        Assert.Contains(nameof(AddressBarViewModel.Text), changed);
        Assert.Contains(nameof(AddressBarViewModel.Segments), changed);

        bar.DisplayFormat = PathFormat.Full;
        bar.Show(_contoso);
        Assert.Equal(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso", bar.Text);
        Assert.Equal("HKEY_LOCAL_MACHINE", bar.Segments[0].Text);

        // R133: a NUL in a name shows as U+2400; the segment's path keeps the stored name.
        var nul = _software.Child("a\0b");
        bar.Show(nul);
        Assert.Equal("HKEY_LOCAL_MACHINE\\SOFTWARE\\a\u2400b", bar.Text);
        Assert.Equal(new BreadcrumbSegment("a\u2400b", nul), bar.Segments[^1]);

        // This PC: nothing to show.
        bar.Show(null);
        Assert.Equal(string.Empty, bar.Text);
        Assert.Empty(bar.Segments);
    }

    [Fact]
    public void PathHistory_MostRecentFirst_AtMost50_NoDuplicates()
    {
        var bar = new AddressBarViewModel(new FakeRegistrySource(), Sid);
        var changed = 0;
        bar.PropertyChanged += (_, e) => changed += e.PropertyName == nameof(AddressBarViewModel.PathHistory) ? 1 : 0;

        for (var i = 0; i < 60; i++)
        {
            bar.Remember(_software.Child($"Key{i:D2}"));
        }

        Assert.Equal(60, changed);
        Assert.Equal(AddressBarViewModel.MaxPathHistory, bar.PathHistory.Count);
        Assert.Equal(50, AddressBarViewModel.MaxPathHistory);
        Assert.Equal(@"HKLM\SOFTWARE\Key59", bar.PathHistory[0]);
        Assert.Equal(@"HKLM\SOFTWARE\Key10", bar.PathHistory[^1]);

        // A repeat, ignoring case, moves to the front instead of being added again.
        bar.Remember(_software.Child("KEY30"));
        Assert.Equal(AddressBarViewModel.MaxPathHistory, bar.PathHistory.Count);
        Assert.Equal(@"HKLM\SOFTWARE\KEY30", bar.PathHistory[0]);
        Assert.Single(bar.PathHistory, p => string.Equals(p, @"HKLM\SOFTWARE\Key30", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(@"HKLM\SOFTWARE\Key59", bar.PathHistory[1]);

        // Entries are written in the display format.
        bar.DisplayFormat = PathFormat.Full;
        bar.Remember(_contoso);
        Assert.Equal(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso", bar.PathHistory[0]);
    }

    [Fact]
    public void PathHistory_KeysThatDifferByASpaceAtTheEnd_AreBothKept()
    {
        var bar = new AddressBarViewModel(new FakeRegistrySource(), Sid);
        bar.Remember(_software.Child("Contoso "));
        bar.Remember(_software.Child("Contoso"));
        Assert.Equal(2, bar.PathHistory.Count);

        var restored = new AddressBarViewModel(new FakeRegistrySource(), Sid);
        restored.RestorePathHistory(bar.PathHistory);
        Assert.Equal(bar.PathHistory, restored.PathHistory);
    }

    [Fact]
    public void RestorePathHistory_KeepsTheFirst50DistinctPaths_ThatParse()
    {
        var bar = new AddressBarViewModel(new FakeRegistrySource(), Sid);
        bar.Remember(_contoso);
        string[] saved =
        [
            @"HKLM\SOFTWARE\A",
            "not a path",
            @"hklm\software\a",
            @"HKCU\Software\B",
            .. Enumerable.Range(0, 60).Select(i => $@"HKLM\SOFTWARE\Key{i:D2}"),
        ];

        bar.RestorePathHistory(saved);

        Assert.Equal(AddressBarViewModel.MaxPathHistory, bar.PathHistory.Count);
        Assert.Equal(@"HKLM\SOFTWARE\A", bar.PathHistory[0]);
        Assert.Equal(@"HKCU\Software\B", bar.PathHistory[1]);
        Assert.Equal(@"HKLM\SOFTWARE\Key00", bar.PathHistory[2]);
        Assert.Equal(@"HKLM\SOFTWARE\Key47", bar.PathHistory[^1]);
        Assert.DoesNotContain(@"HKLM\SOFTWARE\Contoso", bar.PathHistory);
    }

    [Fact]
    public async Task ClipboardChip_AppearsForARegistryPath_NotForOtherText()
    {
        var bar = new AddressBarViewModel(new FakeRegistrySource(), Sid);
        var clipboard = new FakeClipboard { Text = @"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso" };
        var changed = 0;
        bar.PropertyChanged += (_, e) => changed += e.PropertyName == nameof(AddressBarViewModel.Chip) ? 1 : 0;

        await bar.CheckClipboardAsync(clipboard);

        var chip = Assert.IsType<ClipboardChip>(bar.Chip);
        Assert.Equal(@"HKLM\SOFTWARE\Contoso", chip.Text);
        Assert.Equal(_contoso, chip.Target.Key);
        Assert.Null(chip.Target.ValueName);
        Assert.Equal(1, changed);

        clipboard.Text = @"reg query ""HKLM\SOFTWARE\Contoso"" /v Start";
        await bar.CheckClipboardAsync(clipboard);
        Assert.Equal("Start", bar.Chip?.Target.ValueName);

        // A native path below the current user's SID is HKCU.
        clipboard.Text = @"\REGISTRY\USER\" + Sid + @"\Software";
        await bar.CheckClipboardAsync(clipboard);
        Assert.Equal(@"HKCU\Software", bar.Chip?.Text);

        foreach (var other in new[] { "just some words", string.Empty, "   ", null })
        {
            clipboard.Text = @"HKLM\SOFTWARE";
            await bar.CheckClipboardAsync(clipboard);
            Assert.NotNull(bar.Chip);

            clipboard.Text = other;
            await bar.CheckClipboardAsync(clipboard);
            Assert.Null(bar.Chip);
        }
    }

    [Fact]
    public async Task ClipboardChip_Over64KiBOfText_IsIgnored()
    {
        const string Path = @"HKLM\SOFTWARE\Contoso";
        var bar = new AddressBarViewModel(new FakeRegistrySource(), Sid);
        Assert.Equal(64 * 1024, AddressBarViewModel.MaxClipboardChars);

        // Exactly 64 KiB of text is read; the spaces around a path are ignored.
        var clipboard = new FakeClipboard { Text = Path + new string(' ', AddressBarViewModel.MaxClipboardChars - Path.Length) };
        await bar.CheckClipboardAsync(clipboard);
        Assert.Equal(Path, bar.Chip?.Text);

        clipboard.Text = Path + new string(' ', AddressBarViewModel.MaxClipboardChars - Path.Length + 1);
        await bar.CheckClipboardAsync(clipboard);
        Assert.Null(bar.Chip);
    }
}
