using System.Collections.ObjectModel;
using Avalonia.Collections;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TagDisplay.Core;
using TagDisplay.Playback;

namespace TagDisplay.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    private const int CoverWidth = 560;

    private readonly ObservableCollection<AudioFileRow> _rows = [];
    private IReadOnlyList<string> _openPaths = [];
    private CancellationTokenSource? _scan;

    public MainWindowViewModel(IAudioPlayer player)
    {
        Player = new PlayerViewModel(player);
        Files = new DataGridCollectionView(_rows) { Filter = IsVisible };
    }

    /// <summary>The rows after sorting and filtering.</summary>
    public DataGridCollectionView Files { get; }

    public PlayerViewModel Player { get; }

    [ObservableProperty]
    public partial string Location { get; set; } = "";

    [ObservableProperty]
    public partial bool IncludeSubfolders { get; set; }

    [ObservableProperty]
    public partial string FilterText { get; set; } = "";

    [ObservableProperty]
    public partial string Status { get; set; } = "Open a folder or drop audio files here";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelScanCommand))]
    public partial bool IsScanning { get; set; }

    [ObservableProperty]
    public partial double ScanProgress { get; set; }

    [ObservableProperty]
    public partial bool HasFiles { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyCanExecuteChangedFor(nameof(PlaySelectedCommand))]
    public partial AudioFileRow? SelectedFile { get; set; }

    [ObservableProperty]
    public partial Bitmap? SelectedCover { get; set; }

    public bool HasSelection => SelectedFile is not null;

    /// <summary>Replaces the list with the audio files found in the given files and folders.</summary>
    public async Task OpenAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;

        _scan?.Cancel();
        var scan = new CancellationTokenSource();
        _scan = scan;

        _openPaths = paths;
        Location = paths.Count == 1 ? paths[0] : $"{paths.Count} items";
        SelectedFile = null;
        _rows.Clear();
        HasFiles = false;
        ScanProgress = 0;
        IsScanning = true;
        Status = "Looking for audio files…";

        try
        {
            await foreach (var batch in AudioScanner.ScanAsync(paths, IncludeSubfolders, scan.Token))
            {
                // A newer scan owns the list now.
                if (_scan != scan) return;

                foreach (var file in batch.Files) _rows.Add(new AudioFileRow(file));
                HasFiles = _rows.Count > 0;
                ScanProgress = batch.Total == 0 ? 1 : (double)batch.Completed / batch.Total;
                Status = $"Reading {batch.Completed} of {batch.Total}";
            }

            if (_scan != scan) return;
            Status = DescribeResult();
            if (_rows.Count == 1) SelectedFile = _rows[0];
        }
        catch (OperationCanceledException)
        {
            if (_scan == scan) Status = $"Stopped. {DescribeResult()}";
        }
        catch (Exception exception)
        {
            if (_scan == scan) Status = $"Could not open {Location}: {exception.Message}";
        }
        finally
        {
            if (_scan == scan)
            {
                _scan = null;
                IsScanning = false;
            }

            scan.Dispose();
        }
    }

    [RelayCommand(CanExecute = nameof(IsScanning))]
    private void CancelScan() => _scan?.Cancel();

    private bool CanPlaySelected => SelectedFile is { Summary.Error: null };

    [RelayCommand(CanExecute = nameof(CanPlaySelected))]
    private Task PlaySelectedAsync() => Player.PlayOrPauseAsync(SelectedFile!);

    /// <summary>Reads everything about a file, ready to be shown and edited in the detail window.</summary>
    public Task<DetailWindowViewModel> LoadDetailsAsync(AudioFileRow file) =>
        DetailWindowViewModel.LoadAsync(file.Summary.Path, (original, edits) => SaveAsync(file, original, edits));

    private async Task<AudioFileDetails> SaveAsync(AudioFileRow file, AudioFileDetails original, TagEdits edits)
    {
        var saved = await Player.WithFileClosedAsync(file, async () =>
        {
            var saved = await Task.Run(() => TagWriter.Save(original, edits));
            file.Update(saved.Summary);
            return saved;
        });
        Player.Refresh();
        if (SelectedFile == file) OnSelectedFileChanged(file);
        return saved;
    }

    private string DescribeResult()
    {
        if (_rows.Count == 0) return "No audio files found";

        var unreadable = _rows.Count(row => row.Summary.Error is not null);
        var text = _rows.Count == 1 ? "1 file" : $"{_rows.Count} files";
        return unreadable == 0 ? text : $"{text}, {unreadable} unreadable";
    }

    private bool IsVisible(object item) =>
        FilterText.Trim() is not { Length: > 0 } filter || ((AudioFileRow)item).Matches(filter);

    partial void OnFilterTextChanged(string value) => Files.Refresh();

    partial void OnIncludeSubfoldersChanged(bool value)
    {
        if (_openPaths.Any(Directory.Exists)) _ = OpenAsync(_openPaths);
    }

    partial void OnSelectedFileChanged(AudioFileRow? value)
    {
        SelectedCover = null;
        if (value is { Summary.Error: null }) _ = LoadCoverAsync(value);
    }

    private async Task LoadCoverAsync(AudioFileRow row)
    {
        // Holding an arrow key should not read every file passed on the way.
        await Task.Delay(80);
        if (SelectedFile != row) return;

        var cover = await ArtworkLoader.LoadCoverAsync(row.Summary.Path, CoverWidth);
        if (SelectedFile == row) SelectedCover = cover;
    }
}
