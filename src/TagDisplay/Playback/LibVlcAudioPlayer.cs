using System.Globalization;
using LibVLCSharp.Shared;

namespace TagDisplay.Playback;

/// <summary>Plays audio with LibVLC, which is loaded the first time something is played.</summary>
/// <remarks>
/// LibVLC can deadlock when it is called from its own event handlers, and stopping can block. Every call
/// therefore runs on a worker thread, one at a time, and handlers only pass the event on.
/// </remarks>
public sealed class LibVlcAudioPlayer(params string[] extraOptions) : IAudioPlayer
{
    private readonly SemaphoreSlim _gate = new(1);
    private LibVLC? _libVlc;
    private MediaPlayer? _player;
    private int _volume = 100;
    private bool _disposed;

    public event Action<PlaybackState>? StateChanged;
    public event Action<TimeSpan>? PositionChanged;
    public event Action? Failed;

    public Task PlayAsync(string path, TimeSpan start = default) => RunAsync(() =>
    {
        var player = _player ??= CreatePlayer();
        if (player.State is not (VLCState.NothingSpecial or VLCState.Stopped)) player.Stop();

        using var media = new Media(_libVlc!, path, FromType.FromPath);
        if (start > TimeSpan.Zero)
        {
            media.AddOption(string.Create(CultureInfo.InvariantCulture, $":start-time={start.TotalSeconds:0.###}"));
        }

        if (!player.Play(media)) Failed?.Invoke();
    });

    public Task PauseAsync() => RunAsync(() => _player?.SetPause(true));

    public Task ResumeAsync() => RunAsync(() => _player?.SetPause(false));

    public Task SeekAsync(TimeSpan position) => RunAsync(() =>
    {
        if (_player is { IsSeekable: true }) _player.Time = (long)position.TotalMilliseconds;
    });

    public Task SetVolumeAsync(int volume) => RunAsync(() =>
    {
        _volume = Math.Clamp(volume, 0, 100);
        _player?.Volume = _volume;
    });

    public Task StopAsync() => RunAsync(Stop);

    public async ValueTask DisposeAsync()
    {
        await RunAsync(() =>
        {
            _disposed = true;
            _player?.Stop();
            _player?.Dispose();
            _libVlc?.Dispose();
            _player = null;
            _libVlc = null;
        }).ConfigureAwait(false);
    }

    // Reported from here because VLC can raise its own event twice, the second time after another file has started.
    private void Stop()
    {
        _player?.Stop();
        StateChanged?.Invoke(PlaybackState.Stopped);
    }

    private MediaPlayer CreatePlayer()
    {
        try
        {
            LibVLCSharp.Shared.Core.Initialize();

            // Without "no-video", VLC opens a window to show the album art.
            _libVlc = new LibVLC(["--no-video", "--no-metadata-network-access", "--no-lua", .. extraOptions]);
        }
        catch (Exception exception) when (exception is VLCException or DllNotFoundException)
        {
            throw new PlaybackUnavailableException(
                OperatingSystem.IsWindows()
                    ? "Playback is unavailable because its audio files are missing. Try reinstalling TagDisplay."
                    : "Playback needs VLC. Install it, then restart TagDisplay.",
                exception);
        }

        var player = new MediaPlayer(_libVlc);
        player.Playing += (_, _) =>
        {
            StateChanged?.Invoke(PlaybackState.Playing);

            // VLC ignores the volume until its audio output exists.
            _ = SetVolumeAsync(_volume);
        };
        player.Paused += (_, _) => StateChanged?.Invoke(PlaybackState.Paused);
        player.TimeChanged += (_, e) => PositionChanged?.Invoke(TimeSpan.FromMilliseconds(e.Time));

        // After the end or an error, VLC keeps the file open until it is told to stop.
        player.EndReached += (_, _) => _ = StopIfFinishedAsync();
        player.EncounteredError += (_, _) =>
        {
            Failed?.Invoke();
            _ = StopIfFinishedAsync();
        };
        return player;
    }

    private Task StopIfFinishedAsync() => RunAsync(() =>
    {
        // Another file may have started since the event was raised.
        if (_player?.State is VLCState.Ended or VLCState.Error) Stop();
    });

    private async Task RunAsync(Action action)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!_disposed) await Task.Run(action).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }
}
