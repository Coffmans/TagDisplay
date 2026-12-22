using TagDisplay.Playback;

namespace TagDisplay.Tests;

/// <summary>Records what it was asked to do and reports the state changes a real player would.</summary>
internal sealed class FakeAudioPlayer : IAudioPlayer
{
    public event Action<PlaybackState>? StateChanged;
    public event Action<TimeSpan>? PositionChanged;
    public event Action? Failed;

    public List<string> Calls { get; } = [];
    public bool IsUnavailable { get; init; }

    public Task PlayAsync(string path, TimeSpan start = default)
    {
        if (IsUnavailable) throw new PlaybackUnavailableException("No engine", new DllNotFoundException());
        return Record($"play {Path.GetFileName(path)} {start.TotalSeconds:0.#}", PlaybackState.Playing);
    }

    public Task PauseAsync() => Record("pause", PlaybackState.Paused);
    public Task ResumeAsync() => Record("resume", PlaybackState.Playing);
    public Task StopAsync() => Record("stop", PlaybackState.Stopped);
    public Task SeekAsync(TimeSpan position) => Record($"seek {position.TotalSeconds:0.#}");
    public Task SetVolumeAsync(int volume) => Record($"volume {volume}");
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public void MoveTo(double seconds) => PositionChanged?.Invoke(TimeSpan.FromSeconds(seconds));
    public void Fail() => Failed?.Invoke();

    private Task Record(string call, PlaybackState? state = null)
    {
        Calls.Add(call);
        if (state is { } value) StateChanged?.Invoke(value);
        return Task.CompletedTask;
    }
}
