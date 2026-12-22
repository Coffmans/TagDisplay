using System.Globalization;
using ATL;

namespace TagDisplay.Core;

/// <summary>Reads tags and audio properties with ATL.NET. See <see cref="TagWriter"/> for changing them.</summary>
public static class AudioFileReader
{
    private const string CartPrefix = "cart.";
    private const string BroadcastWavePrefix = "bext.";

    // Standard tags that ATL only reports as custom fields in some formats.
    private const string GroupingKey = "GROUPING";
    private const string PublisherKey = "WM/Publisher";
    private const string TrackTotalKey = "TrackTotal";
    private static readonly HashSet<string> PromotedKeys =
        new(StringComparer.OrdinalIgnoreCase) { GroupingKey, PublisherKey, TrackTotalKey };

    /// <summary>The entries of <see cref="AudioFileDetails.Tags"/> that <see cref="EditableTag"/> covers.</summary>
    internal static readonly HashSet<string> EditableNames =
    [
        "Title", "Artist", "Album", "Album artist", "Track", "Disc", "Year", "Genre", "BPM", "Composer",
        "Conductor", "Grouping", "Publisher", "Copyright", "ISRC", "Comment",
    ];

    /// <summary>Reads what the grid needs. Never throws for a bad file; see <see cref="AudioFileSummary.Error"/>.</summary>
    public static AudioFileSummary ReadSummary(string path)
    {
        try
        {
            return Read(path, (track, wave) => CreateSummary(path, track, wave));
        }
        catch (Exception exception)
        {
            return Failed(path, exception.Message);
        }
    }

    /// <summary>Reads everything, artwork included. Never throws for a bad file.</summary>
    public static AudioFileDetails ReadDetails(string path)
    {
        try
        {
            return Read(path, (track, wave) => CreateDetails(path, track, wave));
        }
        catch (Exception exception)
        {
            return new AudioFileDetails { Summary = Failed(path, exception.Message) };
        }
    }

    /// <summary>Returns the front cover, or the first picture when none is marked as such.</summary>
    public static byte[]? ReadCover(string path)
    {
        try
        {
            return Read(path, (track, _) =>
            {
                var pictures = track.EmbeddedPictures;
                var cover = pictures.FirstOrDefault(picture => picture.PicType == PictureInfo.PIC_TYPE.Front)
                            ?? pictures.FirstOrDefault();
                return cover?.PictureData;
            });
        }
        catch (Exception)
        {
            // A missing thumbnail is not worth reporting: the row already carries any read error.
            return null;
        }
    }

