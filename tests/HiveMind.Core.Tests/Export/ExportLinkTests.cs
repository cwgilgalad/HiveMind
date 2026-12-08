using System.Text;
using HiveMind.Core.Export;
using HiveMind.Core.Registry;
using HiveMind.Testing.Registry;
using static HiveMind.Core.Tests.Export.ExportFixture;

namespace HiveMind.Core.Tests.Export;

// R151: an export follows a symbolic link, but never around a loop, never into SAM or SECURITY and
// never deeper than 512 names.
public sealed class ExportLinkTests
{
    private const string Regedit5Header = "Windows Registry Editor Version 5.00\r\n\r\n";
    private const string LinkLoopReason = "The key is a symbolic link back into the export, which would repeat it without end";
    private const string TooDeepReason = "The key is more than 512 levels deep";

    private readonly FakeRegistrySource _fake = new();

    static CancellationToken Token => TestContext.Current.CancellationToken;

    static RegistryPath Hkcr(params string[] names) => RegistryPath.Create(RootKey.ClassesRoot, names);

    static ExportScope ScopeOf(RegistryPath key) => new(key, RegistryBitness.Bits64, IncludeSubkeys: true);

    // A REGEDIT5 export's text, after the BOM.
    string Export(ExportScope scope, out ExportResult result)
    {
        using var stream = new MemoryStream();
        result = new RegFileExporter(_fake).Export(scope, RegFileFormat.Regedit5, stream, progress: null, Token);
        return Encoding.Unicode.GetString(stream.ToArray()[2..]);
    }

    static string Header(RegistryPath key) => "[" + key + "]\r\n";

    [Fact] public void Export_LinkToScopeKey_IsSkippedAsLoop()
    {
        _fake.SetValue(Contoso, "v", RegValueType.Sz, Sz("one"));
        _fake.AddLink(Contoso.Child("Loop"), Contoso);
        var text = Export(Scope(), out var result);
        Assert.Equal(1, result.KeysWritten);
        Assert.Equal(1, result.ValuesWritten);
        Assert.Contains("\"v\"=\"one\"", text, StringComparison.Ordinal);
        Assert.Equal([new SkippedItem(Contoso.Child("Loop"), null, LinkLoopReason)], result.Skipped);
        Assert.DoesNotContain("\\Loop]", text, StringComparison.Ordinal);
    }

    [Fact] public void Export_LinkToAncestorOfScope_IsSkippedAsLoop()
    {
        _fake.SetValue(Contoso, "v", RegValueType.Sz, Sz("one"));
        _fake.AddLink(Contoso.Child("Loop"), Hklm("SOFTWARE"));
        var text = Export(Scope(), out var result);
        Assert.Equal(1, result.KeysWritten);
        Assert.Equal([new SkippedItem(Contoso.Child("Loop"), null, LinkLoopReason)], result.Skipped);
        Assert.DoesNotContain("\\Loop]", text, StringComparison.Ordinal);
    }

    [Fact] public void Export_LinkLoopThroughAnotherLink_IsSkipped()
    {
        var a = Hklm("SOFTWARE", "A");
        var b = Hklm("SOFTWARE", "B");
        _fake.SetValue(a, "inA", RegValueType.Sz, Sz("a"));
        _fake.SetValue(b, "inB", RegValueType.Sz, Sz("b"));
        _fake.AddLink(a.Child("ToB"), b);
        _fake.AddLink(b.Child("ToA"), a);
        var text = Export(ScopeOf(a), out var result);
        Assert.Contains(Header(a.Child("ToB")) + "\"inB\"=\"b\"\r\n", text, StringComparison.Ordinal);
        Assert.Equal(2, result.KeysWritten);
        Assert.Equal([new SkippedItem(a.Child("ToB").Child("ToA"), null, LinkLoopReason)], result.Skipped);
        Assert.DoesNotContain("\\ToA]", text, StringComparison.Ordinal);
    }

    [Fact] public void Export_LinkOutsideTheScope_IsFollowed()
    {
        var other = Hklm("SOFTWARE", "Other");
        _fake.SetValue(Contoso, "v", RegValueType.Sz, Sz("one"));
        _fake.SetValue(other, "x", RegValueType.Sz, Sz("outside"));
        _fake.AddLink(Contoso.Child("Current"), other);
        var text = Export(Scope(), out var result);
        Assert.Contains(Header(Contoso.Child("Current")) + "\"x\"=\"outside\"\r\n", text, StringComparison.Ordinal);
        Assert.Equal(2, result.KeysWritten);
        Assert.Equal(2, result.ValuesWritten);
        Assert.Empty(result.Skipped);
    }

    [Fact] public void Export_LinkToADescendant_IsFollowed()
    {
        var real = Contoso.Child("Real");
        var alias = Contoso.Child("Alias");
        _fake.SetValue(real, "r", RegValueType.Sz, Sz("real"));
        _fake.AddLink(alias, real);
        var text = Export(Scope(), out var result);
        Assert.Contains(Header(real) + "\"r\"=\"real\"\r\n", text, StringComparison.Ordinal);
        Assert.Contains(Header(alias) + "\"r\"=\"real\"\r\n", text, StringComparison.Ordinal);
        Assert.Equal(3, result.KeysWritten);
        Assert.Equal(2, result.ValuesWritten);
        Assert.Empty(result.Skipped);
    }

