using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using HiveMind.Core.Registry;

namespace HiveMind.Core.Export;

/// <summary>
/// Exports keys' values as CSV or JSON (IO-02), one row per value. Lines end with CRLF on any OS
/// (R126). SAM and SECURITY are never read (SEC-06).
/// </summary>
public sealed class TabularExporter
{
    private readonly IRegistrySource _source;

    /// <summary>Creates the exporter.</summary>
    /// <param name="source">The registry to read.</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is null.</exception>
    public TabularExporter(IRegistrySource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        _source = source;
    }

    /// <summary>
    /// Exports <paramref name="scope"/> to <paramref name="destination"/>, which is left open. CSV and
    /// JSON carry any name. A subkey that can't be read is skipped and reported in the result; the
    /// export goes on without it.
    /// </summary>
    /// <param name="scope">What to export.</param>
    /// <param name="format">The format to write.</param>
    /// <param name="destination">The stream to write the file to.</param>
    /// <param name="progress">Told of each key before it is read.</param>
    /// <param name="cancellationToken">Stops the export, which throws.</param>
    /// <returns>What was written and what was skipped.</returns>
    /// <exception cref="RegistrySourceException">The scope's own key can't be read.</exception>
    /// <exception cref="OperationCanceledException">The export was cancelled.</exception>
    public ExportResult Export(
        ExportScope scope,
        TabularFormat format,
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
        if (format == TabularFormat.Csv)
        {
            var csv = new CsvTarget(destination);
            var csvResult = ExportWalker.Walk(_source, scope, csv, progress, cancellationToken);
            csv.Flush();
            return csvResult;
        }

        using var json = new JsonTarget(destination);
        var jsonResult = ExportWalker.Walk(_source, scope, json, progress, cancellationToken);
        json.Complete();
        return jsonResult;
    }

    // What CSV and JSON share: a row per value, with the key's path, last write time and class name.
    private abstract class RowTarget : IExportTarget
    {
        protected string KeyPath { get; private set; } = "";

        // R148 as amended: the key's, from QueryKey, in UTC round-trip form ending in Z; null when
        // unknown. A "+00:00" offset would come out of the JSON encoder with its plus sign escaped.
        protected string? LastWriteTime { get; private set; }

        protected string? ClassName { get; private set; }

        public bool NeedsKeyDetails => true;

        // R148: CSV quotes any name and JSON escapes it, so nothing is skipped.
        public string? CheckKeyName(string name) => null;

        public string? CheckValueName(string name) => null;

        public void BeginKey(RegistryPath path, KeyDetails? details)
        {
            KeyPath = path.ToString();
            LastWriteTime = details?.LastWriteTime?.UtcDateTime.ToString("o", CultureInfo.InvariantCulture);
            ClassName = details?.ClassName;
        }

        public string? WriteValue(string name, RegValueType type, byte[] data)
        {
            // The text the value list shows, unexpanded and unresolved, for the whole value: the list's
            // 64 KiB preview cap doesn't apply to an export.
            var text = ValueDecoder.DecodeAll(new ValueEntry(name, type, data.Length, data), resolver: null).Data;
            WriteRow(name, type.Name, text, data);
            return null;
        }

        public void EndKey()
        {
        }

        protected abstract void WriteRow(string name, string type, string data, byte[] raw);
    }

    // RFC 4180 in UTF-8 with a byte order mark, so spreadsheet programs read it as UTF-8.
    private sealed class CsvTarget : RowTarget
    {
        // R148: a field starting with one of these is a formula to a spreadsheet program.
        private static readonly SearchValues<char> _formulaStarts = SearchValues.Create("=+-@\t\r");

        // R148: a field holding one of these is quoted, with its quotes doubled.
        private static readonly SearchValues<char> _quoted = SearchValues.Create(",\"\r\n\0");

        private readonly TextSink _sink;

        public CsvTarget(Stream destination)
        {
            _sink = new TextSink(destination, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            _sink.Write('\uFEFF');
            _sink.Write("Path,Name,Type,Data,LastWriteTime,ClassName");
            _sink.EndLine();
        }

        public void Flush() => _sink.Flush();

        protected override void WriteRow(string name, string type, string data, byte[] raw)
        {
            WriteField(KeyPath, defend: true);
            _sink.Write(',');
            WriteField(name, defend: true);
            _sink.Write(',');
            WriteField(type, defend: false);
            _sink.Write(',');
            WriteField(data, defend: true);
            _sink.Write(',');
            WriteField(LastWriteTime ?? "", defend: false);
            _sink.Write(',');
            WriteField(ClassName ?? "", defend: true);
            _sink.EndLine();
        }

        private void WriteField(string value, bool defend)
        {
            var quote = value.AsSpan().ContainsAny(_quoted);
            if (quote)
            {
                _sink.Write('"');
            }

            if (defend && value.Length > 0 && _formulaStarts.Contains(value[0]))
            {
                _sink.Write('\'');
            }

            foreach (var c in value)
            {
                if (c == '"')
                {
                    _sink.Write('"');
                }

                _sink.Write(c);
            }

            if (quote)
            {
                _sink.Write('"');
            }
        }
    }

    // An array of objects, indented, in UTF-8 with every character past ASCII escaped. dataHex holds
    // every byte, so nothing the data column can't show is lost.
    private sealed class JsonTarget : RowTarget, IDisposable
    {
        // The writer holds its output until flushed, so a big export flushes as it goes.
        private const int FlushThreshold = 64 * 1024;

        private readonly Stream _destination;
        private readonly Utf8JsonWriter _json;

        public JsonTarget(Stream destination)
        {
            _destination = destination;
            _json = new Utf8JsonWriter(destination, new JsonWriterOptions { Indented = true, NewLine = "\r\n" });
            _json.WriteStartArray();
        }

        public void Complete()
        {
            _json.WriteEndArray();
            _json.Flush();
            _destination.Write("\r\n"u8);
            _destination.Flush();
        }

        public void Dispose() => _json.Dispose();

        protected override void WriteRow(string name, string type, string data, byte[] raw)
        {
            _json.WriteStartObject();
            _json.WriteString("path", KeyPath);
            _json.WriteString("name", name);
            _json.WriteString("type", type);
            _json.WriteString("data", data);
            _json.WriteString("dataHex", Convert.ToHexStringLower(raw));
            WriteStringOrNull("lastWriteTime", LastWriteTime);
            WriteStringOrNull("className", ClassName);
            _json.WriteEndObject();
            if (_json.BytesPending >= FlushThreshold)
            {
                _json.Flush();
            }
        }

        private void WriteStringOrNull(string property, string? value)
        {
            if (value is null)
            {
                _json.WriteNull(property);
            }
            else
            {
                _json.WriteString(property, value);
            }
        }
    }
}
