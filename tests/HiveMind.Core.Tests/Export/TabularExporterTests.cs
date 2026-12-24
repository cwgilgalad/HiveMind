using System.Text;
using System.Text.Json;
using HiveMind.Core.Export;
using HiveMind.Core.Registry;
using HiveMind.Testing.Registry;
using static HiveMind.Core.Tests.Export.ExportFixture;

namespace HiveMind.Core.Tests.Export;

public sealed class TabularExporterTests
{
    private const string CsvHeader = "Path,Name,Type,Data,LastWriteTime,ClassName\r\n";

    private readonly FakeRegistrySource _fake = Create();

    static CancellationToken Token => TestContext.Current.CancellationToken;

    static byte[] Run(IRegistrySource source, ExportScope scope, TabularFormat format, out ExportResult result)
    {
        using var stream = new MemoryStream();
        result = new TabularExporter(source).Export(scope, format, stream, progress: null, Token);
        return stream.ToArray();
    }

    byte[] Export(TabularFormat format, out ExportResult result) => Run(_fake, Scope(), format, out result);

    // The CSV's text after its UTF-8 BOM.
    string CsvText(ExportScope scope, out ExportResult result)
    {
        var bytes = Run(_fake, scope, TabularFormat.Csv, out result);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        return new UTF8Encoding(false, true).GetString(bytes[3..]);
    }

    string JsonText(ExportScope scope, out ExportResult result) =>
        new UTF8Encoding(false, true).GetString(Run(_fake, scope, TabularFormat.Json, out result));

    // RFC 4180: fields split at commas, records end with CRLF, a quoted field may hold anything and
    // doubles its quotes. The text must end with a CRLF.
    static List<string[]> ParseCsv(string text)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"')
                {
                    field.Append(c);
                }
                else if (i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else
                {
                    quoted = false;
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == ',')
            {
                row.Add(field.ToString());
                field.Clear();
            }
            else if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
            {
                row.Add(field.ToString());
                field.Clear();
                rows.Add([.. row]);
                row.Clear();
                i++;
            }
            else
            {
                field.Append(c);
            }
        }

