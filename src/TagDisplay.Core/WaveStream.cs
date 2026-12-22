namespace TagDisplay.Core;

/// <summary>
/// A WAV file, followed by a few zero bytes that are not in the file.
/// </summary>
/// <remarks>
/// Works around a bug in ATL.NET 8.1.0: it ignores a LIST chunk (the title, artist and so on) that is the last
/// thing in the file, because its check that the chunk fits is four bytes too strict.
/// </remarks>
internal sealed class WaveStream(string path) : Stream
{
    private const int Padding = 4;

    private readonly FileStream _file = File.OpenRead(path);
    private long _position;

    public static bool IsWave(string path) => Path.GetExtension(path).ToLowerInvariant() is ".wav" or ".bwf";

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => _file.Length + Padding;

    public override long Position
    {
        get => _position;
        set => Seek(value, SeekOrigin.Begin);
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        int count;
        if (_position < _file.Length)
        {
            _file.Position = _position;
            count = _file.Read(buffer);
        }
        else
        {
            count = (int)Math.Clamp(Length - _position, 0, buffer.Length);
            buffer[..count].Clear();
        }

        _position += count;
        return count;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        var position = offset + origin switch
        {
            SeekOrigin.Current => _position,
            SeekOrigin.End => Length,
            _ => 0,
        };
        if (position < 0) throw new IOException("The position is before the start of the file.");
        return _position = position;
    }

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing) _file.Dispose();
        base.Dispose(disposing);
    }
}
