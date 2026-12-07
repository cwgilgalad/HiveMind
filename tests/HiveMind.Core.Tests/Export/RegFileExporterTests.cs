using System.Runtime.InteropServices;
using System.Text;
using HiveMind.Core.Export;
using HiveMind.Core.Registry;
using HiveMind.Testing.Registry;
using static HiveMind.Core.Tests.Export.ExportFixture;

namespace HiveMind.Core.Tests.Export;

public sealed class RegFileExporterTests
{
    private const string Regedit5Header = "Windows Registry Editor Version 5.00\r\n\r\n";

    private readonly FakeRegistrySource _fake = Create();

    static CancellationToken Token => TestContext.Current.CancellationToken;

    // Encoding.GetEncoding(1252) needs the provider registered; the provider itself doesn't.
    static Encoding Ansi1252 => CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    static byte[] Run(IRegistrySource source, ExportScope scope, RegFileFormat format, out ExportResult result, IProgress<ExportProgress>? progress = null)
    {
        using var stream = new MemoryStream();
        result = new RegFileExporter(source, Ansi1252).Export(scope, format, stream, progress, Token);
        return stream.ToArray();
    }

    // The file's text: UTF-16 after the BOM for REGEDIT5, code page 1252 for REGEDIT4.
    static string Text(RegFileFormat format, byte[] bytes) =>
        format == RegFileFormat.Regedit5 ? Encoding.Unicode.GetString(bytes[2..]) : Ansi1252.GetString(bytes);

    static string Golden(string name) => File.ReadAllText(GoldenPath(name));

    byte[] Export(RegFileFormat format) => Export(format, out _);

    byte[] Export(RegFileFormat format, out ExportResult result) => Run(_fake, Scope(), format, out result);

    string ExportText(RegFileFormat format) => ExportText(format, out _);

    string ExportText(RegFileFormat format, out ExportResult result) => Text(format, Export(format, out result));

    string ExportText(ExportScope scope, RegFileFormat format, out ExportResult result) =>
        Text(format, Run(_fake, scope, format, out result));

    [Fact] public void Regedit5_MatchesGolden()
    {
        var bytes = Export(RegFileFormat.Regedit5, out var result);
        Assert.Equal(new byte[] { 0xFF, 0xFE }, bytes[..2]);
        Assert.Equal(Golden("regedit5.reg"), Encoding.Unicode.GetString(bytes[2..]));
        Assert.Equal(GoldenBytes("regedit5.reg"), bytes);
        Assert.Equal(2, result.KeysWritten);
        Assert.Equal(10, result.ValuesWritten);
        Assert.Empty(result.Skipped);
    }

    [Fact] public void Regedit4_MatchesGolden_AndIsAnsi()
    {
        var bytes = Export(RegFileFormat.Regedit4, out var result);
        Assert.Equal("REGEDIT4\r\n"u8.ToArray(), bytes[..10]);
        Assert.Equal(GoldenBytes("regedit4.reg"), bytes);
        Assert.Equal(10, result.ValuesWritten);
    }

    [Fact] public void Regedit4_WithoutAnEncoding_UsesTheSystemAnsiCodePage()
    {
        // The fixture is ASCII, which every ANSI code page writes the same way.
        using var stream = new MemoryStream();
        new RegFileExporter(_fake).Export(Scope(), RegFileFormat.Regedit4, stream, progress: null, Token);
        Assert.Equal(GoldenBytes("regedit4.reg"), stream.ToArray());
    }

    [Fact] public void Regedit4_StringOutsideTheCodePage_IsSkippedAndReported()
    {
        _fake.SetValue(Contoso, "Wide", RegValueType.Sz, Sz("\u4E2D"));
        var text = ExportText(RegFileFormat.Regedit4, out var result);
        Assert.Equal(new SkippedItem(Contoso, "Wide", Regedit4Reason), Assert.Single(result.Skipped));
        Assert.DoesNotContain("\"Wide\"", text, StringComparison.Ordinal);
        Assert.Equal(10, result.ValuesWritten);
    }

