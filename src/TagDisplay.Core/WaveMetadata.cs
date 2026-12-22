using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace TagDisplay.Core;

/// <summary>The Cart (AES46) and Broadcast Wave (EBU Tech 3285) data of a WAV file.</summary>
/// <remarks>
/// Read here and not with ATL.NET 8.1.0, which adds leftover bytes to short Cart tag text and cannot read
/// accented letters in most BWF files.
/// </remarks>
internal sealed class WaveMetadata
{
    private const int CartLength = 2048;
    private const int BroadcastWaveLength = 602;
    private const int MaxChunkLength = 16 * 1024 * 1024;
    private const int LevelReferenceOffset = 680;
    private const int VersionOffset = 346;
    private const int UmidOffset = 348;
    private const int LoudnessOffset = 412;
    private const short NoLoudness = short.MaxValue;

    private static readonly string[] LoudnessLabels =
    [
        "Integrated loudness (LUFS)", "Loudness range (LU)", "Max true peak (dBTP)",
        "Max momentary loudness (LUFS)", "Max short-term loudness (LUFS)",
    ];

    private readonly Dictionary<string, byte[]> _chunks = [];

    public bool IsEditable { get; private init; }
    public bool HasCart => _chunks.ContainsKey(WaveFieldInfo.CartChunk);
    public bool HasBroadcastWave => _chunks.ContainsKey(WaveFieldInfo.BroadcastWaveChunk);

    public static WaveMetadata Read(Stream stream)
    {
        var metadata = new WaveMetadata { IsEditable = WaveChunks.IsEditable(stream) };
        foreach (var chunk in WaveChunks.Find(stream))
        {
            if (chunk.Id is not (WaveFieldInfo.CartChunk or WaveFieldInfo.BroadcastWaveChunk)) continue;
            if (metadata._chunks.ContainsKey(chunk.Id)) continue;
            metadata._chunks.Add(chunk.Id, WaveChunks.Read(stream, chunk, MaxChunkLength));
        }

        return metadata;
    }

    public byte[]? GetChunk(string id) => _chunks.GetValueOrDefault(id);

    /// <summary>The value as the user would type it, or empty when the file does not have it.</summary>
    public string Get(WaveField field, double sampleRateHz)
    {
        var info = WaveFieldInfo.Of(field);
        if (!_chunks.TryGetValue(info.Chunk, out var chunk)) return "";

        var data = Slice(chunk, info);
        switch (info.Kind)
        {
            case WaveFieldKind.Position:
                return data.Length < 8 ? "" : DisplayFormat.Position(BinaryPrimitives.ReadUInt64LittleEndian(data), sampleRateHz);
            case WaveFieldKind.Timer:
                var name = data.Length < 8 ? "" : Decode(data[..4]);
                return name.Length == 0
                    ? ""
                    : $"{name} {DisplayFormat.Position(BinaryPrimitives.ReadUInt32LittleEndian(data[4..]), sampleRateHz)}";
            default:
                return Decode(data);
        }
    }

    public IReadOnlyDictionary<WaveField, string> GetEditable(double sampleRateHz) => IsEditable
        ? WaveFieldInfo.All.ToDictionary(info => info.Field, info => Get(info.Field, sampleRateHz))
        : [];

    public List<TagField> DescribeCart(double sampleRateHz)
    {
        if (GetChunk(WaveFieldInfo.CartChunk) is not { } chunk) return [];

        var fields = Describe(info => info.IsCart, sampleRateHz);
        if (chunk.Length >= LevelReferenceOffset + 4)
        {
            var level = BinaryPrimitives.ReadInt32LittleEndian(chunk.AsSpan(LevelReferenceOffset));
            fields.Add(new TagField("Level reference", level.ToString(CultureInfo.InvariantCulture)));
        }

        // "0101" is version 1.01.
        var version = Decode(chunk.AsSpan(0, Math.Min(4, chunk.Length)));
        if (version.Length == 4) fields.Add(new TagField("Cart version", $"{version[..2].TrimStart('0')}.{version[2..]}"));
        return fields;
    }

