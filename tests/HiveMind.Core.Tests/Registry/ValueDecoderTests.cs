using System.Globalization;
using System.Text;
using HiveMind.Core.Registry;

namespace HiveMind.Core.Tests.Registry;

public sealed class ValueDecoderTests
{
    static ValueEntry V(RegValueType t, byte[] d, string name = "v", long? length = null) =>
        new(name, t, length ?? d.Length, d);
    static byte[] Sz(string s) => Encoding.Unicode.GetBytes(s + "\0");

    [Fact] public void DWord_ShowsHexAndDecimal() =>
        Assert.Equal("0x00000003 (3)", ValueDecoder.Decode(V(RegValueType.DWord, [3, 0, 0, 0]), null).Data);
    [Fact] public void DWordBigEndian_ReadsBigEndian() =>
        Assert.Equal("0x00000003 (3)", ValueDecoder.Decode(V(RegValueType.DWordBigEndian, [0, 0, 0, 3]), null).Data);
    [Fact] public void QWord_ShowsHexAndDecimal() =>
        Assert.Equal("0x0000000000000003 (3)",
            ValueDecoder.Decode(V(RegValueType.QWord, [3, 0, 0, 0, 0, 0, 0, 0]), null).Data);
    [Fact] public void DWord_MaxValue_IsUnsigned() =>
        Assert.Equal("0xffffffff (4294967295)", ValueDecoder.Decode(V(RegValueType.DWord, [255, 255, 255, 255]), null).Data);
    [Fact] public void Binary_IsLowercaseHexBytes() =>
        Assert.Equal("01 ab ff", ValueDecoder.Decode(V(RegValueType.Binary, [0x01, 0xAB, 0xFF]), null).Data);
    [Fact] public void String_DropsTheTerminator() =>
        Assert.Equal("hello", ValueDecoder.Decode(V(RegValueType.Sz, Sz("hello")), null).Data);
    [Fact] public void ExpandString_DecodedColumnIsExpanded()
    {
        Environment.SetEnvironmentVariable("HIVEMIND_TEST_EXPAND", "expanded");
        var d = ValueDecoder.Decode(V(RegValueType.ExpandSz, Sz("%HIVEMIND_TEST_EXPAND%\\x")), null);
        Assert.Equal("%HIVEMIND_TEST_EXPAND%\\x", d.Data);
        Assert.Equal("expanded\\x", d.Decoded);
    }
    [Fact] public void MultiString_ItemsAndPreview()
    {
        var d = ValueDecoder.Decode(V(RegValueType.MultiSz, Encoding.Unicode.GetBytes("a\0b c\0\0")), null);
        Assert.Equal(["a", "b c"], d.Items);
        Assert.Equal("a b c", d.Data);
        Assert.Equal("2 items: a | b c", d.Decoded);
    }
    [Fact] public void IndirectString_ResolvedIntoDecoded()
    {
        var d = ValueDecoder.Decode(V(RegValueType.Sz, Sz("@shell32.dll,-21769")), new StubResolver("Desktop"));
        Assert.Equal("@shell32.dll,-21769", d.Data);
        Assert.Equal("Desktop", d.Decoded);
    }
    [Fact] public void Decode_IndirectString_ResolverRefuses_ShowsRawText()
    {
        var d = ValueDecoder.Decode(V(RegValueType.Sz, Sz(@"@\\server\share\x.dll,-1")), new StubResolver(null));
        Assert.Equal(@"@\\server\share\x.dll,-1", d.Data);
        Assert.Null(d.Decoded);
        Assert.Equal(ValueDecoder.NotResolvedNote, d.Note);
    }
    [Fact] public void Link_DecodesTheTargetPath() =>
        Assert.Equal(@"\REGISTRY\MACHINE\SYSTEM\ControlSet001",
            ValueDecoder.Decode(V(RegValueType.Link, Encoding.Unicode.GetBytes(@"\REGISTRY\MACHINE\SYSTEM\ControlSet001")), null).Decoded);
    [Theory]
    [InlineData(4u, new byte[] { 1, 2, 3 }, "Malformed: REG_DWORD with 3 bytes")]
    [InlineData(4u, new byte[] { 1, 2, 3, 4, 5 }, "Malformed: REG_DWORD with 5 bytes")]
    [InlineData(11u, new byte[] { 1, 2, 3, 4 }, "Malformed: REG_QWORD with 4 bytes")]
    [InlineData(1u, new byte[] { 0x41, 0, 0x42 }, "Malformed: REG_SZ with an odd byte count")]
    public void Decode_MalformedData_ShowsHexAndNote(uint code, byte[] data, string note)
    {
        var d = ValueDecoder.Decode(V(new RegValueType(code), data), null);
        Assert.True(d.IsMalformed);
        Assert.Equal(note, d.Note);
        Assert.Equal(string.Join(' ', data.Select(b => b.ToString("x2", CultureInfo.InvariantCulture))), d.Data);
    }
    [Fact] public void String_WithoutTerminator_ShownWithNote()
    {
        var d = ValueDecoder.Decode(V(RegValueType.Sz, Encoding.Unicode.GetBytes("abc")), null);
        Assert.Equal("abc", d.Data);
        Assert.False(d.IsMalformed);
        Assert.Equal("Not NUL-terminated", d.Note);
    }
    [Fact] public void MultiString_WithoutFinalEmptyString_ShownWithNote() =>
        Assert.Equal("Missing the final empty string",
            ValueDecoder.Decode(V(RegValueType.MultiSz, Encoding.Unicode.GetBytes("a\0b\0")), null).Note);
    [Fact] public void UnknownType_NamedByCode_ShownAsHex()
    {
        Assert.Equal("REG_0x0000002A", new RegValueType(42).Name);
        var d = ValueDecoder.Decode(V(new RegValueType(42), [0xDE, 0xAD]), null);
        Assert.Equal("de ad", d.Data);
        Assert.False(d.IsMalformed);   // R128: vendors define their own type codes
        Assert.Null(d.Note);
    }
    [Fact] public void NoteKind_NamesEveryNote_OneNoteByPrecedence()
    {
        Assert.Equal(ValueNoteKind.None, ValueDecoder.Decode(V(RegValueType.Sz, Sz("hello")), null).NoteKind);
        Assert.Equal(ValueNoteKind.Malformed, ValueDecoder.Decode(V(RegValueType.DWord, [1, 2, 3]), null).NoteKind);
        Assert.Equal(ValueNoteKind.NotNulTerminated,
            ValueDecoder.Decode(V(RegValueType.Sz, Encoding.Unicode.GetBytes("abc")), null).NoteKind);
        Assert.Equal(ValueNoteKind.MissingFinalEmptyString,
            ValueDecoder.Decode(V(RegValueType.MultiSz, Encoding.Unicode.GetBytes("a\0b\0")), null).NoteKind);
        Assert.Equal(ValueNoteKind.NotResolved,
            ValueDecoder.Decode(V(RegValueType.Sz, Sz("@x.dll,-1")), new StubResolver(null)).NoteKind);
        // Malformed beats Truncated; a cut-short string is never resolved or called unterminated
        Assert.Equal(ValueNoteKind.Malformed,
            ValueDecoder.Decode(V(RegValueType.DWord, new byte[ValueEntry.PreviewLimit], length: 200_000), null).NoteKind);
        var cut = ValueDecoder.Decode(V(RegValueType.Sz, Encoding.Unicode.GetBytes("@x.dll,-1"), length: 200_000),
            new StubResolver("never"));
        Assert.Equal(ValueNoteKind.Truncated, cut.NoteKind);
        Assert.Null(cut.Decoded);
    }
    [Fact] public void Truncated_NotesHowMuchIsShown() =>
        Assert.Equal("Showing the first 65,536 of 104,857,600 bytes",
            ValueDecoder.Decode(V(RegValueType.Binary, new byte[ValueEntry.PreviewLimit], length: 104_857_600), null).Note);