    [Fact] public void Regedit4_StringInTheCodePage_IsWrittenInIt()
    {
        _fake.SetValue(Contoso, "Caf\u00E9", RegValueType.Sz, Sz("na\u00EFve"));
        _fake.SetValue(Contoso, "Accent", RegValueType.ExpandSz, Sz("\u00E9"));
        var bytes = Export(RegFileFormat.Regedit4, out var result);
        Assert.Empty(result.Skipped);
        var line = Ansi1252.GetBytes("\"Caf\u00E9\"=\"na\u00EFve\"\r\n");
        Assert.True(bytes.AsSpan().IndexOf(line) >= 0);
        Assert.True(bytes.AsSpan().IndexOf("\"Accent\"=hex(2):e9,00\r\n"u8) >= 0);
        Assert.Contains((byte)0xE9, bytes);
    }

    [Fact] public void Regedit4_NamesOutsideTheCodePage_AreSkipped_AKeyWithItsSubtree()
    {
        _fake.SetValue(Contoso, "\u4E2D", RegValueType.Sz, Sz("x"));
        var wide = Contoso.Child("\u4E2D");
        _fake.SetValue(wide.Child("Below"), "V", RegValueType.DWord, [1, 0, 0, 0]);
        Export(RegFileFormat.Regedit4, out var result);
        Assert.Equal(
            new[] { new SkippedItem(Contoso, "\u4E2D", Regedit4Reason), new SkippedItem(wide, null, Regedit4Reason) },
            result.Skipped);
        Assert.Equal(0, _fake.CallsFor(wide));
        Assert.Equal(2, result.KeysWritten);
    }

    [Fact] public void Regedit5_Lines()
    {
        var text = ExportText(RegFileFormat.Regedit5);
        Assert.StartsWith("Windows Registry Editor Version 5.00\r\n\r\n[HKEY_LOCAL_MACHINE\\SOFTWARE\\Contoso]\r\n", text);
        Assert.Contains("@=\"Default text\"\r\n", text);
        Assert.Contains("\"Path\"=\"C:\\\\Program Files\\\\Contoso\"\r\n", text);
        Assert.Contains("\"Quote\"=\"say \\\"hi\\\"\"\r\n", text);
        Assert.Contains("\"Start\"=dword:00000003\r\n", text);
        Assert.Contains("\"Big\"=hex(b):08,07,06,05,04,03,02,01\r\n", text);
        Assert.Contains("\"None\"=hex(0):", text);
        Assert.Contains("[HKEY_LOCAL_MACHINE\\SOFTWARE\\Contoso\\Child]\r\n\"Flag\"=dword:00000001\r\n", text);
        Assert.EndsWith("\"Flag\"=dword:00000001\r\n\r\n", text);
    }

    [Fact] public void Regedit5_LongHex_WrapsAt80WithBackslashAndTwoSpaces()
    {
        var lines = ExportText(RegFileFormat.Regedit5).Split("\r\n");
        var blob = lines.SkipWhile(l => !l.StartsWith("\"Blob\"", StringComparison.Ordinal))
            .TakeWhile(l => l.Length > 0 && !l.StartsWith("\"E", StringComparison.Ordinal)).ToList();
        Assert.True(blob.Count > 1);
        Assert.All(blob, l => Assert.True(l.Length <= 80));
        Assert.All(blob[..^1], l => Assert.EndsWith(",\\", l));
        Assert.All(blob[1..], l => Assert.StartsWith("  ", l));
    }

    [Fact] public void Regedit5_LongValueName_WrapsAfterEachByteOnceTheLineReachesColumn77()
    {
        // R148: the line breaks after a byte's comma once the line holds 77 characters or more.
        var name = new string('n', 100);
        _fake.SetValue(Contoso, name, RegValueType.Binary, [1, 2, 3]);
        var text = ExportText(RegFileFormat.Regedit5);
        Assert.Contains("\"" + name + "\"=hex:01,\\\r\n  02,03\r\n", text);
    }

    [Fact] public void Regedit5_LargeValue_IsReadAndWrittenInFull()
    {
        var data = LargeData();
        _fake.SetValue(Contoso, "Huge", RegValueType.Binary, data);
        var lines = ExportText(RegFileFormat.Regedit5).Split("\r\n");
        var entry = lines.SkipWhile(l => !l.StartsWith("\"Huge\"=hex:", StringComparison.Ordinal))
            .TakeWhile(l => l.Length > 0 && (l.StartsWith("\"Huge\"", StringComparison.Ordinal) || l.StartsWith("  ", StringComparison.Ordinal)))
            .Select(l => l.Replace("\"Huge\"=hex:", "", StringComparison.Ordinal).Trim().TrimEnd('\\'));
        var hex = string.Concat(entry).Replace(",", "", StringComparison.Ordinal);
        Assert.Equal(Convert.ToHexStringLower(data), hex);
    }

