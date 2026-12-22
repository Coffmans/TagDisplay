using TagDisplay.Core;

namespace TagDisplay.Tests;

public class AudioScannerTests
{
    [Fact]
    public void Finds_every_supported_extension_including_ape()
    {
        using var folder = new TempFolder();
        foreach (var name in new[] { "a.mp3", "b.APE", "c.flac", "notes.txt", "cover.jpg" })
        {
            File.WriteAllText(folder.File(name), "");
        }

        var found = AudioScanner.FindFiles([folder.Path], includeSubfolders: false);

        Assert.Equal(["a.mp3", "b.APE", "c.flac"], found.Select(Path.GetFileName));
    }

    [Fact]
    public void Subfolders_are_optional()
    {
        using var folder = new TempFolder();
        File.WriteAllText(folder.File("top.mp3"), "");
        File.WriteAllText(folder.File("inner/deep.mp3"), "");

        Assert.Single(AudioScanner.FindFiles([folder.Path], includeSubfolders: false));
        Assert.Equal(2, AudioScanner.FindFiles([folder.Path], includeSubfolders: true).Count);
    }

    [Fact]
    public async Task Scan_returns_files_in_order_and_survives_a_bad_one()
    {
        using var folder = new TempFolder();
        for (var i = 0; i < 40; i++) folder.CopyFixture("tone.mp3", $"{i:00}.mp3");
        File.WriteAllText(folder.File("20.mp3"), "not audio");

        var batches = new List<ScanBatch>();
        await foreach (var batch in AudioScanner.ScanAsync([folder.Path], false, TestContext.Current.CancellationToken))
        {
            batches.Add(batch);
        }

        var files = batches.SelectMany(batch => batch.Files).ToList();
        Assert.Equal(40, batches[0].Total);
        Assert.Equal(40, batches[^1].Completed);
        Assert.Equal(Enumerable.Range(0, 40).Select(i => $"{i:00}.mp3"), files.Select(file => file.FileName));
        Assert.Equal("20.mp3", Assert.Single(files, file => file.Error is not null).FileName);
    }

    [Fact]
    public async Task Scan_stops_when_cancelled()
    {
        using var folder = new TempFolder();
        for (var i = 0; i < 40; i++) folder.CopyFixture("tone.mp3", $"{i:00}.mp3");
        using var cancellation = new CancellationTokenSource();
        var read = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var batch in AudioScanner.ScanAsync([folder.Path], false, cancellation.Token))
            {
                read += batch.Files.Count;
                if (read > 0) await cancellation.CancelAsync();
            }
        });

        Assert.InRange(read, 1, 39);
    }
}