    [Fact]
    public void ExpandString_IndirectString_ResolverGetsTheUnexpandedText()
    {
        var resolver = new StubResolver("Resolved");
        var d = ValueDecoder.Decode(V(RegValueType.ExpandSz, Sz(@"@%TEMP%\x.dll,-1")), resolver);
        Assert.Equal(@"@%TEMP%\x.dll,-1", resolver.Received);
        Assert.Equal(@"@%TEMP%\x.dll,-1", d.Data);
        Assert.Equal("Resolved", d.Decoded);
    }

    [Fact]
    public void Decode_PreviewLongerThanTheLimit_UsesOnlyTheLimit()
    {
        var d = ValueDecoder.Decode(V(RegValueType.Binary, new byte[ValueEntry.PreviewLimit + 10]), null);
        Assert.Equal((ValueEntry.PreviewLimit * 3) - 1, d.Data.Length);
        Assert.Equal("Showing the first 65,536 of 65,546 bytes", d.Note);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(1u)]
    [InlineData(2u)]
    [InlineData(3u)]
    [InlineData(4u)]
    [InlineData(5u)]
    [InlineData(6u)]
    [InlineData(7u)]
    [InlineData(8u)]
    [InlineData(9u)]
    [InlineData(10u)]
    [InlineData(11u)]
    [InlineData(42u)]
    [InlineData(0xFFFFFFFFu)]
    public void Decode_EmptyOneByteAndOddLengths_NeverThrows(uint code)
    {
        // Each two-byte unit: NUL, U+FFFF, '@' (the resolver path) and a lone high surrogate.
        foreach (var size in (int[])[0, 1, 2, 3, 5, 7, 8, 9])
        {
            foreach (var unit in (ushort[])[0x0000, 0xFFFF, 0x0040, 0xD800])
            {
                var data = new byte[size];
                for (var i = 0; i < size; i++)
                {
                    data[i] = (byte)(i % 2 == 0 ? unit : unit >> 8);
                }

                // The full size, then sizes that disagree with the preview: zero, negative, truncated even and odd.
                foreach (var length in (long[])[size, 0, -1, 1_000_000, 1_000_001])
                {
                    var d = ValueDecoder.Decode(V(new RegValueType(code), data, length: length), new StubResolver("x"));
                    Assert.NotNull(d.Data);
                }
            }
        }
    }

