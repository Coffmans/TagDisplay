using System.Buffers.Binary;
using System.Security.Cryptography;
using ATL;

namespace TagDisplay.Core;

/// <summary>Hashes everything in a file that editing tags must not change, above all the audio itself.</summary>
internal static class AudioFingerprint
{
    /// <param name="path">The file.</param>
    /// <param name="editedChunks">Names of WAV chunks to leave out. Only the first one of each name is edited.</param>
    public static string Compute(string path, IEnumerable<string>? editedChunks = null)
    {
        using var stream = File.OpenRead(path);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> magic = stackalloc byte[4];
        if (!TryRead(stream, magic)) throw new InvalidDataException("The file is empty");
        stream.Position = 0;

        if (magic.SequenceEqual("RIFF"u8)) AddWaveChunks(stream, hash, editedChunks?.ToHashSet() ?? []);
        else if (magic.SequenceEqual("OggS"u8)) AddOggPackets(stream, hash);
        else AddAudioRegion(path, stream, hash);
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    // Covers Cart, BWF and chunks this app knows nothing about, as well as the audio.
    private static void AddWaveChunks(Stream stream, IncrementalHash hash, HashSet<string> editedChunks)
    {
        Span<byte> listType = stackalloc byte[4];
        foreach (var chunk in WaveChunks.Find(stream))
        {
            stream.Position = chunk.DataPosition;
            var isInfoList = chunk.Id == "LIST" && TryRead(stream, listType) && listType.SequenceEqual("INFO"u8);
            if (isInfoList || chunk.Id is "id3 " or "ID3 " or "JUNK" or "PAD " || editedChunks.Remove(chunk.Id)) continue;

            stream.Position = chunk.HeaderPosition;
            Append(stream, chunk.Size + 8, hash);
        }
    }

    // Longer tags renumber Ogg pages, so page headers are left out. Header pages have a position of 0.
    private static void AddOggPackets(Stream stream, IncrementalHash hash)
    {
        Span<byte> header = stackalloc byte[27];
        Span<byte> segments = stackalloc byte[255];
        while (TryRead(stream, header) && header.StartsWith("OggS"u8))
        {
            var lengths = segments[..header[26]];
            if (!TryRead(stream, lengths)) break;
            var size = 0;
            foreach (var length in lengths) size += length;

            var position = header.Slice(6, 8);
            if (BinaryPrimitives.ReadInt64LittleEndian(position) != 0)
            {
                hash.AppendData(position);
                Append(stream, size, hash);
            }
            else
            {
                stream.Position += size;
            }
        }
    }

    private static void AddAudioRegion(string path, Stream stream, IncrementalHash hash)
    {
        var region = new Track(path).TechnicalInformation;
        if (region.AudioDataSize <= 0) throw new InvalidDataException("The audio could not be located");
        stream.Position = Math.Max(0, region.AudioDataOffset);
        Append(stream, region.AudioDataSize, hash);
    }

    private static void Append(Stream stream, long count, IncrementalHash hash)
    {
        var buffer = new byte[128 * 1024];
        while (count > 0)
        {
            var read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, count));
            if (read == 0) break;
            hash.AppendData(buffer, 0, read);
            count -= read;
        }
    }

    private static bool TryRead(Stream stream, Span<byte> buffer) =>
        stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false) == buffer.Length;
}