    /// <summary>
    /// Identifies the audio in a file. Copies have the same fingerprint even when their tags differ, but not when they
    /// have another format or quality. Returns null when the file cannot be read.
    /// </summary>
    public static string? ReadAudioFingerprint(string path)
    {
        try
        {
            return AudioFingerprint.Compute(path);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static AudioFileDetails CreateDetails(string path, Track track, WaveMetadata? wave)
    {
        var summary = CreateSummary(path, track, wave);
        if (summary.Error is not null) return new AudioFileDetails { Summary = summary };

        var additional = track.AdditionalFields;
        return new AudioFileDetails
        {
            Summary = summary,
            Tags = ReadTags(track, wave),
            Editable = ReadEditable(track),
            EditableWave = wave?.GetEditable(summary.SampleRateHz) ?? new Dictionary<WaveField, string>(),
            AudioProperties = ReadAudioProperties(track, summary),
            CartFields = wave?.DescribeCart(summary.SampleRateHz) ?? [],
            BroadcastWaveFields = wave?.DescribeBroadcastWave(summary.SampleRateHz) ?? [],
            OtherTags = [.. additional
                .Where(field => !IsCart(field.Key) && !IsBroadcastWave(field.Key)
                                && !PromotedKeys.Contains(field.Key) && !IsBlank(field.Value))
                .OrderBy(field => field.Key, StringComparer.OrdinalIgnoreCase)
                .Select(field => new TagField(field.Key, field.Value))],
            Artwork = ReadArtwork(track),
        };
    }

    // ATL reads pictures from the file when they are first used, so the track must not outlive the stream.
    private static T Read<T>(string path, Func<Track, WaveMetadata?, T> read)
    {
        var options = new ReadWriteOptions
        {
            // Otherwise an untagged file looks as if it had a title.
            UseFileNameWhenNoTitle = false,

            // Otherwise "AC/DC" in an ID3v2.3 tag becomes two artists.
            ID3v2_separatev2v3Values = false,
        };
        if (!WaveStream.IsWave(path)) return read(new Track(path, options), null);

        using var stream = new WaveStream(path);
        var wave = WaveMetadata.Read(stream);
        stream.Position = 0;
        return read(new Track(stream, ".wav", options), wave);
    }

    private static AudioFileSummary Failed(string path, string message) => new()
    {
        Path = path,
        Error = message,
        FileSizeBytes = File.Exists(path) ? new FileInfo(path).Length : 0,
    };

    private static AudioFileSummary CreateSummary(string path, Track track, WaveMetadata? wave)
    {
        // ATL does not throw on content it cannot decode; it returns a track with no audio in it.
        if (track.DurationMs <= 0 && track.SampleRate <= 0)
        {
            return Failed(path, "Not a readable audio file");
        }

        return new AudioFileSummary
        {
            Path = path,
            // Radio WAVs often carry a title and artist only in the Cart chunk.
            Title = FirstNonBlank(track.Title, wave?.Get(WaveField.CartTitle, track.SampleRate)),
            Artist = FirstNonBlank(track.Artist, wave?.Get(WaveField.CartArtist, track.SampleRate)),
            Album = Clean(track.Album),
            Duration = TimeSpan.FromMilliseconds(track.DurationMs),
            Format = track.AudioFormat.ShortName,
            BitrateKbps = track.Bitrate,
            IsVariableBitrate = track.IsVBR,
            SampleRateHz = track.SampleRate,
            BitDepth = Math.Max(0, track.BitDepth),
            Channels = track.ChannelsArrangement?.NbChannels ?? 0,
            ChannelLayout = track.ChannelsArrangement?.Description ?? "",
            FileSizeBytes = new FileInfo(path).Length,
            HasCart = wave?.HasCart ?? false,
            HasBroadcastWave = wave?.HasBroadcastWave ?? false,
        };
    }

    private static List<TagField> ReadTags(Track track, WaveMetadata? wave)
    {
        var fields = new List<TagField>();
        Add(fields, "Title", track.Title);
        Add(fields, "Artist", track.Artist);
        Add(fields, "Album", track.Album);
        Add(fields, "Album artist", track.AlbumArtist);
        Add(fields, "Track", NumberOfTotal(TrackNumber(track), TrackTotal(track)));
        Add(fields, "Disc", NumberOfTotal(track.DiscNumber is > 0 ? Text(track.DiscNumber) : "", track.DiscTotal));
        Add(fields, "Year", track.Year is > 0 ? Text(track.Year) : "");
        Add(fields, "Genre", track.Genre);
        Add(fields, "BPM", track.BPM is > 0 ? Text(track.BPM) : "");
        Add(fields, "Composer", track.Composer);
        Add(fields, "Conductor", track.Conductor);
        Add(fields, "Lyricist", track.Lyricist);
        Add(fields, "Involved people", track.InvolvedPeople);
        Add(fields, "Grouping", Grouping(track));
        Add(fields, "Publisher", Publisher(track));
        Add(fields, "Copyright", track.Copyright);
        Add(fields, "ISRC", track.ISRC);
        Add(fields, "Catalog number", track.CatalogNumber);
        Add(fields, "Language", track.Language);
        Add(fields, "Rating", track.Popularity is > 0
            ? string.Create(CultureInfo.CurrentCulture, $"{track.Popularity * 5:0.#} / 5")
            : "");
        Add(fields, "Encoded by", track.EncodedBy);
        Add(fields, "Encoder", track.Encoder);
        Add(fields, "Comment", track.Comment);
        if (wave?.IsDescriptionTag(track.Description) is not true) Add(fields, "Description", track.Description);
        Add(fields, "Long description", track.LongDescription);
        Add(fields, "Lyrics", string.Join("\n\n", track.Lyrics.Select(lyrics => lyrics.UnsynchronizedLyrics)));
        return fields;
    }

    private static Dictionary<EditableTag, string> ReadEditable(Track track)
    {
        return new Dictionary<EditableTag, string>
        {
            [EditableTag.Title] = Clean(track.Title),
            [EditableTag.Artist] = Clean(track.Artist),
            [EditableTag.Album] = Clean(track.Album),
            [EditableTag.AlbumArtist] = Clean(track.AlbumArtist),
            [EditableTag.TrackNumber] = TrackNumber(track),
            [EditableTag.TrackTotal] = Number(TrackTotal(track)),
            [EditableTag.DiscNumber] = Number(track.DiscNumber),
            [EditableTag.DiscTotal] = Number(track.DiscTotal),
            [EditableTag.Year] = Number(track.Year),
            [EditableTag.Genre] = Clean(track.Genre),
            [EditableTag.Bpm] = Number(track.BPM),
            [EditableTag.Composer] = Clean(track.Composer),
            [EditableTag.Conductor] = Clean(track.Conductor),
            [EditableTag.Grouping] = Grouping(track),
            [EditableTag.Publisher] = Publisher(track),
            [EditableTag.Copyright] = Clean(track.Copyright),
            [EditableTag.Isrc] = Clean(track.ISRC),
            [EditableTag.Comment] = Clean(track.Comment),
        };

        static string Number(float? value) => value is > 0 ? value.Value.ToString(CultureInfo.InvariantCulture) : "";
    }

    private static List<TagField> ReadAudioProperties(Track track, AudioFileSummary summary)
    {
        var fields = new List<TagField>();
        Add(fields, "Format", track.AudioFormat.Name);
        Add(fields, "Duration", DisplayFormat.Duration(summary.Duration));
        Add(fields, "Bit rate", DisplayFormat.Bitrate(summary.BitrateKbps, summary.IsVariableBitrate));
        Add(fields, "Sample rate", DisplayFormat.SampleRate(summary.SampleRateHz));
        Add(fields, "Bit depth", DisplayFormat.BitDepth(summary.BitDepth));
        Add(fields, "Channels", summary.ChannelLayout);
        Add(fields, "Tag types", string.Join(", ", track.MetadataFormats.Select(format => format.Name)));
        Add(fields, "File size", DisplayFormat.FileSize(summary.FileSizeBytes));
        Add(fields, "Modified", File.GetLastWriteTime(summary.Path).ToString("g", CultureInfo.CurrentCulture));
        Add(fields, "Location", summary.Path);
        return fields;
    }

    private static List<Artwork> ReadArtwork(Track track) => [.. track.EmbeddedPictures
        .Select(picture => new Artwork(
            PictureTypeName(picture),
            Clean(picture.Description),
            picture.MimeType,
            picture.PictureData))];

    private static string PictureTypeName(PictureInfo picture) => picture.PicType switch
    {
        PictureInfo.PIC_TYPE.Front => "Front cover",
        PictureInfo.PIC_TYPE.Back => "Back cover",
        PictureInfo.PIC_TYPE.CD => "Media",
        PictureInfo.PIC_TYPE.Generic => "Picture",
        PictureInfo.PIC_TYPE.Unsupported => "Other picture",
        var other => other.ToString(),
    };

    private static string NumberOfTotal(string number, int? total) => (number.Length > 0, total is > 0) switch
    {
        (true, true) => $"{number} of {total}",
        (false, true) => $"? of {total}",
        _ => number,
    };

    // A total without a number is stored as "0/12".
    private static string TrackNumber(Track track) => Clean(track.TrackNumberStr).Trim('0').Length == 0
        ? ""
        : Clean(track.TrackNumberStr);

    private static int? TrackTotal(Track track)
    {
        if (track.TrackTotal is > 0) return track.TrackTotal;
        return int.TryParse(Promoted(track, TrackTotalKey), CultureInfo.InvariantCulture, out var total) ? total : null;
    }

    private static string Grouping(Track track) => FirstNonBlank(track.Group, Promoted(track, GroupingKey));

    private static string Publisher(Track track) => FirstNonBlank(track.Publisher, Promoted(track, PublisherKey));

    private static string? Promoted(Track track, string key) => track.AdditionalFields
        .FirstOrDefault(field => field.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value;

    private static string Text(IFormattable? value) => value?.ToString(null, CultureInfo.CurrentCulture) ?? "";

    private static void Add(List<TagField> fields, string name, string? value)
    {
        if (!IsBlank(value)) fields.Add(new TagField(name, Clean(value)));
    }

    private static string FirstNonBlank(string? first, string? second) => IsBlank(first) ? Clean(second) : Clean(first);

    private static bool IsBlank(string? value) => string.IsNullOrWhiteSpace(value?.Trim('\0'));

    private static string Clean(string? value) => value?.Trim('\0', ' ', '\r', '\n', '\t') ?? "";

    private static bool IsCart(string key) => key.StartsWith(CartPrefix, StringComparison.OrdinalIgnoreCase);

    private static bool IsBroadcastWave(string key) =>
        key.StartsWith(BroadcastWavePrefix, StringComparison.OrdinalIgnoreCase);
}
