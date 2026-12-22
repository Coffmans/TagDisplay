using System.Globalization;

namespace TagDisplay.Core;

public enum EditableTag
{
    Title,
    Artist,
    Album,
    AlbumArtist,
    TrackNumber,
    TrackTotal,
    DiscNumber,
    DiscTotal,
    Year,
    Genre,
    Bpm,
    Composer,
    Conductor,
    Grouping,
    Publisher,
    Copyright,
    Isrc,
    Comment,
}

/// <summary>What to change in a file. Anything not mentioned stays as it is.</summary>
public sealed record TagEdits
{
    /// <summary>New values. An empty value removes the tag.</summary>
    public IReadOnlyDictionary<EditableTag, string> Values { get; init; } = new Dictionary<EditableTag, string>();

    /// <summary>New values for the Cart and BWF data of a WAV file, which is added when the file has none.</summary>
    public IReadOnlyDictionary<WaveField, string> WaveValues { get; init; } = new Dictionary<WaveField, string>();

    public CoverEdit? Cover { get; init; }

    public bool IsEmpty => Values.Count == 0 && WaveValues.Count == 0 && Cover is null;

    public static bool IsNumber(EditableTag tag) => tag
        is EditableTag.TrackNumber or EditableTag.TrackTotal
        or EditableTag.DiscNumber or EditableTag.DiscTotal
        or EditableTag.Year or EditableTag.Bpm;

    /// <summary>The name to show for a tag.</summary>
    public static string NameOf(EditableTag tag) => tag switch
    {
        EditableTag.AlbumArtist => "Album artist",
        EditableTag.TrackNumber => "Track",
        EditableTag.TrackTotal => "Total tracks",
        EditableTag.DiscNumber => "Disc",
        EditableTag.DiscTotal => "Total discs",
        EditableTag.Bpm => "BPM",
        EditableTag.Isrc => "ISRC",
        _ => tag.ToString(),
    };

    /// <summary>Returns what is wrong with a value, or null when it is acceptable.</summary>
    public static string? Validate(EditableTag tag, string value)
    {
        if (value.Length == 0 || !IsNumber(tag)) return null;

        var isNumber = uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number);
        return tag == EditableTag.Year
            ? isNumber && value.Length == 4 && number > 0 ? null : "Enter a four-digit year"
            : isNumber && number is > 0 and <= 9999 ? null : "Enter a whole number from 1 to 9999";
    }
}

/// <summary>Replaces the front cover, or removes it when <see cref="Image"/> is null.</summary>
public sealed record CoverEdit(byte[]? Image)
{
    public static bool IsSupportedImage(ReadOnlySpan<byte> data) =>
        data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])
        || data.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
}

/// <summary>The file was not changed. The message explains why, in words for the user.</summary>
public sealed class TagSaveException(string message, Exception? innerException = null)
    : Exception(message, innerException);
