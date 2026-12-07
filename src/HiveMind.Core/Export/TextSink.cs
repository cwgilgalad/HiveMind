using System.Buffers.Binary;
using System.Text;

namespace HiveMind.Core.Export;

/// <summary>
/// Buffers an export's text and writes it to the destination stream, either as raw UTF-16 LE code
/// units, so a lone surrogate in a registry name or string survives, or through an encoding. Lines
/// end with CRLF on any OS (R126). It counts the current line's characters for .reg hex wrapping.
/// </summary>
internal sealed class TextSink
{
    private const int BufferLength = 4096;

    private readonly Stream _destination;
    private readonly Encoder? _encoder;
    private readonly char[] _chars = new char[BufferLength];
    private readonly byte[] _bytes;
    private int _count;

    /// <summary>Creates the sink.</summary>
    /// <param name="destination">The stream to write to.</param>
    /// <param name="encoding">
    /// The encoding to write in, or <see langword="null"/> for UTF-16 LE code units exactly as they
    /// are. The encoder keeps its state between buffers, so a surrogate pair split across two is
    /// still encoded as one character.
    /// </param>
    public TextSink(Stream destination, Encoding? encoding)
    {
        _destination = destination;
        _encoder = encoding?.GetEncoder();

        // One more character than the buffer holds: the encoder may carry a high surrogate over.
        _bytes = new byte[encoding is null ? BufferLength * sizeof(char) : encoding.GetMaxByteCount(BufferLength + 1)];
    }

    /// <summary>The characters written since the last line end.</summary>
    public int Column { get; private set; }

    /// <summary>Writes one character.</summary>
    public void Write(char value)
    {
        if (_count == _chars.Length)
        {
            Drain(flush: false);
        }

        _chars[_count++] = value;
        Column++;
    }

    /// <summary>Writes text.</summary>
    public void Write(ReadOnlySpan<char> value)
    {
        while (!value.IsEmpty)
        {
            if (_count == _chars.Length)
            {
                Drain(flush: false);
            }

            var length = Math.Min(value.Length, _chars.Length - _count);
            value[..length].CopyTo(_chars.AsSpan(_count));
            _count += length;
            Column += length;
            value = value[length..];
        }
    }

    /// <summary>Ends the line with CRLF.</summary>
    public void EndLine()
    {
        Write("\r\n");
        Column = 0;
    }

    /// <summary>Writes everything buffered to the destination and flushes it.</summary>
    public void Flush()
    {
        Drain(flush: true);
        _destination.Flush();
    }

    private void Drain(bool flush)
    {
        var chars = _chars.AsSpan(0, _count);
        int length;
        if (_encoder is null)
        {
            for (var i = 0; i < chars.Length; i++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(_bytes.AsSpan(i * sizeof(char)), chars[i]);
            }

            length = chars.Length * sizeof(char);
        }
        else
        {
            length = _encoder.GetBytes(chars, _bytes, flush);
        }

        _destination.Write(_bytes, 0, length);
        _count = 0;
    }
}