    // R148 as amended: an unterminated or NUL-padded string is quoted, as regedit's own export writes
    // it; an import then stores the text with one NUL.
    [Theory]
    [InlineData(new byte[] { 0x61, 0x00 }, "a")]
    [InlineData(new byte[] { 0x61, 0x00, 0x00, 0x00, 0x00, 0x00 }, "a")]
    [InlineData(new byte[] { 0x00, 0x00, 0x00, 0x00 }, "")]
    public void Regedit5_UnterminatedOrPaddedString_IsQuoted(byte[] data, string text)
    {
        _fake.SetValue(Contoso, "S", RegValueType.Sz, data);
        var exported = ExportText(RegFileFormat.Regedit5, out var result);
        Assert.Contains("\"S\"=\"" + text + "\"\r\n", exported);
        Assert.Empty(result.Skipped);
    }

    [Theory]
    [InlineData(new byte[] { 0x61, 0x00, 0x0A, 0x00, 0x00, 0x00 }, "61,00,0a,00,00,00")]
    [InlineData(new byte[] { 0x0D, 0x00, 0x00, 0x00 }, "0d,00,00,00")]
    [InlineData(new byte[] { 0x61, 0x00, 0x00 }, "61,00,00")]
    [InlineData(new byte[] { 0x61, 0x00, 0x00, 0x00, 0x62, 0x00, 0x00, 0x00 }, "61,00,00,00,62,00,00,00")]
    [InlineData(new byte[] { 0x61, 0x00, 0x00, 0x00, 0x62, 0x00 }, "61,00,00,00,62,00")]
    public void Regedit5_StringThatCantBeQuoted_IsWrittenAsHex1(byte[] data, string hex)
    {
        // R148 as amended: a CR or LF, an odd length, or text after a NUL keeps the exact bytes as
        // hex(1), where regedit's own export would lose some of them.
        _fake.SetValue(Contoso, "S", RegValueType.Sz, data);
        var text = ExportText(RegFileFormat.Regedit5, out var result);
        Assert.Contains("\"S\"=hex(1):" + hex + "\r\n", text);
        Assert.Empty(result.Skipped);
    }

    [Fact] public void Regedit5_EmptyString_IsWrittenAsEmptyQuotes()
    {
        _fake.SetValue(Contoso, "S", RegValueType.Sz, []);
        Assert.Contains("\"S\"=\"\"\r\n", ExportText(RegFileFormat.Regedit5));
    }

    [Fact] public void Regedit4_UnterminatedString_IsQuoted()
    {
        _fake.SetValue(Contoso, "S", RegValueType.Sz, [0x61, 0x00]);
        var exported = ExportText(RegFileFormat.Regedit4, out var result);
        Assert.Contains("\"S\"=\"a\"\r\n", exported);
        Assert.Empty(result.Skipped);
    }

