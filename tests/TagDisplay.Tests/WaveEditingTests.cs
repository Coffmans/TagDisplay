using System.Text;
using TagDisplay.Core;

namespace TagDisplay.Tests;

/// <summary>Editing Cart and BWF data, checked against the bytes in the file.</summary>
public sealed class WaveEditingTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public static TheoryData<WaveField, string, string> Samples => new()
    {
        { WaveField.CartTitle, "Niño", "" },
        { WaveField.CartArtist, new string('x', 64), "" },
        { WaveField.CartStartDate, "2026-02-28", "" },
        { WaveField.CartEndTime, "23:59:59", "" },
        { WaveField.CartUrl, "https://example.com/new", "" },
        { WaveField.CartTagText, "<a>\n  long\n</a>", "" },
        { WaveField.CartTimer1, "SEG1 1:02.5", "SEG1 00:01:02.500" },
        { WaveField.CartTimer8, "EOD 10", "EOD 00:00:10.000" },
        { WaveField.Description, "Entrevista de la mañana", "" },
        { WaveField.Originator, "Studio C", "" },
        { WaveField.OriginationDate, "2026-12-22", "" },
        { WaveField.TimeReference, "10:00:00", "10:00:00.000" },
        { WaveField.CodingHistory, "A=PCM,F=48000,W=16,M=mono\nA=MPEG1L2,F=48000,B=256", "" },
    };

    [Theory]
    [MemberData(nameof(Samples))]
    public void Every_kind_of_field_can_be_edited_cleared_and_added(WaveField field, string value, string expected)
    {
        if (expected.Length == 0) expected = value;
        foreach (var path in new[] { Create(), CreatePlain() })
        {
            Assert.Equal(expected, Save(path, field, value).EditableWave[field].ReplaceLineEndings("\n"));

            var cleared = Save(path, field, "").EditableWave[field];
            Assert.Equal(field == WaveField.TimeReference ? "00:00:00.000" : "", cleared);
        }
    }

    [Fact]
    public void Only_the_bytes_of_the_edited_field_change()
    {
        var path = Create();
        var before = File.ReadAllBytes(path);

        Save(path, WaveField.CartArtist, "New artist");

        var after = File.ReadAllBytes(path);
        var start = IndexOf(before, "cart"u8) + 8 + 68;
        Assert.Equal(before.Length, after.Length);
        Assert.Equal("New artist".PadRight(64, '\0'), Encoding.Latin1.GetString(after, start, 64));
        Assert.Equal(before[..start], after[..start]);
        Assert.Equal(before[(start + 64)..], after[(start + 64)..]);
    }

    [Fact]
    public void Longer_text_moves_the_audio_but_does_not_change_it()
    {
        var path = Create();
        string[] others = ["fmt ", "bext", "zzzz", "data"];
        var before = others.Select(id => WaveFileBuilder.ReadChunk(path, id)).ToList();
        var text = new string('t', 5001); // Odd, so that it needs a padding byte.

        Save(path, WaveField.CartTagText, text);

        Assert.Equal(before, others.Select(id => WaveFileBuilder.ReadChunk(path, id)));
        Assert.Equal(text + "\r\n", Encoding.Latin1.GetString(WaveFileBuilder.ReadChunk(path, "cart")![2048..]));
        var bytes = File.ReadAllBytes(path);
        Assert.Equal(bytes.Length - 8, BitConverter.ToInt32(bytes, 4));
    }

    [Fact]
    public void New_chunks_have_the_right_layout_and_come_before_the_audio()
    {
        var path = CreatePlain();

        var saved = TagWriter.Save(AudioFileReader.ReadDetails(path), new TagEdits
        {
            WaveValues = new Dictionary<WaveField, string>
            {
                [WaveField.CartTitle] = "Title",
                [WaveField.TimeReference] = "0:01",
            },
        });

        Assert.True(saved.Summary is { HasCart: true, HasBroadcastWave: true, Title: "Title" });
        var cart = WaveFileBuilder.ReadChunk(path, "cart")!;
        var bext = WaveFileBuilder.ReadChunk(path, "bext")!;
        Assert.Equal((2048, "0101Title", 32768),
            (cart.Length, Encoding.Latin1.GetString(cart, 0, 9), BitConverter.ToInt32(cart, 680)));
        Assert.Equal((602, 48000L, (short)1),
            (bext.Length, BitConverter.ToInt64(bext, 338), BitConverter.ToInt16(bext, 346)));
        var bytes = File.ReadAllBytes(path);
        Assert.InRange(IndexOf(bytes, "bext"u8), 12, IndexOf(bytes, "cart"u8));
        Assert.InRange(IndexOf(bytes, "cart"u8), 12, IndexOf(bytes, "data"u8));
    }

    [Fact]
    public void Tags_cover_and_cart_can_be_saved_together()
    {
        var saved = TagWriter.Save(AudioFileReader.ReadDetails(Create()), new TagEdits
        {
            Values = new Dictionary<EditableTag, string>
            {
                [EditableTag.Title] = "Tag title", [EditableTag.Composer] = "Composer",
            },
            WaveValues = new Dictionary<WaveField, string>
            {
                [WaveField.CartTitle] = "Cart title 2", [WaveField.Description] = "Description 2",
            },
            Cover = new CoverEdit(TagWriterTests.Png),
        });

        Assert.Equal("Tag title", saved.Editable[EditableTag.Title]);
        Assert.Equal("Composer", saved.Editable[EditableTag.Composer]);
        Assert.Equal("Cart title 2", saved.EditableWave[WaveField.CartTitle]);
        Assert.Equal("Description 2", saved.EditableWave[WaveField.Description]);
        Assert.Single(saved.Artwork);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Accented_text_keeps_the_encoding_the_file_uses(bool isUtf8)
    {
        var encoding = isUtf8 ? Encoding.UTF8 : Encoding.Latin1;
        var bext = WaveFileBuilder.BroadcastWave("", "Studio", 0);
        encoding.GetBytes("Señal").CopyTo(bext.Item2, 0);
        var path = _folder.File("accents.wav");
        WaveFileBuilder.Write(path, bext);
        Assert.Equal("Señal", AudioFileReader.ReadDetails(path).EditableWave[WaveField.Description]);

        Save(path, WaveField.Description, "Señal é");

        Assert.Equal("Señal é", encoding.GetString(WaveFileBuilder.ReadChunk(path, "bext")!, 0, 256).TrimEnd('\0'));
    }

    [Theory]
    [InlineData(WaveField.CartTitle, "Smart ’ quote")]
    [InlineData(WaveField.CartStartDate, "2026-02-30")]
    [InlineData(WaveField.CartStartDate, "1/2/2026")]
    [InlineData(WaveField.CartStartTime, "25:00:00")]
    [InlineData(WaveField.CartTimer1, "TOOLONG 1:00")]
    [InlineData(WaveField.CartTimer1, "SEG")]
    [InlineData(WaveField.CartTimer1, "SEG 90:00:00")] // More samples than fit.
    [InlineData(WaveField.TimeReference, "1:75")]
    [InlineData(WaveField.TimeReference, "-5")]
    public void Values_that_do_not_fit_are_refused(WaveField field, string value) => AssertRefused(Create(), field, value);

    [Fact]
    public void Text_that_is_too_long_is_refused_and_not_cut_off() =>
        AssertRefused(Create(), WaveField.CartTitle, new string('x', 65));

    [Fact]
    public void Files_that_are_not_wave_files_are_refused() =>
        AssertRefused(_folder.CopyFixture("tone.flac"), WaveField.CartTitle, "New");

    [Fact]
    public void A_missing_padding_byte_does_not_hide_the_next_chunk()
    {
        // "zzzz" has an odd length. Without its padding byte, "data" follows directly.
        var path = _folder.File("unpadded.wav");
        WaveFileBuilder.Write(path, ("zzzz", [1, 2, 3]));
        var bytes = File.ReadAllBytes(path);
        var padding = IndexOf(bytes, "zzzz"u8) + 8 + 3;
        bytes = [.. bytes[..padding], .. bytes[(padding + 1)..]];
        BitConverter.GetBytes(bytes.Length - 8).CopyTo(bytes, 4);
        File.WriteAllBytes(path, bytes);

        Assert.Equal("New", Save(path, WaveField.CartTitle, "New").EditableWave[WaveField.CartTitle]);
    }

    public void Dispose() => _folder.Dispose();

    private string Create()
    {
        var path = _folder.File("cart.wav");
        WaveFileBuilder.Write(path,
            WaveFileBuilder.BroadcastWave("Description", "Studio B", 48000, version: 2, loudness: -2300),
            WaveFileBuilder.Cart("Cart title", "Cart artist", "10", "https://example.com/cut", "some tag text"),
            ("zzzz", [1, 2, 3]));
        return path;
    }

    private string CreatePlain()
    {
        var path = _folder.File("plain.wav");
        WaveFileBuilder.Write(path);
        return path;
    }

    private static AudioFileDetails Save(string path, WaveField field, string value) => TagWriter.Save(
        AudioFileReader.ReadDetails(path),
        new TagEdits { WaveValues = new Dictionary<WaveField, string> { [field] = value } });

    private void AssertRefused(string path, WaveField field, string value)
    {
        var before = File.ReadAllBytes(path);
        Assert.Throws<TagSaveException>(() => Save(path, field, value));
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Empty(Directory.GetFiles(_folder.Path, "~*"));
    }

    private static int IndexOf(byte[] data, ReadOnlySpan<byte> text) => data.AsSpan().IndexOf(text);
}