    [Fact] public void Export_TwoLinksBackToScope_EachSkippedOnce()
    {
        _fake.SetValue(Contoso, "v", RegValueType.Sz, Sz("one"));
        _fake.AddLink(Contoso.Child("First"), Contoso);
        _fake.AddLink(Contoso.Child("Second"), Contoso);
        Export(Scope(), out var result);
        Assert.Equal(1, result.KeysWritten);
        Assert.Equal(
            [
                new SkippedItem(Contoso.Child("First"), null, LinkLoopReason),
                new SkippedItem(Contoso.Child("Second"), null, LinkLoopReason),
            ],
            result.Skipped);
    }

    [Fact] public void Export_UnknownNativePaths_RepeatedTargetIsSkipped()
    {
        var a = Hkcr("A");
        _fake.SetValue(a, "v", RegValueType.Sz, Sz("one"));
        _fake.AddLink(a.Child("Loop"), a);
        Assert.Null(_fake.QueryKey(a, RegistryBitness.Bits64).NativePath);
        var text = Export(ScopeOf(a), out var result);
        Assert.Equal(2, result.KeysWritten);
        Assert.Contains(Header(a), text, StringComparison.Ordinal);
        Assert.Contains(Header(a.Child("Loop")) + "\"v\"=\"one\"\r\n", text, StringComparison.Ordinal);
        Assert.Equal([new SkippedItem(a.Child("Loop").Child("Loop"), null, LinkLoopReason)], result.Skipped);
    }

    [Fact] public void Export_LinkIntoSam_IsSkippedAsLocked()
    {
        _fake.SetValue(Hklm("SAM", "SAM"), "Secret", RegValueType.Sz, Sz("hidden"));
        _fake.SetValue(Contoso, "v", RegValueType.Sz, Sz("one"));
        _fake.AddLink(Contoso.Child("Evil"), Hklm("SAM", "SAM"));
        var text = Export(Scope(), out var result);
        Assert.Contains(new SkippedItem(Contoso.Child("Evil"), null, LockedReason), result.Skipped);
        Assert.Equal(1, result.KeysWritten);
        Assert.DoesNotContain("Secret", text, StringComparison.Ordinal);
        Assert.Equal(0, _fake.CallsFor(Hklm("SAM")));
    }

    [Fact] public void Export_ScopeKeyLinksIntoSecurity_WritesHeaderOnly()
    {
        var scope = Hklm("SOFTWARE", "Policy");
        _fake.SetValue(Hklm("SECURITY", "Policy"), "Secret", RegValueType.Sz, Sz("hidden"));
        _fake.AddLink(scope, Hklm("SECURITY"));
        var text = Export(ScopeOf(scope), out var result);
        Assert.Equal(Regedit5Header, text);
        Assert.Equal(0, result.KeysWritten);
        Assert.Equal(0, result.ValuesWritten);
        Assert.Equal([new SkippedItem(scope, null, LockedReason)], result.Skipped);
        Assert.Equal(0, _fake.CallsFor(Hklm("SECURITY")));
    }

    [Fact] public void Export_ScopeKeyIsLink_IsFollowed()
    {
        var current = Hklm("SOFTWARE", "Current");
        _fake.SetValue(Contoso, "v", RegValueType.Sz, Sz("one"));
        _fake.SetValue(Contoso.Child("Child"), "c", RegValueType.Sz, Sz("two"));
        _fake.AddLink(current, Contoso);
        var text = Export(ScopeOf(current), out var result);
        Assert.Equal(
            Regedit5Header
                + Header(current) + "\"v\"=\"one\"\r\n\r\n"
                + Header(current.Child("Child")) + "\"c\"=\"two\"\r\n\r\n",
            text);
        Assert.Equal(2, result.KeysWritten);
        Assert.Empty(result.Skipped);
    }

    [Fact] public void Export_PastMaxDepth_IsSkippedAsTooDeep()
    {
        var names = Enumerable.Range(0, 513).Select(i => "k" + i).ToArray();
        var deepest = Hklm(names);
        var allowed = deepest.Parent!;
        var scope = allowed.Parent!;
        Assert.Equal(513, deepest.Depth);
        _fake.AddKey(deepest);
        _fake.SetValue(allowed, "v", RegValueType.Sz, Sz("deep"));
        var text = Export(ScopeOf(scope), out var result);
        Assert.Contains(Header(allowed) + "\"v\"=\"deep\"\r\n", text, StringComparison.Ordinal);
        Assert.Equal(2, result.KeysWritten);
        Assert.Equal([new SkippedItem(deepest, null, TooDeepReason)], result.Skipped);
        Assert.DoesNotContain("\\k512]", text, StringComparison.Ordinal);
        Assert.Equal(0, _fake.CallsFor(deepest));
    }

    [Fact] public void TabularExport_LinkToScopeKey_IsSkippedAsLoop()
    {
        _fake.SetValue(Contoso, "v", RegValueType.Sz, Sz("one"));
        _fake.AddLink(Contoso.Child("Loop"), Contoso);
        using var stream = new MemoryStream();
        var result = new TabularExporter(_fake).Export(Scope(), TabularFormat.Csv, stream, progress: null, Token);
        var text = Encoding.UTF8.GetString(stream.ToArray()[3..]);
        Assert.Equal(1, result.KeysWritten);
        Assert.Equal(1, result.ValuesWritten);
        Assert.Contains("HKEY_LOCAL_MACHINE\\SOFTWARE\\Contoso,v,REG_SZ,one,", text, StringComparison.Ordinal);
        Assert.Equal([new SkippedItem(Contoso.Child("Loop"), null, LinkLoopReason)], result.Skipped);
        Assert.DoesNotContain("\\Loop", text, StringComparison.Ordinal);
    }
}