        Assert.False(quoted);
        Assert.Empty(row);
        Assert.Equal(0, field.Length);
        return rows;
    }

    static JsonElement Last(JsonDocument document) =>
        document.RootElement[document.RootElement.GetArrayLength() - 1];

    [Fact] public void Csv_MatchesGolden_Utf8WithBom()
    {
        var bytes = Export(TabularFormat.Csv, out var result);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        Assert.StartsWith(CsvHeader, Encoding.UTF8.GetString(bytes[3..]));
        Assert.Equal(GoldenBytes("values.csv"), bytes);
        Assert.Equal(2, result.KeysWritten);
        Assert.Equal(10, result.ValuesWritten);
        Assert.Empty(result.Skipped);
    }

    [Theory]
    [InlineData("=1+1")]
    [InlineData("+1")]
    [InlineData("-1")]
    [InlineData("@SUM(A1)")]
    [InlineData("\tx")]
    [InlineData("\rx")]
    public void Csv_FormulaLeadingCharacter_IsPrefixedWithApostrophe(string data)
    {
        var key = Hklm("SOFTWARE", "Formula");
        _fake.SetValue(key, "V", RegValueType.Sz, Sz(data));
        var rows = ParseCsv(CsvText(new ExportScope(key, RegistryBitness.Bits64, IncludeSubkeys: false), out _));
        Assert.Equal(2, rows.Count);
        Assert.StartsWith("'", rows[1][3], StringComparison.Ordinal);
        Assert.Equal("'" + data, rows[1][3]);
    }

    [Fact] public void Csv_FormulaInNameOrClassName_IsPrefixedToo()
    {
        var key = Hklm("SOFTWARE", "Formula");
        _fake.AddKey(key, className: "@cls");
        _fake.SetValue(key, "+name", RegValueType.Sz, Sz("plain"));
        var rows = ParseCsv(CsvText(new ExportScope(key, RegistryBitness.Bits64, IncludeSubkeys: false), out _));
        string[] expected =
            [@"HKEY_LOCAL_MACHINE\SOFTWARE\Formula", "'+name", "REG_SZ", "plain", "2026-01-01T00:00:00.0000000Z", "'@cls"];
        Assert.Equal(expected, rows[1]);
    }

    [Fact] public void Csv_NulCommaAndQuoteInNames_AreKeptInQuotedFields()
    {
        var key = Contoso.Child("k\0,\"ey");
        _fake.SetValue(key, "a\0b,c", RegValueType.Sz, Sz("x\ny"));
        var text = CsvText(new ExportScope(key, RegistryBitness.Bits64, IncludeSubkeys: false), out var result);
        Assert.Contains("\"a\0b,c\"", text, StringComparison.Ordinal);
        var rows = ParseCsv(text);
        Assert.Equal("HKEY_LOCAL_MACHINE\\SOFTWARE\\Contoso\\k\0,\"ey", rows[1][0]);
        Assert.Equal("a\0b,c", rows[1][1]);
        Assert.Equal("x\ny", rows[1][3]);
        Assert.Empty(result.Skipped);
    }

    [Fact] public void Json_MatchesGolden()
    {
        var bytes = Export(TabularFormat.Json, out var result);
        Assert.Equal(GoldenBytes("values.json"), bytes);
        Assert.Equal(10, result.ValuesWritten);
        using var document = JsonDocument.Parse(bytes);
        Assert.Equal(10, document.RootElement.GetArrayLength());
    }

    [Fact] public void Json_NulName_IsKeptWithAnEscape()
    {
        _fake.SetValue(Child, "a\0b", RegValueType.DWord, [0x02, 0x00, 0x00, 0x00]);
        var text = JsonText(Scope(), out var result);
        Assert.Contains("\"name\": \"a\\u0000b\"", text, StringComparison.Ordinal);
        Assert.Empty(result.Skipped);
        using var document = JsonDocument.Parse(text);
        Assert.Equal("a\0b", Last(document).GetProperty("name").GetString());
    }

    [Fact] public void Json_LargeValue_DataHexHoldsEveryByte()
    {
        var data = LargeData();
        _fake.SetValue(Child, "Huge", RegValueType.Binary, data);
        using var document = JsonDocument.Parse(JsonText(Scope(), out _));
        var huge = Last(document);
        Assert.Equal("Huge", huge.GetProperty("name").GetString());
        Assert.Equal(Convert.ToHexStringLower(data), huge.GetProperty("dataHex").GetString());
    }

    // The data column holds the whole value, not the value list's 64 KiB preview.
    [Theory]
    [InlineData(TabularFormat.Csv)]
    [InlineData(TabularFormat.Json)]
    public void Tabular_LargeString_DataHoldsTheWholeValue(TabularFormat format)
    {
        var expected = new string([.. Enumerable.Range(0, 40_000).Select(i => (char)('a' + (i % 26)))]);
        _fake.SetValue(Child, "Huge", RegValueType.Sz, Sz(expected));
        if (format == TabularFormat.Csv)
        {
            Assert.Equal(expected, ParseCsv(CsvText(Scope(), out _))[^1][3]);
        }
        else
        {
            using var document = JsonDocument.Parse(JsonText(Scope(), out _));
            Assert.Equal(expected, Last(document).GetProperty("data").GetString());
        }
    }

    // A registry name or string can hold a lone surrogate, which UTF-8 can't: CSV and JSON write
    // U+FFFD for it rather than throw, and JSON's dataHex still holds the exact bytes.
    [Theory]
    [InlineData(TabularFormat.Csv)]
    [InlineData(TabularFormat.Json)]
    public void Tabular_LoneSurrogate_IsWrittenAsTheReplacementCharacter(TabularFormat format)
    {
        var data = Sz("c\uDC00d");
        _fake.SetValue(Child, "a\uD800b", RegValueType.Sz, data);
        var text = new UTF8Encoding(false, true).GetString(Export(format, out var result));
        Assert.Empty(result.Skipped);
        Assert.Equal(11, result.ValuesWritten);
        if (format == TabularFormat.Csv)
        {
            string[] expected = ["a\uFFFDb", "REG_SZ", "c\uFFFDd"];
            Assert.Equal(expected, ParseCsv(text[1..])[^1][1..4]);
        }
        else
        {
            using var document = JsonDocument.Parse(text);
            var row = Last(document);
            Assert.Equal("a\uFFFDb", row.GetProperty("name").GetString());
            Assert.Equal("c\uFFFDd", row.GetProperty("data").GetString());
            Assert.Equal(Convert.ToHexStringLower(data), row.GetProperty("dataHex").GetString());
        }
    }

    [Fact] public void Tabular_ClassName_IsTheKeys()
    {
        _fake.AddKey(Child, className: "Widget");
        var rows = ParseCsv(CsvText(Scope(), out _));
        Assert.Equal("", rows[1][5]);
        Assert.Equal("Widget", rows[^1][5]);

        using var document = JsonDocument.Parse(JsonText(Scope(), out _));
        Assert.Equal(JsonValueKind.Null, document.RootElement[0].GetProperty("className").ValueKind);
        Assert.Equal("Widget", Last(document).GetProperty("className").GetString());
    }

    [Theory]
    [InlineData(TabularFormat.Csv)]
    [InlineData(TabularFormat.Json)]
    public void Tabular_KeyWithoutValues_CountsButWritesNoRow(TabularFormat format)
    {
        _fake.AddKey(Contoso.Child("Empty"));
        var text = Encoding.UTF8.GetString(Export(format, out var result));
        Assert.Equal(3, result.KeysWritten);
        Assert.Equal(10, result.ValuesWritten);
        Assert.DoesNotContain("Empty", text, StringComparison.Ordinal);
    }

    [Fact] public void Tabular_SubkeyDenied_ContinuesAndReportsIt()
    {
        _fake.Deny(Child);
        var rows = ParseCsv(CsvText(Scope(), out var result));
        Assert.Equal(new SkippedItem(Child, null, DeniedReason), Assert.Single(result.Skipped));
        Assert.Equal(10, rows.Count);
        Assert.Equal(1, result.KeysWritten);
    }

    [Fact] public void Tabular_ProtectedScopeKey_WritesOnlyTheHeader()
    {
        var scope = new ExportScope(Hklm("SECURITY"), RegistryBitness.Bits64, IncludeSubkeys: true);
        Assert.Equal(CsvHeader, CsvText(scope, out var csv));
        Assert.Equal("[]\r\n", JsonText(scope, out var json));
        Assert.Equal(new SkippedItem(Hklm("SECURITY"), null, LockedReason), Assert.Single(csv.Skipped));
        Assert.Equal(new SkippedItem(Hklm("SECURITY"), null, LockedReason), Assert.Single(json.Skipped));
        Assert.Equal(0, _fake.CallsFor(Hklm("SECURITY")));
    }

    [Theory]
    [InlineData(TabularFormat.Csv, "values.csv")]
    [InlineData(TabularFormat.Json, "values.json")]
    public void Tabular_32BitView_WritesTheSameFile(TabularFormat format, string golden)
    {
        var scope = new ExportScope(Contoso, RegistryBitness.Bits32, IncludeSubkeys: true);
        Assert.Equal(GoldenBytes(golden), Run(_fake, scope, format, out _));
    }
}