    public List<TagField> DescribeBroadcastWave(double sampleRateHz)
    {
        if (GetChunk(WaveFieldInfo.BroadcastWaveChunk) is not { } chunk) return [];

        var fields = Describe(info => !info.IsCart, sampleRateHz);
        if (chunk.Length < BroadcastWaveLength) return fields;

        var version = BinaryPrimitives.ReadUInt16LittleEndian(chunk.AsSpan(VersionOffset));
        fields.Add(new TagField("BWF version", version.ToString(CultureInfo.InvariantCulture)));

        // The first 32 bytes are the basic UMID. Its byte 12 tells how much follows. All zeros means none was assigned.
        var umid = chunk.AsSpan(UmidOffset, chunk[UmidOffset + 12] > 19 ? 64 : 32);
        if (version >= 1 && umid.ContainsAnyExcept((byte)0)) fields.Add(new TagField("UMID", Convert.ToHexString(umid)));

        // Before version 2 these bytes were reserved.
        for (var i = 0; version >= 2 && i < LoudnessLabels.Length; i++)
        {
            var value = BinaryPrimitives.ReadInt16LittleEndian(chunk.AsSpan(LoudnessOffset + i * 2));
            if (value == NoLoudness) continue;
            fields.Add(new TagField(LoudnessLabels[i], (value / 100.0).ToString(CultureInfo.CurrentCulture)));
        }

        return fields;
    }

    /// <summary>
    /// Returns the new content of the chunks that change. Only the bytes of the edited fields differ from before.
    /// </summary>
    public IReadOnlyDictionary<string, byte[]> Apply(IReadOnlyDictionary<WaveField, string> edits, double sampleRateHz)
    {
        var changed = new Dictionary<string, byte[]>();
        foreach (var (field, value) in edits)
        {
            var info = WaveFieldInfo.Of(field);
            if (!changed.TryGetValue(info.Chunk, out var chunk))
            {
                chunk = Extend(GetChunk(info.Chunk) ?? CreateChunk(info), info.IsCart ? CartLength : BroadcastWaveLength);
                if (chunk.Length >= MaxChunkLength) throw new TagSaveException("This file's Cart or BWF data is too large to edit.");
            }

            changed[info.Chunk] = Set(chunk, info, value, sampleRateHz);
        }

        return changed;
    }

    /// <summary>What ATL.NET makes of the BWF description, which it reports as if it were a normal tag.</summary>
    public bool IsDescriptionTag(string? text) =>
        GetChunk(WaveFieldInfo.BroadcastWaveChunk) is { } chunk
        && Clean(Encoding.UTF8.GetString(Slice(chunk, WaveFieldInfo.Of(WaveField.Description)))) == Clean(text ?? "");

    private List<TagField> Describe(Func<WaveFieldInfo, bool> filter, double sampleRateHz)
    {
        var fields = new List<TagField>();
        foreach (var info in WaveFieldInfo.All.Where(filter))
        {
            var value = Get(info.Field, sampleRateHz);
            if (value.Length == 0) continue;

            var data = Slice(_chunks[info.Chunk], info);
            fields.Add(info.Kind switch
            {
                WaveFieldKind.Position => new TagField(info.Label,
                    $"{value} ({BinaryPrimitives.ReadUInt64LittleEndian(data)} samples)"),
                WaveFieldKind.Timer => new TagField($"{info.Label}: {Decode(data[..4])}",
                    $"{value[(value.LastIndexOf(' ') + 1)..]} ({BinaryPrimitives.ReadUInt32LittleEndian(data[4..])} samples)"),
                _ => new TagField(info.Label, value),
            });
        }

        return fields;
    }

