using System.Text;

namespace TagDisplay.Tests;

/// <summary>
/// Builds WAV files byte by byte from the AES46 (Cart) and EBU Tech 3285 (BWF) layouts, so the tests
/// do not depend on the library under test to create its own input.
/// </summary>
internal static class WaveFileBuilder
{
    public const int SampleRate = 48000;

    public static void Write(string path, params (string Id, byte[] Data)[] chunks) => Write(path, 1, chunks);

    public static void Write(string path, int seconds, params (string Id, byte[] Data)[] chunks)
    {
        using var writer = new BinaryWriter(File.Create(path), Encoding.Latin1);
        var audio = new byte[SampleRate * 2 * seconds]; // 16-bit mono. Not silent, so that moved audio is noticed.
        for (var i = 0; i < audio.Length; i++) audio[i] = (byte)(i * 31 / 7);

        writer.Write("RIFF"u8);
        writer.Write(0); // Patched below.
        writer.Write("WAVE"u8);
        WriteChunk(writer, "fmt ", Build(format =>
        {
            format.Write((short)1);
            format.Write((short)1);
            format.Write(SampleRate);
            format.Write(SampleRate * 2);
            format.Write((short)2);
            format.Write((short)16);
        }));
        foreach (var (id, data) in chunks) WriteChunk(writer, id, data);
        WriteChunk(writer, "data", audio);

        writer.Seek(4, SeekOrigin.Begin);
        writer.Write((int)writer.BaseStream.Length - 8);
    }

    public static (string, byte[]) Cart(string title, string artist, string cut, string url = "", string tagText = "") =>
        ("cart", Build(w =>
        {
            Text(w, "0101", 4);
            Text(w, title, 64);
            Text(w, artist, 64);
            Text(w, cut, 64);
            Text(w, "Client 7", 64);
            Text(w, "MUSIC", 64);
            Text(w, "Gold", 64);
            Text(w, "fades out", 64);
            Text(w, "2026-01-02", 10);
            Text(w, "03:04:05", 8);
            Text(w, "2027-01-02", 10);
            Text(w, "23:59:59", 8);
            Text(w, "TestApp", 64);
            Text(w, "1.0", 64);
            Text(w, "", 64);
            w.Write(32768);
            Text(w, "INT", 4);
            w.Write(24000);
            for (var timer = 1; timer < 8; timer++) w.Write(0L);
            w.Write(new byte[276]);
            Text(w, url, 1024);
            w.Write(Encoding.Latin1.GetBytes(tagText));
        }));

    public static (string, byte[]) BroadcastWave(string description, string originator, ulong timeReference, short version = 1, short loudness = 0) =>
        ("bext", Build(w =>
        {
            Text(w, description, 256);
            Text(w, originator, 32);
            Text(w, "REF123", 32);
            Text(w, "2026-05-06", 10);
            Text(w, "07:08:09", 8);
            w.Write(timeReference);
            w.Write(version);
            w.Write(new byte[64]);
            w.Write(loudness);
            w.Write(new byte[188]);
            w.Write("A=PCM,F=48000,W=16,M=mono\r\n"u8);
        }));

    public static byte[]? ReadChunk(string path, string id)
    {
        var bytes = File.ReadAllBytes(path);
        for (var i = 12; i + 8 <= bytes.Length;)
        {
            var size = BitConverter.ToInt32(bytes, i + 4);
            if (Encoding.ASCII.GetString(bytes, i, 4) == id) return bytes[(i + 8)..(i + 8 + size)];
            i += 8 + size + size % 2;
        }

        return null;
    }

    private static byte[] Build(Action<BinaryWriter> write)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        write(writer);
        writer.Flush();
        return stream.ToArray();
    }

    private static void Text(BinaryWriter writer, string value, int length)
    {
        var field = new byte[length];
        Encoding.Latin1.GetBytes(value, field);
        writer.Write(field);
    }

    private static void WriteChunk(BinaryWriter writer, string id, byte[] data)
    {
        writer.Write(Encoding.ASCII.GetBytes(id));
        writer.Write(data.Length);
        writer.Write(data);
        if (data.Length % 2 == 1) writer.Write((byte)0);
    }
}