    [Theory]
    [InlineData(new byte[] { 0x61, 0x00, 0x0A, 0x00, 0x00, 0x00 })]
    [InlineData(new byte[] { 0x61, 0x00, 0x00 })]
    [InlineData(new byte[] { 0x61, 0x00, 0x00, 0x00, 0x62, 0x00, 0x00, 0x00 })]
    public void Regedit4_StringThatCantBeQuoted_IsSkipped(byte[] data)
    {
        _fake.SetValue(Contoso, "S", RegValueType.Sz, data);
        var text = ExportText(RegFileFormat.Regedit4, out var result);
        Assert.Equal(new SkippedItem(Contoso, "S", Regedit4Reason), Assert.Single(result.Skipped));
        Assert.DoesNotContain("\"S\"=", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(3u, "hex:")]
    [InlineData(5u, "hex(5):")]
    [InlineData(6u, "hex(6):")]
    [InlineData(8u, "hex(8):")]
    [InlineData(10u, "hex(a):")]
    [InlineData(0x2Au, "hex(2a):")]
    public void Regedit5_OtherTypes_AreHexWithTheirCodeInLowercase(uint code, string prefix)
    {
        _fake.SetValue(Contoso, "T", new RegValueType(code), [0xAB, 0x01, 0x00, 0x00]);
        Assert.Contains("\"T\"=" + prefix + "ab,01,00,00\r\n", ExportText(RegFileFormat.Regedit5));
    }

    [Fact] public void Regedit5_DwordOfAnotherLength_IsHex4()
    {
        _fake.SetValue(Contoso, "Short", RegValueType.DWord, [0x01, 0x02]);
        Assert.Contains("\"Short\"=hex(4):01,02\r\n", ExportText(RegFileFormat.Regedit5));
    }

    [Fact] public void Regedit5_ValueNames_AreEscapedLikeStrings()
    {
        _fake.SetValue(Contoso, "a\\\"b", RegValueType.DWord, [0x02, 0x00, 0x00, 0x00]);
        Assert.Contains("\"a\\\\\\\"b\"=dword:00000002\r\n", ExportText(RegFileFormat.Regedit5));
    }

    // A lone surrogate is a code unit like any other to the registry: REGEDIT5 writes it as it is,
    // and REGEDIT4, whose code page can't hold it, skips the name or string that holds it.
    [Fact] public void Export_LoneSurrogate_IsKeptInRegedit5AndSkippedInRegedit4()
    {
        _fake.SetValue(Contoso, "a\uD800b", RegValueType.DWord, [0x02, 0x00, 0x00, 0x00]);
        _fake.SetValue(Contoso, "Lone", RegValueType.Sz, Sz("c\uDC00d"));
        var bytes = Export(RegFileFormat.Regedit5, out var result5);
        Assert.Empty(result5.Skipped);
        Assert.Equal(12, result5.ValuesWritten);
        Assert.True(bytes.AsSpan().IndexOf(MemoryMarshal.AsBytes("\"a\uD800b\"=dword:00000002\r\n".AsSpan())) >= 0);
        Assert.True(bytes.AsSpan().IndexOf(MemoryMarshal.AsBytes("\"Lone\"=\"c\uDC00d\"\r\n".AsSpan())) >= 0);

        Export(RegFileFormat.Regedit4, out var result4);
        Assert.Equal(
            new[] { new SkippedItem(Contoso, "a\uD800b", Regedit4Reason), new SkippedItem(Contoso, "Lone", Regedit4Reason) },
            result4.Skipped);
    }

    [Fact] public void Export_NulNamedValue_IsSkippedAndReported()
    {
        _fake.SetValue(Contoso, "a\0b", RegValueType.Sz, Sz("x"));
        Export(RegFileFormat.Regedit5, out var result);
        var s = Assert.Single(result.Skipped);
        Assert.Equal("a\0b", s.ValueName);
        Assert.Equal("The name contains a NUL character, which .reg files can't carry", s.Reason);
    }

    [Fact] public void Export_NulNamedKey_IsSkippedWithItsSubtree()
    {
        var odd = Contoso.Child("a\0b");
        _fake.SetValue(odd.Child("Below"), "V", RegValueType.DWord, [1, 0, 0, 0]);
        Export(RegFileFormat.Regedit5, out var result);
        Assert.Equal(new SkippedItem(odd, null, NulReason), Assert.Single(result.Skipped));
        Assert.Equal(0, _fake.CallsFor(odd));
        Assert.Equal(2, result.KeysWritten);
    }

    [Fact] public void Export_LineBreakInAName_IsSkippedAndReported()
    {
        // A name written raw would start a new line, which an import reads as a key or a value.
        var key = Contoso.Child("c\nd");
        _fake.SetValue(Contoso, "a\r\nb", RegValueType.Sz, Sz("x"));
        _fake.AddKey(key);
        var text = ExportText(RegFileFormat.Regedit5, out var result);
        Assert.Equal(
            new[] { new SkippedItem(Contoso, "a\r\nb", LineBreakReason), new SkippedItem(key, null, LineBreakReason) },
            result.Skipped);
        Assert.Equal(0, _fake.CallsFor(key));
        Assert.DoesNotContain("\"a", text, StringComparison.Ordinal);
    }

    [Fact] public void Export_SubkeyDeniedMidWalk_ContinuesAndReportsIt()
    {
        _fake.Deny(Child);
        var text = ExportText(RegFileFormat.Regedit5, out var result);
        Assert.Equal(1, result.KeysWritten);
        Assert.Equal(new SkippedItem(Child, null, "Access denied"), Assert.Single(result.Skipped));
        Assert.DoesNotContain("Child", text, StringComparison.Ordinal);
    }

    [Fact] public void Export_SubkeyUnreadable_ContinuesAndReportsIt()
    {
        var later = Contoso.Child("Later");
        _fake.SetValue(later, "X", RegValueType.DWord, [0x02, 0x00, 0x00, 0x00]);
        var source = new FaultySource(_fake) { FailingKey = Child, Failure = RegistrySourceFailure.Unavailable };
        var text = Text(RegFileFormat.Regedit5, Run(source, Scope(), RegFileFormat.Regedit5, out var result));
        Assert.Equal(new SkippedItem(Child, null, UnreadableReason), Assert.Single(result.Skipped));
        Assert.Contains("[HKEY_LOCAL_MACHINE\\SOFTWARE\\Contoso\\Later]\r\n\"X\"=dword:00000002\r\n", text);
        Assert.Equal(2, result.KeysWritten);
    }

    [Fact] public void Export_KeyDeletedMidWalk_ContinuesAndReportsIt()
    {
        var progress = new SyncProgress<ExportProgress>(p =>
        {
            if (p.Current == Child)
            {
                _fake.Remove(Child);
            }
        });
        var text = Text(RegFileFormat.Regedit5, Run(_fake, Scope(), RegFileFormat.Regedit5, out var result, progress));
        Assert.Equal(new SkippedItem(Child, null, "The key was deleted during the export"), Assert.Single(result.Skipped));
        Assert.Equal(1, result.KeysWritten);
        Assert.EndsWith("\"None\"=hex(0):00,ff\r\n\r\n", text);
    }

    [Theory]
    [InlineData(RegistrySourceFailure.AccessDenied, "Access denied")]
    [InlineData(RegistrySourceFailure.Unavailable, "The key couldn't be read")]
    public void Export_LargeValueReadFails_IsSkippedAndReported(RegistrySourceFailure failure, string reason)
    {
        _fake.SetValue(Contoso, "Huge", RegValueType.Binary, LargeData());
        var source = new FaultySource(_fake) { FailingValue = "Huge", Failure = failure };
        Run(source, Scope(), RegFileFormat.Regedit5, out var result);
        Assert.Equal(new SkippedItem(Contoso, "Huge", reason), Assert.Single(result.Skipped));
        Assert.Equal(10, result.ValuesWritten);
    }

    [Fact] public void Export_LargeValueDeletedBeforeItsRead_IsLeftOutQuietly()
    {
        _fake.SetValue(Contoso, "Huge", RegValueType.Binary, LargeData());
        var source = new FaultySource(_fake) { FailingValue = "Huge", Failure = RegistrySourceFailure.NotFound };
        var text = Text(RegFileFormat.Regedit5, Run(source, Scope(), RegFileFormat.Regedit5, out var result));
        Assert.Empty(result.Skipped);
        Assert.Equal(10, result.ValuesWritten);
        Assert.DoesNotContain("Huge", text, StringComparison.Ordinal);
    }

    [Fact] public void Export_HklmRoot_SkipsSamAndSecurityWithoutReadingThem()
    {
        var sam = Hklm("SAM");
        var security = Hklm("SECURITY");
        _fake.SetValue(sam.Child("Domains"), "V", RegValueType.DWord, [1, 0, 0, 0]);
        _fake.AddKey(security);
        var scope = new ExportScope(RegistryPath.ForRoot(RootKey.LocalMachine), RegistryBitness.Bits64, IncludeSubkeys: true);
        var text = ExportText(scope, RegFileFormat.Regedit5, out var result);
        Assert.Equal(
            new[] { new SkippedItem(sam, null, "SAM and SECURITY are locked"), new SkippedItem(security, null, "SAM and SECURITY are locked") },
            result.Skipped);
        Assert.Equal(0, _fake.CallsFor(sam));
        Assert.Equal(0, _fake.CallsFor(security));
        Assert.StartsWith(Regedit5Header + "[HKEY_LOCAL_MACHINE]\r\n\r\n[HKEY_LOCAL_MACHINE\\SOFTWARE]\r\n\r\n", text);
        Assert.Contains("[HKEY_LOCAL_MACHINE\\SOFTWARE\\Contoso\\Child]\r\n", text);
    }

    [Fact] public void Export_ProtectedScopeKey_WritesOnlyTheHeader()
    {
        var sam = Hklm("SAM", "SAM");
        _fake.AddKey(sam);
        var text = ExportText(new ExportScope(sam, RegistryBitness.Bits64, IncludeSubkeys: true), RegFileFormat.Regedit5, out var result);
        Assert.Equal(Regedit5Header, text);
        Assert.Equal(0, result.KeysWritten);
        Assert.Equal(0, result.ValuesWritten);
        Assert.Equal(new SkippedItem(sam, null, LockedReason), Assert.Single(result.Skipped));
        Assert.Equal(0, _fake.CallsFor(Hklm("SAM")));
    }

    [Theory]
    [InlineData(RegFileFormat.Regedit5, "Windows Registry Editor Version 5.00")]
    [InlineData(RegFileFormat.Regedit4, "REGEDIT4")]
    public void Export_32BitView_AddsTheImportComment(RegFileFormat format, string header)
    {
        var scope = new ExportScope(Contoso, RegistryBitness.Bits32, IncludeSubkeys: true);
        var text = ExportText(scope, format, out _);
        Assert.StartsWith(
            header + "\r\n\r\n; Exported from the 32-bit registry view. Import with: reg import <file> /reg:32\r\n\r\n"
            + "[HKEY_LOCAL_MACHINE\\SOFTWARE\\Contoso]\r\n",
            text);
    }

    [Fact] public void Export_ValueNames_FilterOnlyTheScopeKey()
    {
        _fake.SetValue(Child, "Other", RegValueType.DWord, [0x02, 0x00, 0x00, 0x00]);
        var scope = new ExportScope(Contoso, RegistryBitness.Bits64, IncludeSubkeys: true, ["start", "Missing", ""]);
        var text = ExportText(scope, RegFileFormat.Regedit5, out var result);
        Assert.Equal(
            Regedit5Header
            + "[HKEY_LOCAL_MACHINE\\SOFTWARE\\Contoso]\r\n@=\"Default text\"\r\n\"Start\"=dword:00000003\r\n\r\n"
            + "[HKEY_LOCAL_MACHINE\\SOFTWARE\\Contoso\\Child]\r\n\"Flag\"=dword:00000001\r\n\"Other\"=dword:00000002\r\n\r\n",
            text);
        Assert.Equal(4, result.ValuesWritten);
        Assert.Empty(result.Skipped);
    }

    [Fact] public void Export_WithoutSubkeys_WritesOnlyTheKey()
    {
        var scope = new ExportScope(Contoso, RegistryBitness.Bits64, IncludeSubkeys: false);
        var text = ExportText(scope, RegFileFormat.Regedit5, out var result);
        Assert.Equal(1, result.KeysWritten);
        Assert.Equal(9, result.ValuesWritten);
        Assert.DoesNotContain("Child", text, StringComparison.Ordinal);
        Assert.Equal(0, _fake.CallsFor(Child));
    }

    [Fact] public void Export_ScopeKeyMissing_Throws()
    {
        var scope = new ExportScope(Hklm("Nope"), RegistryBitness.Bits64, IncludeSubkeys: true);
        var ex = Assert.Throws<RegistrySourceException>(() => Run(_fake, scope, RegFileFormat.Regedit5, out _));
        Assert.Equal(RegistrySourceFailure.NotFound, ex.Failure);
    }

    [Fact] public void Export_ReportsProgressOncePerKey()
    {
        var seen = new List<ExportProgress>();
        Run(_fake, Scope(), RegFileFormat.Regedit5, out _, new SyncProgress<ExportProgress>(seen.Add));
        Assert.Equal(new[] { new ExportProgress(1, Contoso), new ExportProgress(2, Child) }, seen);
    }

    [Fact] public void Export_Cancelled_ThrowsOperationCanceled()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var progress = new SyncProgress<ExportProgress>(p =>
        {
            if (p.Current == Child)
            {
                cancellation.Cancel();
            }
        });
        using var stream = new MemoryStream();
        var exporter = new RegFileExporter(_fake, Ansi1252);
        Assert.Throws<OperationCanceledException>(
            () => exporter.Export(Scope(), RegFileFormat.Regedit5, stream, progress, cancellation.Token));
    }
}
