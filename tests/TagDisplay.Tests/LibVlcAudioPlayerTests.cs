using System.Collections.Concurrent;
using System.Diagnostics;
using TagDisplay.Playback;

namespace TagDisplay.Tests;

/// <summary>Runs the real engine with a silent output. Skipped on computers without LibVLC.</summary>
public sealed class LibVlcAudioPlayerTests : IAsyncDisposable
{
    private readonly LibVlcAudioPlayer _player = new("--aout=adummy");
    private readonly ConcurrentQueue<PlaybackState> _states = new();
    private TimeSpan _position;
    private bool _failed;

    public LibVlcAudioPlayerTests()
    {
        _player.StateChanged += _states.Enqueue;
        _player.PositionChanged += position => _position = position;
        _player.Failed += () => _failed = true;
    }

    [Theory]
    [InlineData("tone.mp3")]
    [InlineData("tone.flac")]
    [InlineData("tone.ogg")]
    [InlineData("tone.m4a")]
    public async Task Plays_to_the_end_then_releases_the_file(string fixture)
    {
        using var folder = new TempFolder();
        var path = folder.CopyFixture(fixture, "Ünïcode #1 & 100%.audio");

        await PlayAsync(path);
        await WaitFor(() => _states.SequenceEqual([PlaybackState.Playing, PlaybackState.Stopped]));

        Assert.False(_failed);
        AssertNotInUse(path);
    }

    [Fact]
    public async Task Pauses_seeks_resumes_and_stops()
    {
        using var folder = new TempFolder();
        var path = folder.File("long.wav");
        WaveFileBuilder.Write(path, seconds: 60);

        await PlayAsync(path);
        await WaitFor(() => _position > TimeSpan.Zero);
        await _player.PauseAsync();
        await WaitFor(() => _states.LastOrDefault() == PlaybackState.Paused);
        await _player.SeekAsync(TimeSpan.FromSeconds(30));
        await _player.ResumeAsync();
        await WaitFor(() => _position > TimeSpan.FromSeconds(29));

        await _player.StopAsync();
        AssertNotInUse(path);
        await WaitFor(() => _states.LastOrDefault() == PlaybackState.Stopped);
    }

    [Fact]
    public async Task Starts_part_way_through()
    {
        using var folder = new TempFolder();
        var path = folder.File("long.wav");
        WaveFileBuilder.Write(path, seconds: 60);

        await PlayAsync(path, TimeSpan.FromSeconds(45));

        await WaitFor(() => _position > TimeSpan.FromSeconds(44));
    }

    [Fact]
    public async Task Missing_file_reports_failure()
    {
        await PlayAsync(Path.Combine(Path.GetTempPath(), "does-not-exist.mp3"));

        await WaitFor(() => _failed);
    }

    public ValueTask DisposeAsync() => _player.DisposeAsync();

    private async Task PlayAsync(string path, TimeSpan start = default)
    {
        try
        {
            await _player.PlayAsync(path, start);
        }
        catch (PlaybackUnavailableException) when (!OperatingSystem.IsWindows())
        {
            Assert.Skip("LibVLC is not installed");
        }
    }

    // Opening for exclusive access is what fails on Windows while a player still has the file.
    private static void AssertNotInUse(string path)
    {
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
        }

        if (!OperatingSystem.IsLinux()) return;
        var open = Directory.GetFiles("/proc/self/fd").Select(fd => new FileInfo(fd).LinkTarget);
        Assert.DoesNotContain(path, open);
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        var timer = Stopwatch.StartNew();
        while (!condition() && timer.Elapsed < TimeSpan.FromSeconds(10)) await Task.Delay(20);
        Assert.True(condition());
    }
}
