using System.Globalization;
using ATL;

namespace TagDisplay.Core;

/// <summary>Reads tags and audio properties with ATL.NET. See <see cref="TagWriter"/> for changing them.</summary>
public static class AudioFileReader
{
    private const string CartPrefix = "cart.";
    private const string BroadcastWavePrefix = "bext.";

    private static readonly (string Key, string Label)[] CartLabels =
    [
        ("cart.title", "Title"),
        ("cart.artist", "Artist"),
        ("cart.cutNumber", "Cut number"),
        ("cart.clientId", "Client ID"),
        ("cart.category", "Category"),
        ("cart.classification", "Classification"),
        ("cart.outCue", "Out cue"),
        ("cart.startDate", "Start date"),
        ("cart.startTime", "Start time"),
        ("cart.endDate", "End date"),
        ("cart.endTime", "End time"),
        ("cart.producerAppId", "Producer app"),
        ("cart.producerAppVersion", "Producer app version"),
        ("cart.userDef", "User defined"),
        ("cart.dwLevelReference", "Level reference"),
        ("cart.url", "URL"),
        ("cart.version", "Cart version"),
    ];

    private static readonly (string Key, string Label)[] BroadcastWaveLabels =
    [
        ("bext.description", "Description"),
        ("bext.originator", "Originator"),
        ("bext.originatorReference", "Originator reference"),
        ("bext.originationDate", "Origination date"),
        ("bext.originationTime", "Origination time"),
        ("bext.timeReference", "Time reference"),
        ("bext.version", "BWF version"),
        ("bext.UMID", "UMID"),
        ("bext.loudnessValue", "Integrated loudness (LUFS)"),
        ("bext.loudnessRange", "Loudness range (LU)"),
        ("bext.maxTruePeakLevel", "Max true peak (dBTP)"),
        ("bext.maxMomentaryLoudness", "Max momentary loudness (LUFS)"),
        ("bext.maxShortTermLoudness", "Max short-term loudness (LUFS)"),
        ("bext.codingHistory", "Coding history"),
    ];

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

    private static readonly HashSet<string> LoudnessLabels =
    [
        .. BroadcastWaveLabels
            .Where(field => field.Key.Contains("loudness", StringComparison.OrdinalIgnoreCase)
                            || field.Key == "bext.maxTruePeakLevel")
            .Select(field => field.Label),
    ];

