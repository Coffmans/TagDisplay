using System.Globalization;

namespace TagDisplay.Core;

/// <summary>The Cart and Broadcast Wave (BWF) fields that can be edited.</summary>
public enum WaveField
{
    CartTitle,
    CartArtist,
    CartCutNumber,
    CartClientId,
    CartCategory,
    CartClassification,
    CartOutCue,
    CartStartDate,
    CartStartTime,
    CartEndDate,
    CartEndTime,
    CartProducerApp,
    CartProducerAppVersion,
    CartUserDefined,
    CartUrl,
    CartTagText,
    CartTimer1,
    CartTimer2,
    CartTimer3,
    CartTimer4,
    CartTimer5,
    CartTimer6,
    CartTimer7,
    CartTimer8,
    Description,
    Originator,
    OriginatorReference,
    OriginationDate,
    OriginationTime,
    TimeReference,
    CodingHistory,
}

public enum WaveFieldKind
{
    Text,

    /// <summary>Text with several lines and no maximum length, at the end of the chunk.</summary>
    LongText,

    /// <summary>yyyy-mm-dd</summary>
    Date,

    /// <summary>hh:mm:ss</summary>
    Time,

    /// <summary>A position in the audio, stored as a number of samples.</summary>
    Position,

    /// <summary>A name of up to four characters and a position in the audio.</summary>
    Timer,
}

/// <summary>How a field is stored, and which values it accepts.</summary>
public sealed record WaveFieldInfo(WaveField Field, string Label, WaveFieldKind Kind, int Offset, int Length)
{
    internal const string CartChunk = "cart";
    internal const string BroadcastWaveChunk = "bext";

    private const int TimerNameLength = 4;

    // The layouts are defined by AES46 (Cart) and EBU Tech 3285 (BWF).
    public static IReadOnlyList<WaveFieldInfo> All { get; } =
    [
        new(WaveField.CartTitle, "Title", WaveFieldKind.Text, 4, 64),
        new(WaveField.CartArtist, "Artist", WaveFieldKind.Text, 68, 64),
        new(WaveField.CartCutNumber, "Cut number", WaveFieldKind.Text, 132, 64),
        new(WaveField.CartClientId, "Client ID", WaveFieldKind.Text, 196, 64),
        new(WaveField.CartCategory, "Category", WaveFieldKind.Text, 260, 64),
        new(WaveField.CartClassification, "Classification", WaveFieldKind.Text, 324, 64),
        new(WaveField.CartOutCue, "Out cue", WaveFieldKind.Text, 388, 64),
        new(WaveField.CartStartDate, "Start date", WaveFieldKind.Date, 452, 10),
        new(WaveField.CartStartTime, "Start time", WaveFieldKind.Time, 462, 8),
        new(WaveField.CartEndDate, "End date", WaveFieldKind.Date, 470, 10),
        new(WaveField.CartEndTime, "End time", WaveFieldKind.Time, 480, 8),
        new(WaveField.CartProducerApp, "Producer app", WaveFieldKind.Text, 488, 64),
        new(WaveField.CartProducerAppVersion, "Producer app version", WaveFieldKind.Text, 552, 64),
        new(WaveField.CartUserDefined, "User defined", WaveFieldKind.Text, 616, 64),
        new(WaveField.CartUrl, "URL", WaveFieldKind.Text, 1024, 1024),
        new(WaveField.CartTagText, "Tag text", WaveFieldKind.LongText, 2048, 0),
        .. Enumerable.Range(0, 8).Select(index => new WaveFieldInfo(
            WaveField.CartTimer1 + index, $"Timer {index + 1}", WaveFieldKind.Timer, 684 + index * 8, 8)),
        new(WaveField.Description, "Description", WaveFieldKind.Text, 0, 256),
        new(WaveField.Originator, "Originator", WaveFieldKind.Text, 256, 32),
        new(WaveField.OriginatorReference, "Originator reference", WaveFieldKind.Text, 288, 32),
        new(WaveField.OriginationDate, "Origination date", WaveFieldKind.Date, 320, 10),
        new(WaveField.OriginationTime, "Origination time", WaveFieldKind.Time, 330, 8),
        new(WaveField.TimeReference, "Time reference", WaveFieldKind.Position, 338, 8),
        new(WaveField.CodingHistory, "Coding history", WaveFieldKind.LongText, 602, 0),
    ];

    public bool IsCart => Field < WaveField.Description;

    internal string Chunk => IsCart ? CartChunk : BroadcastWaveChunk;

    public static WaveFieldInfo Of(WaveField field) => All[(int)field];

    /// <summary>Returns what is wrong with a value, or null when it is acceptable.</summary>
    public string? Validate(string value)
    {
        if (value.Length == 0) return null;
        switch (Kind)
        {
            case WaveFieldKind.Date:
                return DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
                    ? null
                    : "Enter a date as year-month-day, such as 2026-03-31";
            case WaveFieldKind.Time:
                return TimeOnly.TryParseExact(value, "HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
                    ? null
                    : "Enter a 24-hour time, such as 17:30:00";
            case WaveFieldKind.Position:
                return TryParsePosition(value, out _) ? null : "Enter hours, minutes and seconds, such as 01:02:03.500";
            case WaveFieldKind.Timer:
                return TryParseTimer(value, out var name, out _)
                    ? InvalidCharacter(name)
                    : "Enter a name of up to 4 characters and a time, such as SEG1 2:31.500";
            default:
                return InvalidCharacter(value) ?? (Kind == WaveFieldKind.Text && value.ReplaceLineEndings("\r\n").Length > Length
                    ? $"Use at most {Length} characters. This is {value.ReplaceLineEndings("\r\n").Length}."
                    : null);
        }
    }

    internal static bool TryParseTimer(string value, out string name, out decimal seconds)
    {
        var space = value.LastIndexOf(' ');
        name = space < 0 ? "" : value[..space].Trim();
        seconds = 0;
        return name.Length is > 0 and <= TimerNameLength && TryParsePosition(value[(space + 1)..], out seconds);
    }

    /// <summary>Reads "seconds", "minutes:seconds" or "hours:minutes:seconds", with an optional fraction.</summary>
    internal static bool TryParsePosition(string value, out decimal seconds)
    {
        seconds = 0;
        var parts = value.Split(':');
        if (parts.Length > 3) return false;
        for (var i = 0; i < parts.Length; i++)
        {
            var style = i == parts.Length - 1 ? NumberStyles.AllowDecimalPoint : NumberStyles.None;
            if (parts[i].Length > 12 || !decimal.TryParse(parts[i], style, CultureInfo.InvariantCulture, out var part)) return false;
            if (i > 0 && part >= 60) return false;
            seconds = seconds * 60 + part;
        }

        return true;
    }

    // Both standards only know single-byte characters.
    private static string? InvalidCharacter(string value)
    {
        foreach (var character in value.EnumerateRunes())
        {
            if (character.Value is 0 or > 0xFF) return $"The character {character} can't be stored in this field";
        }

        return null;
    }
}
