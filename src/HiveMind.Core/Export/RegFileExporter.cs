using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using HiveMind.Core.Registry;

namespace HiveMind.Core.Export;

/// <summary>
/// Exports keys as the .reg files regedit imports (IO-01): REGEDIT5 in UTF-16 LE with a byte order
/// mark, or REGEDIT4 in the ANSI code page. Lines end with CRLF on any OS (R126). SAM and SECURITY are
/// never read (SEC-06).
/// </summary>
public sealed class RegFileExporter
{
    private readonly IRegistrySource _source;
    private readonly Encoding _ansiEncoding;

    /// <summary>Creates the exporter.</summary>
    /// <param name="source">The registry to read.</param>
    /// <param name="ansiEncoding">
    /// REGEDIT4's code page, or <see langword="null"/> for the system's ANSI code page (1252 where the
    /// system has none the code-pages provider knows, as on Linux). A character the code page can't
    /// hold exactly is never replaced: its name or value is skipped and reported.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is null.</exception>
    public RegFileExporter(IRegistrySource source, Encoding? ansiEncoding = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        _source = source;

        // A clone whose encoder throws, so no character turns into "?" or a best-fit look-alike.
        var encoding = (Encoding)(ansiEncoding ?? SystemAnsiEncoding()).Clone();
        encoding.EncoderFallback = EncoderFallback.ExceptionFallback;
        _ansiEncoding = encoding;
    }

