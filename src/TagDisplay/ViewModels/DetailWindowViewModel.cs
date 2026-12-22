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
    public Bitmap? Cover => (Artwork.FirstOrDefault(item => item.Type == "Front cover")
        ?? (Artwork.Count > 0 ? Artwork[0] : null))?.Image;

    public bool HasNoTags => Details.Tags.Count == 0;
    public bool HasCart => Details.CartFields.Count > 0;
    public bool HasBroadcastWave => Details.BroadcastWaveFields.Count > 0;
    public bool HasCartOrBroadcastWave => HasCart || HasBroadcastWave;
    public bool HasNoCart => !HasCart && !IsEditing;
    public bool HasNoBroadcastWave => !HasBroadcastWave && !IsEditing;
    public bool CanEditWave => Details.EditableWave.Count > 0;
    public bool ShowsCart => HasCart || CanEditWave;
    public bool ShowsBroadcastWave => HasBroadcastWave || CanEditWave;
    public bool IsEditingWave => IsEditing && CanEditWave;
    public bool ShowsWaveNote => IsEditing && HasCartOrBroadcastWave;
    public bool HasOtherTags => Details.OtherTags.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoArtwork), nameof(CanStartEditing), nameof(HasNoCart),
        nameof(HasNoBroadcastWave), nameof(IsEditingWave), nameof(ShowsWaveNote))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial bool IsEditing { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(CancelCommand))]
    public partial bool IsSaving { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<TagEditField> Fields { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<WaveEditField> CartFields { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<WaveEditField> BroadcastWaveFields { get; private set; } = [];

    /// <summary>The cover as it will be after saving.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEditedCover))]
    public partial Bitmap? EditedCover { get; private set; }

    /// <summary>Why the last attempt to save, choose a cover or close the window did not succeed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status))]
    public partial string? Message { get; private set; }

    /// <summary>The message, or else which field keeps the edits from being saved. It may be on another tab.</summary>
    public string? Status
    {
        get
        {
            if (Message is not null || AllFields.FirstOrDefault(item => item.HasProblem) is not { } wrong) return Message;
            var tab = wrong switch
            {
                WaveEditField { IsCart: true } => "Cart",
                WaveEditField => "BWF",
                _ => "Tags"
            };
            return $"Check {wrong.Label} on the {tab} tab.";
        }
    }

    private IEnumerable<EditField> AllFields => [.. Fields, .. CartFields, .. BroadcastWaveFields];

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
        var waveFields = Details.EditableWave
            .Select(value => new WaveEditField(WaveFieldInfo.Of(value.Key), value.Value))
            .ToList();
        CartFields = [.. waveFields.Where(item => item.IsCart)];
        BroadcastWaveFields = [.. waveFields.Where(item => !item.IsCart)];
        foreach (var item in AllFields)
        {
            item.PropertyChanged += (_, _) =>
            {
                SaveCommand.NotifyCanExecuteChanged();
                OnPropertyChanged(nameof(Status));
            };
        }

        _coverEdit = null;
        EditedCover = Cover;
        Message = null;
        IsEditing = true;
    }

    private bool CanSave => HasUnsavedChanges && !IsSaving && !AllFields.Any(item => item.HasProblem);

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

    /// <summary>Playout systems show the Cart title and artist, which are separate from the normal tags.</summary>
    [RelayCommand]
    private void CopyTagsToCart()
    {
        Copy(EditableTag.Title, WaveField.CartTitle);
        Copy(EditableTag.Artist, WaveField.CartArtist);

        void Copy(EditableTag from, WaveField to)
        {
            var value = Fields.Single(item => item.Tag == from).NewValue;
            if (value.Length > 0) CartFields.Single(item => item.Field == to).Value = value;
        }
    }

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
        WaveValues = CartFields.Concat(BroadcastWaveFields)
            .Where(field => field.IsChanged)
            .ToDictionary(field => field.Field, field => field.NewValue),
        Cover = _coverEdit,
    };

    private static List<ArtworkItem> DecodeArtwork(AudioFileDetails details) => [.. details.Artwork
        .Select(picture => new ArtworkItem(
            ArtworkLoader.Decode(picture.Data, ArtworkWidth),
            picture.Type,
            picture.Description,
            $"{picture.MimeType}, {DisplayFormat.FileSize(picture.Data.Length)}"))];

    private static List<TagEditField> CreateFields(IReadOnlyDictionary<EditableTag, string> values) =>
        [.. Enum.GetValues<EditableTag>().Select(tag => new TagEditField(tag, values.GetValueOrDefault(tag, "")))];
}
