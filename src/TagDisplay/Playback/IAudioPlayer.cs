namespace TagDisplay.Playback;

public enum PlaybackState
{
    Stopped,
    Playing,
    Paused,
}

/// <summary>Plays one file at a time. Events may be raised on any thread.</summary>
public interface IAudioPlayer : IAsyncDisposable
{
    event Action<PlaybackState>? StateChanged;
    event Action<TimeSpan>? PositionChanged;

    /// <summary>The current file could not be played, or stopped playing because of an error.</summary>
    event Action? Failed;

    /// <summary>Starts a file from the beginning, or from <paramref name="start"/>, replacing the current one.</summary>
    /// <exception cref="PlaybackUnavailableException">There is no working audio engine on this computer.</exception>
    Task PlayAsync(string path, TimeSpan start = default);

    Task PauseAsync();
    Task ResumeAsync();
    Task SeekAsync(TimeSpan position);

    /// <param name="volume">0 to 100.</param>
    Task SetVolumeAsync(int volume);

    /// <summary>Stops playback. The file is closed once the returned task completes.</summary>
    Task StopAsync();
}

public sealed class PlaybackUnavailableException(string message, Exception innerException)
    : Exception(message, innerException);
