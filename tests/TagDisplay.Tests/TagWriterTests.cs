using TagDisplay.Core;
using TagLib.Id3v2;
using File = System.IO.File;

namespace TagDisplay.Tests;

public sealed class TagWriterTests : IDisposable
{
    // The smallest valid PNG: one transparent pixel.
    internal static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private readonly TempFolder _folder = new();

    public static TheoryData<string> Formats => ["tone.mp3", "tone.flac", "tone.ogg", "tone.m4a", "plain.wav", "cart.wav"];

    [Theory]
    [MemberData(nameof(Formats))]
    public void Every_tag_can_be_set_changed_and_removed(string name)
    {
        var path = Create(name);
        foreach (var tag in Enum.GetValues<EditableTag>())
        {
            foreach (var value in new[] { Sample(tag, 1), Sample(tag, 2), "" })
            {
                var saved = Save(path, tag, value);
                AssertValue(tag, value, saved);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void All_tags_and_a_cover_can_be_saved_together(string name)
    {
        var path = Create(name);
        var values = Enum.GetValues<EditableTag>().ToDictionary(tag => tag, tag => Sample(tag, 1));

        var saved = TagWriter.Save(AudioFileReader.ReadDetails(path),
            new TagEdits { Values = values, Cover = new CoverEdit(Png) });

        Assert.All(values, value => AssertValue(value.Key, value.Value, saved));
        Assert.Equal(Png, AudioFileReader.ReadCover(path));

        var removed = TagWriter.Save(saved, new TagEdits { Cover = new CoverEdit(null) });
        Assert.Empty(removed.Artwork);
        Assert.Equal("Title é 1", removed.Summary.Title);
        AssertNoLeftovers();
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void All_tags_can_be_removed_at_once(string name)
    {
        var path = Create(name);
        var values = Enum.GetValues<EditableTag>().ToDictionary(tag => tag, tag => Sample(tag, 1));
        var full = TagWriter.Save(AudioFileReader.ReadDetails(path), new TagEdits { Values = values, Cover = new CoverEdit(Png) });
        var fingerprint = AudioFileReader.ReadAudioFingerprint(path);
        long sizeBeforeReplace = 0;

        var removed = TagWriter.RemoveAll(full, copy => sizeBeforeReplace = new FileInfo(copy).Length);

        Assert.All(removed.Editable, tag => Assert.Equal("", tag.Value));
        Assert.Empty(removed.Artwork);
        Assert.DoesNotContain(removed.OtherTags, tag => tag.Name != "VORBIS-VENDOR"); // Ogg files must have that one.
        Assert.Equal(full.CartFields, removed.CartFields);
        Assert.Equal(full.BroadcastWaveFields, removed.BroadcastWaveFields);
        Assert.Equal(fingerprint, AudioFileReader.ReadAudioFingerprint(path));
        Assert.Equal(new FileInfo(path).Length, sizeBeforeReplace);
        AssertNoLeftovers();

        // It can be tagged again.
        AssertValue(EditableTag.Title, "New", Save(path, EditableTag.Title, "New"));
    }

    [Fact]
    public void Nothing_is_removed_when_preparing_for_it_fails()
    {
        var path = Create("tone.mp3");
        var before = File.ReadAllBytes(path);

        Assert.Throws<TagSaveException>(() =>
            TagWriter.RemoveAll(AudioFileReader.ReadDetails(path), _ => throw new TagSaveException("No room for undo")));

        Assert.Equal(before, File.ReadAllBytes(path));
        AssertNoLeftovers();
    }

    [Fact]
    public void Wave_chunks_other_than_the_tags_stay_identical()
    {
        var path = Create("cart.wav");
        string[] chunks = ["fmt ", "bext", "cart", "zzzz", "data"];
        var before = chunks.Select(id => WaveFileBuilder.ReadChunk(path, id)).ToList();

        Save(path, EditableTag.Title, "New title");
        Save(path, EditableTag.Composer, "New composer"); // Adds an ID3 chunk.

        Assert.All(before, Assert.NotNull);
        Assert.Equal(before, chunks.Select(id => WaveFileBuilder.ReadChunk(path, id)));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void Mp3_frames_that_are_not_edited_survive(byte version)
    {
        var path = Create("tone.mp3");
        using (var file = TagLib.File.Create(path))
        {
            var id3 = (Tag)file.GetTag(TagLib.TagTypes.Id3v2, true);
            id3.Version = version;
            id3.AddFrame(new PrivateFrame("com.example", new TagLib.ByteVector([0, 1, 255])));
            id3.AddFrame(new UniqueFileIdentifierFrame("http://musicbrainz.org", new TagLib.ByteVector([65, 66])));
            id3.AddFrame(new PopularimeterFrame("me@example.com") { Rating = 196, PlayCount = 7 });
            id3.AddFrame(new CommentsFrame("second", "deu") { Text = "zweite" });
            file.RemoveTags(TagLib.TagTypes.Id3v1);
            file.Save();
        }

        Save(path, EditableTag.Title, "New title");
        Save(path, EditableTag.Comment, "New comment");

        using var saved = TagLib.File.Create(path);
        var tag = (Tag)saved.GetTag(TagLib.TagTypes.Id3v2);
        Assert.Equal(version, tag.Version);
        Assert.Equal([0, 1, 255], Assert.Single(tag.GetFrames<PrivateFrame>()).PrivateData.Data);
        Assert.Equal("http://musicbrainz.org", Assert.Single(tag.GetFrames<UniqueFileIdentifierFrame>()).Owner);
        var rating = Assert.Single(tag.GetFrames<PopularimeterFrame>());
        Assert.Equal(("me@example.com", 196, 7UL), (rating.User, rating.Rating, rating.PlayCount));
        Assert.Contains(tag.GetFrames<CommentsFrame>(), comment => comment is { Description: "second", Text: "zweite" });
        Assert.False(saved.TagTypesOnDisk.HasFlag(TagLib.TagTypes.Id3v1));
    }

    [Fact]
    public void A_slash_in_an_artist_name_is_kept()
    {
        var path = Create("untagged.wav");

        Save(path, EditableTag.Artist, "AC/DC");
        Assert.Equal("AC/DC", Save(path, EditableTag.Composer, "Young").Editable[EditableTag.Artist]);
    }

    [Theory]
    [InlineData(EditableTag.Year, "20")]
    [InlineData(EditableTag.TrackNumber, "A1")]
    [InlineData(EditableTag.Bpm, "-5")]
    public void Invalid_numbers_are_refused(EditableTag tag, string value)
    {
        var path = Create("tone.mp3");
        AssertRefused(path, new TagEdits { Values = new Dictionary<EditableTag, string> { [tag] = value } });
    }

    [Fact]
    public void A_cover_that_is_not_an_image_is_refused()
    {
        AssertRefused(Create("tone.mp3"), new TagEdits { Cover = new CoverEdit([1, 2, 3, 4]) });
    }

    [Fact]
    public void A_file_changed_by_another_program_is_not_overwritten()
    {
        var path = Create("tone.mp3");
        var opened = AudioFileReader.ReadDetails(path);
        Save(path, EditableTag.Album, "Changed elsewhere");
        var current = File.ReadAllBytes(path);

        Assert.Throws<TagSaveException>(() => TagWriter.Save(opened, Title("Mine")));

        Assert.Equal(current, File.ReadAllBytes(path));
    }

    [Fact]
    public void Read_only_and_missing_files_are_refused()
    {
        var path = Create("tone.mp3");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        AssertRefused(path, Title("New"));
        File.SetAttributes(path, FileAttributes.Normal);

        var opened = AudioFileReader.ReadDetails(path);
        File.Delete(path);
        Assert.Throws<TagSaveException>(() => TagWriter.Save(opened, Title("New")));
        AssertNoLeftovers();
    }

    [Fact]
    public void A_file_that_would_lose_something_is_refused()
    {
        // Two fields with the same name are not allowed in APE tags, and one would be dropped.
        var path = Create("tone.mp3");
        using (var file = TagLib.File.Create(path))
        {
            file.RemoveTags(TagLib.TagTypes.AllTags);
            file.Save();
        }

        File.AppendAllBytes(path, ApeTagWithDuplicateItems());
        Assert.Equal(2, AudioFileReader.ReadDetails(path).Artwork.Count(picture => picture.Data.Length == Png.Length));

        AssertRefused(path, Title("New"));
    }

    public void Dispose() => _folder.Dispose();

    private string Create(string name)
    {
        if (!name.EndsWith(".wav")) return _folder.CopyFixture(name);

        var path = _folder.File(name);
        WaveFileBuilder.Write(path, name == "cart.wav"
            ?
            [
                WaveFileBuilder.BroadcastWave("Descripción", "Studio B", 48000, version: 2, loudness: -2300),
                WaveFileBuilder.Cart("Cart title", "Cart artist", "10", "https://example.com/cut", "short"),
                ("zzzz", [1, 2, 3]),
            ]
            : []);
        return path;
    }

    private static AudioFileDetails Save(string path, EditableTag tag, string value) => TagWriter.Save(
        AudioFileReader.ReadDetails(path),
        new TagEdits { Values = new Dictionary<EditableTag, string> { [tag] = value } });

    // "5" may be stored as "05".
    private static void AssertValue(EditableTag tag, string expected, AudioFileDetails details) =>
        Assert.Equal(expected, TagEdits.IsNumber(tag) ? details.Editable[tag].TrimStart('0') : details.Editable[tag]);

    private static TagEdits Title(string value) =>
        new() { Values = new Dictionary<EditableTag, string> { [EditableTag.Title] = value } };

    private static string Sample(EditableTag tag, int variant) => tag switch
    {
        EditableTag.Year => $"200{variant}",
        _ when TagEdits.IsNumber(tag) => $"{variant * 5}",
        _ => $"{tag} é {variant}",
    };

    private void AssertRefused(string path, TagEdits edits)
    {
        var before = File.ReadAllBytes(path);
        Assert.Throws<TagSaveException>(() => TagWriter.Save(AudioFileReader.ReadDetails(path), edits));
        Assert.Equal(before, File.ReadAllBytes(path));
        AssertNoLeftovers();
    }

    private void AssertNoLeftovers() => Assert.Empty(Directory.GetFiles(_folder.Path, "~*"));

    private static byte[] ApeTagWithDuplicateItems()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        for (var i = 0; i < 2; i++)
        {
            writer.Write("cover.png\0"u8.Length + Png.Length);
            writer.Write(2); // Binary item.
            writer.Write("Cover Art (Front)\0cover.png\0"u8);
            writer.Write(Png);
        }

        writer.Write("APETAGEX"u8);
        writer.Write(2000);
        writer.Write((int)stream.Length - 12 + 32);
        writer.Write(2);
        writer.Write(0);
        writer.Write(0L);
        return stream.ToArray();
    }
}
