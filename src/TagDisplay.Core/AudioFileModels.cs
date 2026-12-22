namespace TagDisplay.Core;

/// <summary>What the main grid shows for one file. Cheap enough to keep for every row.</summary>
public sealed record AudioFileSummary
{
    public required string Path { get; init; }
    public string FileName => System.IO.Path.GetFileName(Path);
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";

    public string Title { get; init; } = "";
    public string Artist { get; init; } = "";
    public string Album { get; init; } = "";
    public TimeSpan Duration { get; init; }
    public string Format { get; init; } = "";
    public int BitrateKbps { get; init; }
    public bool IsVariableBitrate { get; init; }
    public double SampleRateHz { get; init; }

    /// <summary>Bits per sample, or 0 when the format has no such concept (e.g. MP3).</summary>
    public int BitDepth { get; init; }

    public int Channels { get; init; }
    public string ChannelLayout { get; init; } = "";
    public long FileSizeBytes { get; init; }
    public bool HasCart { get; init; }
    public bool HasBroadcastWave { get; init; }

    /// <summary>Why the file could not be read, or null when it was read successfully.</summary>
    public string? Error { get; init; }
}

public sealed record TagField(string Name, string Value);

public sealed record Artwork(string Type, string Description, string MimeType, byte[] Data);

/// <summary>Everything the detail window shows. Read on demand for a single file.</summary>
public sealed record AudioFileDetails
{
    public required AudioFileSummary Summary { get; init; }
    public IReadOnlyList<TagField> Tags { get; init; } = [];

    /// <summary>The current value of every tag that can be edited, empty when the file does not have it.</summary>
    public IReadOnlyDictionary<EditableTag, string> Editable { get; init; } = new Dictionary<EditableTag, string>();

    /// <summary>The same for the Cart and BWF fields. Empty when the file cannot have them.</summary>
    public IReadOnlyDictionary<WaveField, string> EditableWave { get; init; } = new Dictionary<WaveField, string>();

    public IReadOnlyList<TagField> AudioProperties { get; init; } = [];
    public IReadOnlyList<TagField> CartFields { get; init; } = [];
    public IReadOnlyList<TagField> BroadcastWaveFields { get; init; } = [];

    /// <summary>Fields found in the file that have no place in the other lists.</summary>
    public IReadOnlyList<TagField> OtherTags { get; init; } = [];

    public IReadOnlyList<Artwork> Artwork { get; init; } = [];
}