    private static byte[] Set(byte[] original, WaveFieldInfo info, string value, double sampleRateHz)
    {
        if (info.Kind == WaveFieldKind.LongText)
        {
            // Text that gets shorter keeps its space, so that the rest of the file does not have to move.
            var text = Encode(value.Length == 0 ? "" : value + "\n", original.AsSpan(info.Offset));
            var length = Math.Max(original.Length, info.Offset + text.Length);
            var longer = new byte[length];
            original.AsSpan(0, info.Offset).CopyTo(longer);
            text.CopyTo(longer, info.Offset);
            return longer;
        }

        var chunk = original.ToArray();
        var target = chunk.AsSpan(info.Offset, info.Length);
        var before = original.AsSpan(info.Offset, info.Length);
        target.Clear();
        if (value.Length == 0) return chunk;

        switch (info.Kind)
        {
            case WaveFieldKind.Position:
                if (!WaveFieldInfo.TryParsePosition(value, out var position))
                    throw new TagSaveException($"{info.Label}: {info.Validate(value)}");
                BinaryPrimitives.WriteUInt64LittleEndian(target, ToSamples(position, sampleRateHz, info));
                break;
            case WaveFieldKind.Timer:
                if (!WaveFieldInfo.TryParseTimer(value, out var name, out var time))
                    throw new TagSaveException($"{info.Label}: {info.Validate(value)}");
                var samples = ToSamples(time, sampleRateHz, info);
                if (samples > uint.MaxValue) throw new TagSaveException($"{info.Label}: The time is too large to be stored.");
                Encoding.Latin1.GetBytes(name, target[..4]);
                BinaryPrimitives.WriteUInt32LittleEndian(target[4..], (uint)samples);
                break;
            default:
                var bytes = Encode(value, before);
                if (bytes.Length > target.Length) throw new TagSaveException($"{info.Label}: The text is too long to be stored.");
                bytes.CopyTo(target);
                break;
        }

        return chunk;
    }

    private static ulong ToSamples(decimal seconds, double sampleRateHz, WaveFieldInfo info) => sampleRateHz > 0
        ? (ulong)Math.Round(seconds * (decimal)sampleRateHz)
        : throw new TagSaveException($"{info.Label}: The file's sample rate is not known.");

    private static byte[] CreateChunk(WaveFieldInfo info)
    {
        if (!info.IsCart)
        {
            // Version 2 would claim that the loudness was measured.
            var broadcastWave = new byte[BroadcastWaveLength];
            BinaryPrimitives.WriteUInt16LittleEndian(broadcastWave.AsSpan(VersionOffset), 1);
            return broadcastWave;
        }

        var cart = new byte[CartLength];
        "0101"u8.CopyTo(cart);
        BinaryPrimitives.WriteInt32LittleEndian(cart.AsSpan(LevelReferenceOffset), 32768); // Full scale of 16-bit audio.
        return cart;
    }

    private static byte[] Extend(byte[] data, int minLength)
    {
        if (data.Length >= minLength) return data;
        var longer = new byte[minLength];
        data.CopyTo(longer, 0);
        return longer;
    }

    private static ReadOnlySpan<byte> Slice(byte[] chunk, WaveFieldInfo info)
    {
        if (info.Offset >= chunk.Length) return [];
        var rest = chunk.AsSpan(info.Offset);
        return info.Kind == WaveFieldKind.LongText ? rest : rest[..Math.Min(info.Length, rest.Length)];
    }

    private static string Decode(ReadOnlySpan<byte> data)
    {
        data = UntilZero(data);
        return Clean((IsUtf8(data) ? Encoding.UTF8 : Encoding.Latin1).GetString(data));
    }

    // Some programs store UTF-8, although neither standard has it. A field keeps the encoding it had.
    private static byte[] Encode(string value, ReadOnlySpan<byte> before) =>
        (IsUtf8(UntilZero(before)) ? Encoding.UTF8 : Encoding.Latin1).GetBytes(value.ReplaceLineEndings("\r\n"));

    private static bool IsUtf8(ReadOnlySpan<byte> data) =>
        data.ContainsAnyExceptInRange((byte)0, (byte)127) && System.Text.Unicode.Utf8.IsValid(data);

    private static ReadOnlySpan<byte> UntilZero(ReadOnlySpan<byte> data) =>
        data.IndexOf((byte)0) is >= 0 and var end ? data[..end] : data;

    private static string Clean(string value) => value.Trim('\0', ' ', '\r', '\n', '\t');
}
