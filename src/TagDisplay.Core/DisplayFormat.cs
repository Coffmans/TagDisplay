using System.Globalization;

namespace TagDisplay.Core;

/// <summary>Turns raw audio values into the text shown on screen.</summary>
public static class DisplayFormat
{
    public static string Duration(TimeSpan value) => value.TotalHours >= 1
        ? string.Create(CultureInfo.InvariantCulture, $"{(int)value.TotalHours}:{value.Minutes:00}:{value.Seconds:00}")
        : string.Create(CultureInfo.InvariantCulture, $"{value.Minutes}:{value.Seconds:00}");

    public static string Bitrate(int kbps, bool isVariable) =>
        kbps <= 0 ? "" : $"{kbps} kbps{(isVariable ? " VBR" : "")}";

    public static string SampleRate(double hertz) =>
        hertz <= 0 ? "" : string.Create(CultureInfo.CurrentCulture, $"{hertz / 1000:0.###} kHz");

    public static string BitDepth(int bits) => bits <= 0 ? "" : $"{bits} bit";

    public static string FileSize(long bytes)
    {
        const double kilobyte = 1024;
        return bytes switch
        {
            < 1024 => $"{bytes} bytes",
            < 1024 * 1024 => string.Create(CultureInfo.CurrentCulture, $"{bytes / kilobyte:0.#} KB"),
            < 1024L * 1024 * 1024 => string.Create(CultureInfo.CurrentCulture, $"{bytes / kilobyte / kilobyte:0.#} MB"),
            _ => string.Create(CultureInfo.CurrentCulture, $"{bytes / kilobyte / kilobyte / kilobyte:0.##} GB"),
        };
    }

    /// <summary>Formats a position counted in samples, which is how BWF and Cart store times.</summary>
    public static string SamplePosition(string rawSamples, double sampleRateHz)
    {
        if (sampleRateHz <= 0
            || !ulong.TryParse(rawSamples, NumberStyles.None, CultureInfo.InvariantCulture, out var samples))
        {
            return rawSamples;
        }

        var seconds = samples / sampleRateHz;
        if (seconds > TimeSpan.MaxValue.TotalSeconds / 2) return rawSamples;

        var time = TimeSpan.FromSeconds(seconds);
        return string.Create(CultureInfo.InvariantCulture,
            $"{(long)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}.{time.Milliseconds:000} ({samples} samples)");
    }
}
