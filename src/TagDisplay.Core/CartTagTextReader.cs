using System.Buffers.Binary;
using System.Text;

namespace TagDisplay.Core;

/// <summary>
/// Reads the free-form tag text at the end of a WAV file's Cart chunk (AES46).
/// </summary>
/// <remarks>
/// Works around a bug in ATL.NET 8.1.0: when this text is shorter than 1024 bytes, ATL appends leftover
/// bytes of the URL field to it.
/// </remarks>
internal static class CartTagTextReader
{
    private const int FixedFieldsLength = 2048;
    private const int MaxTextLength = 16 * 1024 * 1024;

    /// <summary>Returns null when the file has no Cart chunk or no tag text.</summary>
    public static string? Read(string path)
    {
        using var stream = File.OpenRead(path);
        Span<byte> header = stackalloc byte[12];
        if (!TryRead(stream, header) || !header[8..].SequenceEqual("WAVE"u8)) return null;

        long longDataSize = 0;
        Span<byte> chunk = stackalloc byte[8];
        Span<byte> sizes = stackalloc byte[16];
        while (TryRead(stream, chunk))
        {
            long size = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
            var start = stream.Position;

            if (chunk[..4].SequenceEqual("cart"u8))
            {
                var length = Math.Min(size, stream.Length - start) - FixedFieldsLength;
                if (length is <= 0 or > MaxTextLength) return null;

                stream.Position = start + FixedFieldsLength;
                var text = new byte[length];
                return TryRead(stream, text) ? Encoding.Latin1.GetString(text) : null;
            }

            // Files over 4 GB (RF64/BW64) keep the real size of the data chunk in ds64.
            if (chunk[..4].SequenceEqual("ds64"u8) && size >= 16 && TryRead(stream, sizes))
            {
                longDataSize = BinaryPrimitives.ReadInt64LittleEndian(sizes[8..]);
            }
            else if (chunk[..4].SequenceEqual("data"u8) && size == uint.MaxValue)
            {
                size = longDataSize;
            }

            var next = start + size + (size & 1);
            if (size < 0 || next < start || next > stream.Length) return null;
            stream.Position = next;
        }

        return null;
    }

    private static bool TryRead(Stream stream, Span<byte> buffer) =>
        stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false) == buffer.Length;
}