    /// <summary>Reads what the grid needs. Never throws for a bad file; see <see cref="AudioFileSummary.Error"/>.</summary>
    public static AudioFileSummary ReadSummary(string path)
    {
        try
        {
            return Read(path, track => CreateSummary(path, track));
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
            return Read(path, track => CreateDetails(path, track));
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
            return Read(path, track =>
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

    private static AudioFileDetails CreateDetails(string path, Track track)
    {
        var summary = CreateSummary(path, track);
        if (summary.Error is not null) return new AudioFileDetails { Summary = summary };

        var additional = track.AdditionalFields;
        return new AudioFileDetails
        {
            Summary = summary,
            Tags = ReadTags(track),
            Editable = ReadEditable(track),
            AudioProperties = ReadAudioProperties(track, summary),
            CartFields = ReadCart(additional, summary),
            BroadcastWaveFields = ReadBroadcastWave(track, summary),
            OtherTags = additional
                .Where(field => !IsCart(field.Key) && !IsBroadcastWave(field.Key)
                                && !PromotedKeys.Contains(field.Key) && !IsBlank(field.Value))
                .OrderBy(field => field.Key, StringComparer.OrdinalIgnoreCase)
                .Select(field => new TagField(field.Key, field.Value))
                .ToList(),
            Artwork = ReadArtwork(track),
        };
    }

    // ATL reads pictures from the file when they are first used, so the track must not outlive the stream.
    private static T Read<T>(string path, Func<Track, T> read)
    {
        var options = new ReadWriteOptions
        {
            // Otherwise an untagged file looks as if it had a title.
            UseFileNameWhenNoTitle = false,

            // Otherwise "AC/DC" in an ID3v2.3 tag becomes two artists.
            ID3v2_separatev2v3Values = false,
        };
        if (!WaveStream.IsWave(path)) return read(new Track(path, options));

        using var stream = new WaveStream(path);
        return read(new Track(stream, ".wav", options));
    }

    private static AudioFileSummary Failed(string path, string message) => new()
    {
        Path = path,
        Error = message,
        FileSizeBytes = File.Exists(path) ? new FileInfo(path).Length : 0,
    };

    private static AudioFileSummary CreateSummary(string path, Track track)
    {
        // ATL does not throw on content it cannot decode; it returns a track with no audio in it.
        if (track.DurationMs <= 0 && track.SampleRate <= 0)
        {
            return Failed(path, "Not a readable audio file");
        }

        var additional = track.AdditionalFields;
        return new AudioFileSummary
        {
            Path = path,
            // Radio WAVs often carry a title and artist only in the Cart chunk.
            Title = FirstNonBlank(track.Title, Lookup(additional, "cart.title")),
            Artist = FirstNonBlank(track.Artist, Lookup(additional, "cart.artist")),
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
            HasCart = additional.Keys.Any(IsCart),
            HasBroadcastWave = additional.Keys.Any(IsBroadcastWave),
        };
    }

    private static List<TagField> ReadTags(Track track)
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
        Add(fields, "Description", track.Description);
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

    private static List<TagField> ReadCart(IDictionary<string, string> additional, AudioFileSummary summary)
    {
        if (!summary.HasCart) return [];

        var fields = ReadLabelled(additional, CartLabels);
        Add(fields, "Tag text", CartTagTextReader.Read(summary.Path));

        for (var timer = 1; timer <= 8; timer++)
        {
            var usage = Clean(Lookup(additional, $"cart.postTimerUsageId[{timer}]"));
            if (usage.Length == 0) continue;
            var position = Clean(Lookup(additional, $"cart.postTimerValue[{timer}]"));
            fields.Add(new TagField($"Timer {timer}: {usage}", DisplayFormat.SamplePosition(position, summary.SampleRateHz)));
        }

        return fields;
    }

    private static List<TagField> ReadBroadcastWave(Track track, AudioFileSummary summary)
    {
        if (!summary.HasBroadcastWave) return [];

        var fields = ReadLabelled(track.AdditionalFields, BroadcastWaveLabels);

        // Loudness was added in BWF version 2. Before that these bytes are reserved and read as a false 0.
        if (Lookup(track.AdditionalFields, "bext.version") is "0" or "1")
        {
            fields.RemoveAll(field => LoudnessLabels.Contains(field.Name));
        }

        // All zeros means that no UMID was assigned.
        fields.RemoveAll(field => field.Name == "UMID" && field.Value.All(digit => digit == '0'));

        for (var i = 0; i < fields.Count; i++)
        {
            if (fields[i].Name == "Time reference")
            {
                fields[i] = fields[i] with { Value = DisplayFormat.SamplePosition(fields[i].Value, summary.SampleRateHz) };
            }
        }

        // ATL promotes the BWF description to the standard Description field.
        if (fields.All(field => field.Name != "Description") && !IsBlank(track.Description))
        {
            fields.Insert(0, new TagField("Description", Clean(track.Description)));
        }

        return fields;
    }

    private static List<TagField> ReadLabelled(IDictionary<string, string> additional, (string Key, string Label)[] labels)
    {
        var fields = new List<TagField>();
        foreach (var (key, label) in labels)
        {
            Add(fields, label, Lookup(additional, key));
        }

        return fields;
    }

    private static List<Artwork> ReadArtwork(Track track) => track.EmbeddedPictures
        .Select(picture => new Artwork(
            PictureTypeName(picture),
            Clean(picture.Description),
            picture.MimeType,
            picture.PictureData))
        .ToList();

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

    private static int? TrackTotal(Track track) => track.TrackTotal is > 0
        ? track.TrackTotal
        : int.TryParse(Promoted(track, TrackTotalKey), CultureInfo.InvariantCulture, out var total) ? total : null;

    private static string Grouping(Track track) => FirstNonBlank(track.Group, Promoted(track, GroupingKey));

    private static string Publisher(Track track) => FirstNonBlank(track.Publisher, Promoted(track, PublisherKey));

    private static string? Promoted(Track track, string key) => track.AdditionalFields
        .FirstOrDefault(field => field.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value;

    private static string Text(IFormattable? value) => value?.ToString(null, CultureInfo.CurrentCulture) ?? "";

    private static void Add(List<TagField> fields, string name, string? value)
    {
        if (!IsBlank(value)) fields.Add(new TagField(name, Clean(value)));
    }

    private static string? Lookup(IDictionary<string, string> fields, string key) =>
        fields.TryGetValue(key, out var value) ? value : null;

    private static string FirstNonBlank(string? first, string? second) => IsBlank(first) ? Clean(second) : Clean(first);

    private static bool IsBlank(string? value) => string.IsNullOrWhiteSpace(value?.Trim('\0'));

    private static string Clean(string? value) => value?.Trim('\0', ' ', '\r', '\n', '\t') ?? "";

    private static bool IsCart(string key) => key.StartsWith(CartPrefix, StringComparison.OrdinalIgnoreCase);

    private static bool IsBroadcastWave(string key) =>
        key.StartsWith(BroadcastWavePrefix, StringComparison.OrdinalIgnoreCase);
}