    /// <summary>
    /// Exports <paramref name="scope"/> to <paramref name="destination"/>, which is left open. A key
    /// or value the format can't carry, or a subkey that can't be read, is skipped and reported in
    /// the result; the export goes on without it.
    /// </summary>
    /// <param name="scope">What to export.</param>
    /// <param name="format">The .reg format to write.</param>
    /// <param name="destination">The stream to write the file to.</param>
    /// <param name="progress">Told of each key before it is read.</param>
    /// <param name="cancellationToken">Stops the export, which throws.</param>
    /// <returns>What was written and what was skipped.</returns>
    /// <exception cref="RegistrySourceException">The scope's own key can't be read.</exception>
    /// <exception cref="OperationCanceledException">The export was cancelled.</exception>
    public ExportResult Export(
        ExportScope scope,
        RegFileFormat format,
        Stream destination,
        IProgress<ExportProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ExportWalker.Validate(scope, destination);
        if (!Enum.IsDefined(format))
        {
            throw new ArgumentOutOfRangeException(nameof(format), format, "The format is not one HiveMind knows.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var target = new RegFileTarget(destination, format == RegFileFormat.Regedit4 ? _ansiEncoding : null, scope.Bitness);
        var result = ExportWalker.Walk(_source, scope, target, progress, cancellationToken);
        target.Flush();
        return result;
    }

    // The code-pages provider gives the system's ANSI code page for 0, and nothing where there is none
    // it knows (Linux, or Windows using UTF-8 as its ANSI code page).
    private static Encoding SystemAnsiEncoding() =>
        CodePagesEncodingProvider.Instance.GetEncoding(0) ?? CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    private sealed class RegFileTarget : IExportTarget
    {
        // R148: after a byte's comma, a line that has reached this many characters wraps.
        private const int WrapColumn = 77;
        private const string HexDigits = "0123456789abcdef";

        private readonly TextSink _sink;

        // REGEDIT4's strict code page, or null for REGEDIT5.
        private readonly Encoding? _ansiEncoding;

        public RegFileTarget(Stream destination, Encoding? ansiEncoding, RegistryBitness bitness)
        {
            _ansiEncoding = ansiEncoding;
            _sink = new TextSink(destination, ansiEncoding);
            if (ansiEncoding is null)
            {
                _sink.Write('\uFEFF');
            }

            _sink.Write(ansiEncoding is null ? "Windows Registry Editor Version 5.00" : "REGEDIT4");
            _sink.EndLine();
            _sink.EndLine();

            // R148: the paths read as HiveMind shows them, so the file says which view they came from.
            if (bitness == RegistryBitness.Bits32)
            {
                _sink.Write("; Exported from the 32-bit registry view. Import with: reg import <file> /reg:32");
                _sink.EndLine();
                _sink.EndLine();
            }
        }

        public bool NeedsKeyDetails => false;

        public string? CheckKeyName(string name) => CheckName(name);

        public string? CheckValueName(string name) => CheckName(name);

        public void BeginKey(RegistryPath path, KeyDetails? details)
        {
            _sink.Write('[');
            _sink.Write(path.ToString());
            _sink.Write(']');
            _sink.EndLine();
        }

        public string? WriteValue(string name, RegValueType type, byte[] data)
        {
            if (type == RegValueType.Sz)
            {
                var text = QuotableText(data);
                if (text is not null && CanCarry(text))
                {
                    WriteName(name);
                    _sink.Write('"');
                    WriteEscaped(text);
                    _sink.Write('"');
                    _sink.EndLine();
                    return null;
                }

                // R148: REGEDIT5 keeps the exact bytes as hex(1); REGEDIT4 can't say them at all.
                if (_ansiEncoding is not null)
                {
                    return SkipReasons.NotInCodePage;
                }

                WriteHex(name, "hex(1):", data);
                return null;
            }

            if (type == RegValueType.DWord && data.Length == sizeof(uint))
            {
                WriteName(name);
                _sink.Write("dword:");
                _sink.Write(BinaryPrimitives.ReadUInt32LittleEndian(data).ToString("x8", CultureInfo.InvariantCulture));
                _sink.EndLine();
                return null;
            }

            // R148: REGEDIT4 holds these strings in the code page, one byte a character where it can.
            if (_ansiEncoding is not null && (type == RegValueType.ExpandSz || type == RegValueType.MultiSz))
            {
                var units = Utf16Units(data);
                if (units is null || !TryEncode(units, out var encoded))
                {
                    return SkipReasons.NotInCodePage;
                }

                WriteHex(name, HexPrefix(type), encoded);
                return null;
            }

            WriteHex(name, HexPrefix(type), data);
            return null;
        }

        public void EndKey() => _sink.EndLine();

        public void Flush() => _sink.Flush();

        // R148 as amended: quoted as regedit's own export quotes it, when the data is whole UTF-16 code
        // units whose text, up to the first NUL if there is one, holds no CR or LF and is followed only
        // by NULs. An import writes the text and one NUL, so a missing terminator comes back and NUL
        // padding doesn't, as with regedit. Anything else, where regedit would lose text, keeps its
        // exact bytes as hex(1).
        private static string? QuotableText(byte[] data)
        {
            var units = Utf16Units(data);
            if (units is null)
            {
                return null;
            }

            var end = units.AsSpan().IndexOf('\0');
            if (end >= 0 && units.AsSpan(end).ContainsAnyExcept('\0'))
            {
                return null;
            }

            var text = end < 0 ? units : units[..end];
            return text.AsSpan().IndexOfAny('\r', '\n') < 0 ? text : null;
        }

        // The data as UTF-16 LE code units, lone surrogates kept, or null when its length is odd.
        private static string? Utf16Units(byte[] data) =>
            data.Length % sizeof(char) != 0
                ? null
                : string.Create(data.Length / sizeof(char), data, static (units, bytes) =>
                {
                    for (var i = 0; i < units.Length; i++)
                    {
                        units[i] = (char)BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(i * sizeof(char)));
                    }
                });

        private static string HexPrefix(RegValueType type) =>
            type == RegValueType.Binary ? "hex:" : string.Create(CultureInfo.InvariantCulture, $"hex({type.Code:x}):");

        // R148: a NUL or a line break can't be written in a .reg name, and REGEDIT4 can't write what
        // its code page lacks.
        private string? CheckName(string name)
        {
            if (name.Contains('\0', StringComparison.Ordinal))
            {
                return SkipReasons.NulInName;
            }

            if (name.AsSpan().IndexOfAny('\r', '\n') >= 0)
            {
                return SkipReasons.LineBreakInName;
            }

            return CanCarry(name) ? null : SkipReasons.NotInCodePage;
        }

        private bool CanCarry(string text) => _ansiEncoding is null || TryEncode(text, out _);

        private bool TryEncode(string text, out byte[] encoded)
        {
            try
            {
                encoded = _ansiEncoding!.GetBytes(text);
                return true;
            }
            catch (EncoderFallbackException)
            {
                encoded = [];
                return false;
            }
        }

        // The default value is @; other names are quoted and escaped as REG_SZ data is (R148).
        private void WriteName(string name)
        {
            if (name.Length == 0)
            {
                _sink.Write('@');
            }
            else
            {
                _sink.Write('"');
                WriteEscaped(name);
                _sink.Write('"');
            }

            _sink.Write('=');
        }

        private void WriteEscaped(string text)
        {
            foreach (var c in text)
            {
                if (c is '\\' or '"')
                {
                    _sink.Write('\\');
                }

                _sink.Write(c);
            }
        }

        // R148, as regedit wraps: two lowercase digits a byte, a comma after each byte but the last,
        // and after a comma that leaves the line at 77 characters or more, "\" CRLF and two spaces.
        private void WriteHex(string name, string prefix, ReadOnlySpan<byte> data)
        {
            WriteName(name);
            _sink.Write(prefix);
            for (var i = 0; i < data.Length; i++)
            {
                _sink.Write(HexDigits[data[i] >> 4]);
                _sink.Write(HexDigits[data[i] & 0xF]);
                if (i == data.Length - 1)
                {
                    break;
                }

                _sink.Write(',');
                if (_sink.Column >= WrapColumn)
                {
                    _sink.Write('\\');
                    _sink.EndLine();
                    _sink.Write("  ");
                }
            }

            _sink.EndLine();
        }
    }
}
