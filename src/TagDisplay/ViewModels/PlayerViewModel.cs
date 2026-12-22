using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TagDisplay.Core;
using TagDisplay.Playback;

namespace TagDisplay.ViewModels;

/// <summary>The bar at the bottom of the main window.</summary>
public sealed partial class PlayerViewModel : ObservableObject
{
    private static readonly TimeSpan SeekDelay = TimeSpan.FromMilliseconds(120);

    private readonly IAudioPlayer _player;
    private bool _updatingPosition;
    private int _pendingSeek;
    private bool _isSeeking;

    public PlayerViewModel(IAudioPlayer player)
    {
        _player = player;
        _player.StateChanged += state => Dispatcher.UIThread.Post(() => OnPlayerStateChanged(state));
        _player.PositionChanged += position => Dispatcher.UIThread.Post(() => OnPlayerMoved(position));
        _player.Failed += () => Dispatcher.UIThread.Post(OnFailed);
    }

    /// <summary>The file in the player, which may differ from the one selected in the list.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFile), nameof(Title), nameof(Artist), nameof(DurationText), nameof(DurationSeconds))]
    [NotifyCanExecuteChangedFor(nameof(TogglePlayCommand), nameof(StopCommand))]
    public partial AudioFileRow? File { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPlaying))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    public partial PlaybackState State { get; set; }

    /// <summary>Moves with playback. Setting it from the slider seeks.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PositionText))]
    public partial double PositionSeconds { get; set; }

    [ObservableProperty]
    public partial double Volume { get; set; } = 100;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; set; }

    public bool HasFile => File is not null;
    public bool HasError => Error is not null;
    public bool IsPlaying => State == PlaybackState.Playing;
    public string Title => File?.Heading ?? "";
    public string Artist => File?.Artist ?? "";
    public double DurationSeconds => File?.Duration.TotalSeconds ?? 0;
    public string DurationText => File?.DurationText ?? "";
    public string PositionText => DisplayFormat.Duration(TimeSpan.FromSeconds(PositionSeconds));

    /// <summary>Pauses or resumes the file if it is already in the player, otherwise starts it.</summary>
    public Task PlayOrPauseAsync(AudioFileRow file) => file == File ? TogglePlayAsync() : PlayAsync(file);

    /// <summary>
    /// Runs an action that needs the file closed. If the file was playing, it then carries on from the same place.
    /// </summary>
    public async Task<T> WithFileClosedAsync<T>(AudioFileRow file, Func<Task<T>> action)
    {
        if (file != File || State == PlaybackState.Stopped) return await action();

        var (wasPlaying, position) = (IsPlaying, PositionSeconds);
        await _player.StopAsync();
        try
        {
            return await action();
        }
        finally
        {
            MoveTo(TimeSpan.FromSeconds(position));
            if (wasPlaying) await PlayAsync(file);
        }
    }

    /// <summary>Shows the current title and artist after they were edited.</summary>
    public void Refresh() => OnPropertyChanged(string.Empty);

    [RelayCommand(CanExecute = nameof(HasFile))]
    private Task TogglePlayAsync() => State switch
    {
        PlaybackState.Playing => _player.PauseAsync(),
        PlaybackState.Paused => _player.ResumeAsync(),
        _ => PlayAsync(File!),
    };

    private bool CanStop => HasFile && State != PlaybackState.Stopped;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private Task StopAsync() => _player.StopAsync();

    private async Task PlayAsync(AudioFileRow file)
    {
        if (file.Summary.Error is not null) return;

        // Dragging the slider while stopped chooses where to start.
        var start = file == File ? TimeSpan.FromSeconds(PositionSeconds) : TimeSpan.Zero;
        Error = null;
        File = file;
        CancelSeek();
        MoveTo(start);
        try
        {
            await _player.PlayAsync(file.Summary.Path, start);
        }
        catch (PlaybackUnavailableException exception)
        {
            Error = exception.Message;
        }
    }

    private void OnPlayerStateChanged(PlaybackState state)
    {
        State = state;
        if (state != PlaybackState.Stopped) return;
        CancelSeek();
        MoveTo(TimeSpan.Zero);
    }

    private void OnFailed()
    {
        State = PlaybackState.Stopped;
        Error = File is null ? "Playback failed" : $"Could not play {File.FileName}";
    }

    private void OnPlayerMoved(TimeSpan position)
    {
        // Late reports must not pull the slider back while it is being dragged or after stopping.
        if (!_isSeeking && State != PlaybackState.Stopped) MoveTo(position);
    }

    private void MoveTo(TimeSpan position)
    {
        _updatingPosition = true;
        PositionSeconds = Math.Clamp(position.TotalSeconds, 0, DurationSeconds);
        _updatingPosition = false;
    }

    partial void OnPositionSecondsChanged(double value)
    {
        if (!_updatingPosition && State != PlaybackState.Stopped) _ = SeekSoonAsync(value);
    }

    // Seeks once the slider rests, not for every pixel of a drag.
    private async Task SeekSoonAsync(double seconds)
    {
        var seek = ++_pendingSeek;
        _isSeeking = true;
        await Task.Delay(SeekDelay);
        if (seek != _pendingSeek) return;

        await _player.SeekAsync(TimeSpan.FromSeconds(seconds));
        if (seek == _pendingSeek) _isSeeking = false;
    }

    private void CancelSeek()
    {
        _pendingSeek++;
        _isSeeking = false;
    }

    partial void OnVolumeChanged(double value) => _ = _player.SetVolumeAsync((int)Math.Round(value));
}
