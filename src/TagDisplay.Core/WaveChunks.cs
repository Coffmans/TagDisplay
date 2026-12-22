using System.Buffers.Binary;
using System.Text;

namespace TagDisplay.Core;

/// <summary>Where a chunk of a WAV file is. <see cref="End"/> includes the padding byte, if any.</summary>
internal readonly record struct WaveChunk(string Id, long HeaderPosition, long Size, long End)
{
    public long DataPosition => HeaderPosition + 8;
}

/// <summary>Finds and replaces the chunks that a WAV file consists of.</summary>
internal static class WaveChunks
{
    private const int FileHeaderLength = 12;

    /// <summary>Whether this is a WAV file of the usual kind. Larger ones (RF64) can be read but not edited.</summary>
    public static bool IsEditable(Stream stream) => ReadFileType(stream) == "RIFF";

    /// <summary>Lists the chunks in the order of the file. Empty when it is not a WAV file.</summary>
    public static IReadOnlyList<WaveChunk> Find(Stream stream)
    {
        if (ReadFileType(stream) is null) return [];

        var chunks = new List<WaveChunk>();
        long longDataSize = 0;
        long position = FileHeaderLength;
        Span<byte> header = stackalloc byte[8];
        Span<byte> sizes = stackalloc byte[16];
        while (true)
        {
            stream.Position = position;
            if (!TryRead(stream, header)) return chunks;

            var id = Encoding.Latin1.GetString(header[..4]);
            var start = position + 8;
            long size = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);

            // Files over 4 GB keep the real size of the data chunk in ds64.
            if (id == "ds64" && size >= 16 && TryRead(stream, sizes))
            {
                longDataSize = Math.Max(0, BinaryPrimitives.ReadInt64LittleEndian(sizes[8..]));
            }
            else if (id == "data" && size == uint.MaxValue && longDataSize > 0)
            {
                size = longDataSize;
            }

            size = Math.Min(size, stream.Length - start);
            var end = start + size;
            if (size % 2 == 1 && end < stream.Length)
            {
                // Some programs forget the padding byte, so that the next chunk's name follows directly.
                stream.Position = end;
                if (stream.ReadByte() is < 32 or > 126) end++;
            }

            chunks.Add(new WaveChunk(id, position, size, end));
            position = end;
        }
    }

    public static byte[] Read(Stream stream, WaveChunk chunk, int maxLength)
    {
        var data = new byte[Math.Min(chunk.Size, maxLength)];
        stream.Position = chunk.DataPosition;
        stream.ReadExactly(data);
        return data;
    }

    /// <summary>
    /// Copies a WAV file, with new content for the first chunk of each given name. A chunk the file does not
    /// have goes in front of the audio, where the BWF standard wants it. All other bytes are copied as they are.
    /// </summary>
    public static void Copy(string source, string destination, IReadOnlyDictionary<string, byte[]> replacements)
    {
        using (var input = File.OpenRead(source))
        using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.ReadWrite))
        {
            var remaining = replacements.ToDictionary();
            var chunks = Find(input);
            var added = remaining.Where(item => chunks.All(chunk => chunk.Id != item.Key)).OrderBy(item => item.Key).ToList();

            long copied = 0;
            foreach (var chunk in chunks)
            {
                if (chunk.Id == "data")
                {
                    CopyRange(input, output, copied, chunk.HeaderPosition);
                    copied = chunk.HeaderPosition;
                    foreach (var (id, data) in added) Write(output, id, data);
                    added.Clear();
                }

                if (!remaining.Remove(chunk.Id, out var replacement)) continue;
                CopyRange(input, output, copied, chunk.HeaderPosition);
                copied = chunk.End;
                Write(output, chunk.Id, replacement);
            }

            if (added.Count > 0) throw new InvalidDataException("The file has no audio.");
            CopyRange(input, output, copied, input.Length);

            Span<byte> size = stackalloc byte[4];
            input.Position = 4;
            input.ReadExactly(size);
            var newSize = BinaryPrimitives.ReadUInt32LittleEndian(size) + output.Length - input.Length;
            BinaryPrimitives.WriteUInt32LittleEndian(size, checked((uint)newSize));
            output.Position = 4;
            output.Write(size);
        }

        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(destination, File.GetUnixFileMode(source));
    }

    private static void Write(Stream output, string id, byte[] data)
    {
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(size, data.Length);
        output.Write(Encoding.Latin1.GetBytes(id));
        output.Write(size);
        output.Write(data);
        if (data.Length % 2 == 1) output.WriteByte(0);
    }

    private static void CopyRange(Stream input, Stream output, long start, long end)
    {
        input.Position = start;
        var buffer = new byte[128 * 1024];
        while (start < end)
        {
            var count = (int)Math.Min(buffer.Length, end - start);
            input.ReadExactly(buffer, 0, count);
            output.Write(buffer, 0, count);
            start += count;
        }
    }

    private static string? ReadFileType(Stream stream)
    {
        Span<byte> header = stackalloc byte[FileHeaderLength];
        stream.Position = 0;
        if (!TryRead(stream, header) || !header[8..].SequenceEqual("WAVE"u8)) return null;
        var type = Encoding.Latin1.GetString(header[..4]);
        return type is "RIFF" or "RF64" or "BW64" ? type : null;
    }

    private static bool TryRead(Stream stream, Span<byte> buffer) =>
        stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false) == buffer.Length;
}
