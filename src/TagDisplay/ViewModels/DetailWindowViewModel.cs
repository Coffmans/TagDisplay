using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TagDisplay.Core;

namespace TagDisplay.ViewModels;

public sealed record ArtworkItem(Bitmap? Image, string Type, string Description, string Facts);

/// <summary>Saves edits and returns the file as it is afterwards.</summary>
public delegate Task<AudioFileDetails> SaveTags(AudioFileDetails original, TagEdits edits);

public sealed partial class DetailWindowViewModel : ObservableObject
{
    private const int ArtworkWidth = 640;

    private readonly SaveTags _save;
    private CoverEdit? _coverEdit;

    private DetailWindowViewModel(AudioFileDetails details, IReadOnlyList<ArtworkItem> artwork, SaveTags save)
    {
        Details = details;
        Artwork = artwork;
        _save = save;
    }

    [ObservableProperty]
    public partial AudioFileDetails Details { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<ArtworkItem> Artwork { get; private set; }

    public string Heading => Details.Summary.Title.Length > 0 ? Details.Summary.Title : Details.Summary.FileName;
    public string Subheading => string.Join("  •  ",
        new[] { Details.Summary.Artist, Details.Summary.Album }.Where(text => text.Length > 0));
    public string WindowTitle => $"{Details.Summary.FileName} - TagDisplay";
    public string? Error => Details.Summary.Error;
    public bool HasError => Error is not null;
    public Bitmap? Cover => (Artwork.FirstOrDefault(item => item.Type == "Front cover") ?? Artwork.FirstOrDefault())?.Image;

    public bool HasNoTags => Details.Tags.Count == 0;
    public bool HasCart => Details.CartFields.Count > 0;
    public bool HasBroadcastWave => Details.BroadcastWaveFields.Count > 0;
    public bool HasCartOrBroadcastWave => HasCart || HasBroadcastWave;
    public bool HasOtherTags => Details.OtherTags.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoArtwork), nameof(CanStartEditing))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial bool IsEditing { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(CancelCommand))]
    public partial bool IsSaving { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<EditField> Fields { get; private set; } = [];

    /// <summary>The cover as it will be after saving.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEditedCover))]
    public partial Bitmap? EditedCover { get; private set; }

    /// <summary>Why the last attempt to save, choose a cover or close the window did not succeed.</summary>
    [ObservableProperty]
    public partial string? Message { get; private set; }

    public bool HasEditedCover => EditedCover is not null;
    public bool HasNoArtwork => Artwork.Count == 0 && !IsEditing;
    public bool CanStartEditing => !IsEditing && !HasError;
    public bool HasUnsavedChanges => IsEditing && !CollectEdits().IsEmpty;

    public static async Task<DetailWindowViewModel> LoadAsync(string path, SaveTags save)
    {
        var (details, artwork) = await Task.Run(() =>
        {
            var details = AudioFileReader.ReadDetails(path);
            return (details, DecodeArtwork(details));
        });
        return new DetailWindowViewModel(details, artwork, save);
    }

    [RelayCommand]
    private void Edit()
    {
        Fields = CreateFields(Details.Editable);
        foreach (var field in Fields)
        {
            field.PropertyChanged += (_, _) => SaveCommand.NotifyCanExecuteChanged();
        }

        _coverEdit = null;
        EditedCover = Cover;
        Message = null;
        IsEditing = true;
    }

    private bool CanSave => HasUnsavedChanges && !IsSaving && !Fields.Any(item => item.HasProblem);

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        IsSaving = true;
        Message = null;
        try
        {
            var saved = await _save(Details, CollectEdits());
            Artwork = await Task.Run(() => DecodeArtwork(saved));
            Details = saved;
            IsEditing = false;

            // Nearly every property of this class depends on the details.
            OnPropertyChanged(string.Empty);
        }
        catch (TagSaveException exception)
        {
            Message = exception.Message;
        }
        finally
        {
            IsSaving = false;
        }
    }

    private bool CanCancel => !IsSaving;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        IsEditing = false;
        Message = null;
    }

    public void ReplaceCover(byte[] image)
    {
        if (!CoverEdit.IsSupportedImage(image) || ArtworkLoader.Decode(image, ArtworkWidth) is not { } preview)
        {
            Message = "That file is not a JPEG or PNG image.";
            return;
        }

        SetCover(new CoverEdit(image), preview);
    }

    [RelayCommand]
    private void RemoveCover() => SetCover(Artwork.Count > 0 ? new CoverEdit(null) : null, null);

    /// <summary>Returns false, and says why, when closing the window would lose work.</summary>
    public bool TryClose()
    {
        if (IsSaving) return false;
        if (!HasUnsavedChanges) return true;
        Message = "You have unsaved changes. Save them, or choose Cancel to discard them.";
        return false;
    }

    private void SetCover(CoverEdit? edit, Bitmap? preview)
    {
        _coverEdit = edit;
        EditedCover = preview;
        Message = null;
        SaveCommand.NotifyCanExecuteChanged();
    }

    private TagEdits CollectEdits() => new()
    {
        Values = Fields.Where(field => field.IsChanged).ToDictionary(field => field.Tag, field => field.NewValue),
        Cover = _coverEdit,
    };

    private static List<ArtworkItem> DecodeArtwork(AudioFileDetails details) => details.Artwork
        .Select(picture => new ArtworkItem(
            ArtworkLoader.Decode(picture.Data, ArtworkWidth),
            picture.Type,
            picture.Description,
            $"{picture.MimeType}, {DisplayFormat.FileSize(picture.Data.Length)}"))
        .ToList();

    private static List<EditField> CreateFields(IReadOnlyDictionary<EditableTag, string> values) =>
        Enum.GetValues<EditableTag>()
            .Select(tag => new EditField(tag, TagEdits.NameOf(tag), values.GetValueOrDefault(tag, "")))
            .ToList();
}
