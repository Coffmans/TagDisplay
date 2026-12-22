using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using TagDisplay.Core;
using TagDisplay.Playback;

namespace TagDisplay.ViewModels;

/// <summary>One row of the main grid.</summary>
public sealed class AudioFileRow(AudioFileSummary summary) : ObservableObject, IPlayableFile
{
    private const int ThumbnailWidth = 80;

    private Bitmap? _thumbnail;
    private bool _thumbnailRequested;

    public AudioFileSummary Summary { get; private set; } = summary;

    public string Path => Summary.Path;
    public bool IsPlayable => Summary.Error is null;
    public string FileName => Summary.FileName;
    public string Title => Summary.Title;
    public string Artist => Summary.Artist;
    public string Album => Summary.Album;
    public string Format => Summary.Error is null ? Summary.Format : "Unreadable";
    public TimeSpan Duration => Summary.Duration;
    public int BitrateKbps => Summary.BitrateKbps;
    public double SampleRateHz => Summary.SampleRateHz;

    public string DurationText => Summary.Error is null ? DisplayFormat.Duration(Summary.Duration) : "";
    public string BitrateText => DisplayFormat.Bitrate(Summary.BitrateKbps, Summary.IsVariableBitrate);
    public string SampleRateText => DisplayFormat.SampleRate(Summary.SampleRateHz);

    public string Heading => Title.Length > 0 ? Title : FileName;

    public string QuickFacts => string.Join("  •  ", new[]
    {
        Summary.Format, BitrateText, SampleRateText, DisplayFormat.BitDepth(Summary.BitDepth),
    }.Where(text => text.Length > 0).Select(text => text.Replace(' ', '\u00A0'))); // Wrap between facts only.

    /// <summary>
    /// Loaded the first time it is read. The grid only binds rows that are on screen, so a folder of a
    /// thousand files does not load a thousand pictures.
    /// </summary>
    public Bitmap? Thumbnail
    {
        get
        {
            if (!_thumbnailRequested)
            {
                _thumbnailRequested = true;
                if (Summary.Error is null) _ = LoadThumbnailAsync();
            }

            return _thumbnail;
        }
    }

    /// <summary>Shows the file as it is after its tags were edited.</summary>
    public void Update(AudioFileSummary summary)
    {
        Summary = summary;
        _thumbnail = null;
        _thumbnailRequested = false;
        OnPropertyChanged(string.Empty);
    }

    public bool Matches(string filter) =>
        new[] { Title, Artist, Album, FileName, Format }
            .Any(text => text.Contains(filter, StringComparison.CurrentCultureIgnoreCase));

    private async Task LoadThumbnailAsync()
    {
        _thumbnail = await ArtworkLoader.LoadCoverAsync(Summary.Path, ThumbnailWidth);
        if (_thumbnail is not null) OnPropertyChanged(nameof(Thumbnail));
    }
}
