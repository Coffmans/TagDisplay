using TagDisplay.Core;

namespace TagDisplay.Tests;

public class AudioFileReaderTests
{
    [Theory]
    [InlineData("tone.mp3", 44100, 0)]
    [InlineData("tone.flac", 44100, 16)]
    [InlineData("tone.ogg", 44100, 0)]
    [InlineData("tone.m4a", 44100, 0)]
    public void Reads_tags_and_properties(string fixture, double sampleRate, int bitDepth)
    {
        var summary = AudioFileReader.ReadSummary(TempFolder.Fixture(fixture));

        Assert.Null(summary.Error);
        Assert.Equal("Test Tone", summary.Title);
        Assert.Equal("Sine Wave", summary.Artist);
        Assert.Equal("Fixtures", summary.Album);
        Assert.Equal(sampleRate, summary.SampleRateHz);
        Assert.Equal(2, summary.Channels);
        Assert.InRange(summary.Duration.TotalSeconds, 0.9, 1.2);
        Assert.True(summary.BitrateKbps > 0);
        if (bitDepth > 0) Assert.Equal(bitDepth, summary.BitDepth);
        Assert.False(summary.HasCart || summary.HasBroadcastWave);
    }

    [Fact]
    public void Wave_tags_at_the_very_end_of_the_file_are_read()
    {
        using var folder = new TempFolder();
        var path = folder.File("info.wav");
        WaveFileBuilder.Write(path);
        byte[] info = [.. "INFOINAM"u8, 6, 0, 0, 0, .. "Hello\0"u8];
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite))
        {
            stream.Seek(0, SeekOrigin.End);
            stream.Write([.. "LIST"u8, (byte)info.Length, 0, 0, 0, .. info]);
            stream.Position = 4;
            stream.Write(BitConverter.GetBytes((int)stream.Length - 8));
        }

        Assert.Equal("Hello", AudioFileReader.ReadSummary(path).Title);
    }

    [Fact]
    public void Details_include_artwork_track_and_disc()
    {
        var details = AudioFileReader.ReadDetails(TempFolder.Fixture("tone.mp3"));

        var artwork = Assert.Single(details.Artwork);
        Assert.Equal("Front cover", artwork.Type);
        Assert.Equal("image/png", artwork.MimeType);
        Assert.Equal(artwork.Data, AudioFileReader.ReadCover(TempFolder.Fixture("tone.mp3")));
        Assert.Equal("3 of 12", Value(details.Tags, "Track"));
        Assert.Equal("1 of 2", Value(details.Tags, "Disc"));
        Assert.Equal("120", Value(details.Tags, "BPM"));
    }

    [Fact]
    public void Cart_only_file_gets_its_title_from_the_cart_chunk()
    {
        using var folder = new TempFolder();
        var path = folder.File("cart.wav");
        WaveFileBuilder.Write(path, WaveFileBuilder.Cart("Café Sweeper", "Station Voice", "10234"));

        var details = AudioFileReader.ReadDetails(path);

        Assert.True(details.Summary.HasCart);
        Assert.False(details.Summary.HasBroadcastWave);
        Assert.Equal("Café Sweeper", details.Summary.Title);
        Assert.Equal("Station Voice", details.Summary.Artist);
        Assert.Equal("10234", Value(details.CartFields, "Cut number"));
        Assert.Equal("MUSIC", Value(details.CartFields, "Category"));
        Assert.Equal("2026-01-02", Value(details.CartFields, "Start date"));
        Assert.Equal("23:59:59", Value(details.CartFields, "End time"));
        Assert.Equal("32768", Value(details.CartFields, "Level reference"));
        Assert.Equal("00:00:00.500 (24000 samples)", Value(details.CartFields, "Timer 1: INT"));
        Assert.DoesNotContain(details.CartFields, field => field.Name.StartsWith("Timer 2"));
        Assert.DoesNotContain(details.OtherTags, field => field.Name.StartsWith("cart."));
    }

    [Fact]
    public void Cart_tag_text_and_url_do_not_leak_into_each_other()
    {
        using var folder = new TempFolder();
        var path = folder.File("cart.wav");
        const string url = "https://example.com/a/fairly/long/address/for/this/cut";
        WaveFileBuilder.Write(path, WaveFileBuilder.Cart("T", "A", "1", url, "short"));

        var fields = AudioFileReader.ReadDetails(path).CartFields;

        Assert.Equal(url, Value(fields, "URL"));
        Assert.Equal("short", Value(fields, "Tag text"));
    }

    [Fact]
    public void Missing_cart_tag_text_is_left_out()
    {
        using var folder = new TempFolder();
        var path = folder.File("cart.wav");
        WaveFileBuilder.Write(path, WaveFileBuilder.Cart("T", "A", "1", "https://example.com"));

        Assert.DoesNotContain(AudioFileReader.ReadDetails(path).CartFields, field => field.Name == "Tag text");
    }

    [Fact]
    public void Reads_broadcast_wave_fields()
    {
        using var folder = new TempFolder();
        var path = folder.File("bwf.wav");
        WaveFileBuilder.Write(path, WaveFileBuilder.BroadcastWave("Morning interview", "Studio B", 48000UL * 3661));

        var details = AudioFileReader.ReadDetails(path);

        Assert.True(details.Summary.HasBroadcastWave);
        Assert.False(details.Summary.HasCart);
        Assert.Equal("Morning interview", Value(details.BroadcastWaveFields, "Description"));
        Assert.Equal("Studio B", Value(details.BroadcastWaveFields, "Originator"));
        Assert.Equal("2026-05-06", Value(details.BroadcastWaveFields, "Origination date"));
        Assert.StartsWith("01:01:01.000", Value(details.BroadcastWaveFields, "Time reference"));
        Assert.StartsWith("A=PCM", Value(details.BroadcastWaveFields, "Coding history"));
        Assert.DoesNotContain(details.BroadcastWaveFields, field => field.Name == "UMID");
        Assert.DoesNotContain(details.BroadcastWaveFields, field => field.Name.Contains("oudness"));
    }

    [Fact]
    public void Version_2_broadcast_wave_shows_loudness()
    {
        using var folder = new TempFolder();
        var path = folder.File("bwf.wav");
        WaveFileBuilder.Write(path, WaveFileBuilder.BroadcastWave("D", "O", 0, version: 2, loudness: -2300));

        var loudness = Value(AudioFileReader.ReadDetails(path).BroadcastWaveFields, "Integrated loudness (LUFS)");

        Assert.StartsWith("-23", loudness);
    }

    [Fact]
    public void Untagged_file_has_no_title()
    {
        using var folder = new TempFolder();
        var path = folder.File("untagged.wav");
        WaveFileBuilder.Write(path);

        Assert.Equal("", AudioFileReader.ReadSummary(path).Title);
    }

    [Theory]
    [InlineData("broken.mp3")]
    [InlineData("broken.wav")]
    [InlineData("broken.flac")]
    public void Unreadable_file_reports_an_error(string name)
    {
        using var folder = new TempFolder();
        var path = folder.File(name);
        File.WriteAllText(path, "this is not audio");

        Assert.NotNull(AudioFileReader.ReadSummary(path).Error);
        Assert.NotNull(AudioFileReader.ReadDetails(path).Summary.Error);
    }

    [Fact]
    public void Reading_never_changes_the_file()
    {
        using var folder = new TempFolder();
        var path = folder.CopyFixture("tone.mp3");
        var before = File.ReadAllBytes(path);

        AudioFileReader.ReadDetails(path);

        Assert.Equal(before, File.ReadAllBytes(path));
    }

    private static string Value(IEnumerable<TagField> fields, string name) =>
        Assert.Single(fields, field => field.Name == name).Value;
}