    [Fact]
    public void ExpandString_UndefinedNamesAndLonePercentSignsAreKept()
    {
        Environment.SetEnvironmentVariable("HIVEMIND_TEST_EXPAND", "expanded");
        var d = ValueDecoder.Decode(
            V(RegValueType.ExpandSz, Sz("%HIVEMIND_TEST_UNDEFINED% and %HIVEMIND_TEST_EXPAND% at 100%")), null);
        Assert.Equal("%HIVEMIND_TEST_UNDEFINED% and expanded at 100%", d.Decoded);
    }

    [Fact]
    public void ExpandString_ExpansionPastTheLimit_ShowsNoExpansion()
    {
        // R129: 32 references expand to 32,000 characters; 40 would make 40,000, past the 32,768 limit.
        Environment.SetEnvironmentVariable("HIVEMIND_TEST_LONG", new string('x', 1_000));
        var fits = string.Concat(Enumerable.Repeat("%HIVEMIND_TEST_LONG%", 32));
        Assert.Equal(32_000, ValueDecoder.Decode(V(RegValueType.ExpandSz, Sz(fits)), null).Decoded?.Length);

        var tooLong = string.Concat(Enumerable.Repeat("%HIVEMIND_TEST_LONG%", 40));
        var d = ValueDecoder.Decode(V(RegValueType.ExpandSz, Sz(tooLong)), null);
        Assert.Equal(tooLong, d.Data);
        Assert.Null(d.Decoded);
        Assert.Equal(ValueNoteKind.None, d.NoteKind);
    }

    [Theory]
    [InlineData(1u)]
    [InlineData(2u)]
    [InlineData(7u)]
    public void EmptyStringValue_HasNoNote(uint code)
    {
        // R129: zero bytes of REG_SZ, REG_EXPAND_SZ or REG_MULTI_SZ is an ordinary empty string.
        var d = ValueDecoder.Decode(V(new RegValueType(code), []), null);
        Assert.Equal(string.Empty, d.Data);
        Assert.Null(d.Note);
        Assert.Equal(ValueNoteKind.None, d.NoteKind);
        Assert.False(d.IsMalformed);
    }

    [Fact]
    public void MultiString_OnlyTheFinalEmptyString_IsAnEmptyList()
    {
        var d = ValueDecoder.Decode(V(RegValueType.MultiSz, [0, 0]), null);
        Assert.Empty(d.Items!);
        Assert.Equal("0 items", d.Decoded);
        Assert.Null(d.Note);
    }

    private sealed class StubResolver(string? result) : IIndirectStringResolver
    {
        public string? Received { get; private set; }

        public string? Resolve(string indirectString)
        {
            Received = indirectString;
            return result;
        }
    }
}
