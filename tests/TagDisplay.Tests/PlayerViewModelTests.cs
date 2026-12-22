using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TagDisplay.Core;
using TagDisplay.Playback;
using TagDisplay.ViewModels;

namespace TagDisplay.Tests;

public class PlayerViewModelTests
{
    private readonly FakeAudioPlayer _engine = new();

    [AvaloniaFact]
    public async Task Same_file_pauses_and_resumes_and_another_file_replaces_it()
    {
        var player = new PlayerViewModel(_engine);
        var (first, second) = (Row("a.mp3"), Row("b.mp3"));

        await Do(player.PlayOrPauseAsync(first));
        Assert.True(player.IsPlaying);
        await Do(player.PlayOrPauseAsync(first));
        Assert.False(player.IsPlaying);
        await Do(player.PlayOrPauseAsync(first));
        await Do(player.PlayOrPauseAsync(second));

        Assert.Equal(["play a.mp3 0", "pause", "resume", "play b.mp3 0"], _engine.Calls);
        Assert.Equal("b.mp3", player.Title);
    }

    [AvaloniaFact]
    public async Task Dragging_the_slider_seeks_once_and_ignores_playback_meanwhile()
    {
        var player = new PlayerViewModel(_engine);
        await Do(player.PlayOrPauseAsync(Row("a.mp3")));

        player.PositionSeconds = 10;
        player.PositionSeconds = 20;
        player.PositionSeconds = 30;
        _engine.MoveTo(1);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(30, player.PositionSeconds);

        await Task.Delay(400, TestContext.Current.CancellationToken);
        Assert.Equal(["play a.mp3 0", "seek 30"], _engine.Calls);

        _engine.MoveTo(31);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(31, player.PositionSeconds);
        Assert.Equal(2, _engine.Calls.Count);
    }

    [AvaloniaFact]
    public async Task Stopping_returns_to_the_start_and_the_slider_then_picks_the_starting_point()
    {
        var player = new PlayerViewModel(_engine);
        await Do(player.PlayOrPauseAsync(Row("a.mp3")));
        _engine.MoveTo(15);
        Dispatcher.UIThread.RunJobs();

        await Do(player.StopCommand.ExecuteAsync(null));
        Assert.Equal(0, player.PositionSeconds);
        Assert.False(player.StopCommand.CanExecute(null));

        player.PositionSeconds = 40;
        await Do(player.TogglePlayCommand.ExecuteAsync(null));
        Assert.Equal("play a.mp3 40", _engine.Calls[^1]);
    }

    [AvaloniaFact]
    public async Task Problems_are_shown_and_cleared_by_the_next_file()
    {
        var player = new PlayerViewModel(_engine);
        await Do(player.PlayOrPauseAsync(Row("a.mp3")));
        _engine.Fail();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Could not play a.mp3", player.Error);
        Assert.False(player.IsPlaying);

        await Do(player.PlayOrPauseAsync(Row("b.mp3")));
        Assert.Null(player.Error);
    }

    [AvaloniaFact]
    public async Task A_missing_audio_engine_is_reported()
    {
        var player = new PlayerViewModel(new FakeAudioPlayer { IsUnavailable = true });

        await Do(player.PlayOrPauseAsync(Row("a.mp3")));

        Assert.Equal("No engine", player.Error);
        Assert.Equal(PlaybackState.Stopped, player.State);
    }

    private static async Task Do(Task action)
    {
        await action;
        Dispatcher.UIThread.RunJobs();
    }

    private static AudioFileRow Row(string name) =>
        new(new AudioFileSummary { Path = name, Duration = TimeSpan.FromMinutes(3) });
}
