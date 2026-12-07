namespace HiveMind.Core.Tests.Journal;

/// <summary>
/// A stream that fails on demand, for the journal's fault tests (R107, R137). It wraps an inner
/// stream, a <see cref="MemoryStream"/> by default, and disposes it with itself.
/// </summary>
internal sealed class FaultingStream : Stream
{
    private readonly Stream _inner;

    /// <summary>Wraps a new <see cref="MemoryStream"/>.</summary>
    public FaultingStream()
        : this(new MemoryStream())
    {
    }

    /// <summary>Wraps <paramref name="inner"/>, which this stream then owns.</summary>
    public FaultingStream(Stream inner) => _inner = inner;

    /// <summary>
    /// When set, a write that would take <see cref="BytesWritten"/> past this many bytes writes the
    /// bytes up to the limit and then throws: a torn write, as a full disk leaves it.
    /// </summary>
    public long? FailWritesAfterBytes { get; set; }

    /// <summary>When set, the next <see cref="Flush"/> throws, and the flag clears.</summary>
    public bool FailNextFlush { get; set; }

    /// <summary>The bytes written through this stream so far.</summary>
    public long BytesWritten { get; private set; }

    public override bool CanRead => _inner.CanRead;

    public override bool CanSeek => _inner.CanSeek;

    public override bool CanWrite => _inner.CanWrite;

    public override long Length => _inner.Length;

    public override long Position
    {
        get => _inner.Position;
        set => _inner.Position = value;
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        if (FailWritesAfterBytes is { } limit && BytesWritten + buffer.Length > limit)
        {
            var landed = (int)Math.Max(0, limit - BytesWritten);
            _inner.Write(buffer[..landed]);
            BytesWritten += landed;
            throw new IOException("Simulated disk fault");
        }

        _inner.Write(buffer);
        BytesWritten += buffer.Length;
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Flush()
    {
        if (FailNextFlush)
        {
            FailNextFlush = false;
            throw new IOException("Simulated disk fault");
        }

        if (_inner is FileStream file)
        {
            file.Flush(flushToDisk: true);
        }
        else
        {
            _inner.Flush();
        }
    }

    public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);

    public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);

    public override void SetLength(long value) => _inner.SetLength(value);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _inner.Dispose();
        }

        base.Dispose(disposing);
    }
}
