using Avalonia.Media.Imaging;
using TagDisplay.Core;

namespace TagDisplay.ViewModels;

public sealed record ArtworkItem(Bitmap? Image, string Type, string Description, string Facts);

public sealed class DetailWindowViewModel
{
    private const int ArtworkWidth = 640;

    private DetailWindowViewModel(AudioFileDetails details, IReadOnlyList<ArtworkItem> artwork)
    {
        Details = details;
        Artwork = artwork;
    }

    public AudioFileDetails Details { get; }
    public IReadOnlyList<ArtworkItem> Artwork { get; }

    public string Heading => Details.Summary.Title.Length > 0 ? Details.Summary.Title : Details.Summary.FileName;
    public string Subheading => string.Join("  •  ",
        new[] { Details.Summary.Artist, Details.Summary.Album }.Where(text => text.Length > 0));
    public string WindowTitle => $"{Details.Summary.FileName} - TagDisplay";
    public string? Error => Details.Summary.Error;
    public bool HasError => Error is not null;
    public Bitmap? Cover => (Artwork.FirstOrDefault(item => item.Type == "Front cover") ?? Artwork.FirstOrDefault())?.Image;

    public bool HasTags => Details.Tags.Count > 0;
    public bool HasArtwork => Artwork.Count > 0;
    public bool HasCart => Details.CartFields.Count > 0;
    public bool HasBroadcastWave => Details.BroadcastWaveFields.Count > 0;
    public bool HasOtherTags => Details.OtherTags.Count > 0;

    public static Task<DetailWindowViewModel> LoadAsync(string path) => Task.Run(() =>
    {
        var details = AudioFileReader.ReadDetails(path);
        var artwork = details.Artwork
            .Select(picture => new ArtworkItem(
                ArtworkLoader.Decode(picture.Data, ArtworkWidth),
                picture.Type,
                picture.Description,
                $"{picture.MimeType}, {DisplayFormat.FileSize(picture.Data.Length)}"))
            .ToList();
        return new DetailWindowViewModel(details, artwork);
    });
}
