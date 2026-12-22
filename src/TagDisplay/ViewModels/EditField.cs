using CommunityToolkit.Mvvm.ComponentModel;
using TagDisplay.Core;

namespace TagDisplay.ViewModels;

/// <summary>One text box of the tag editor.</summary>
public sealed partial class EditField(EditableTag tag, string label, string original) : ObservableObject
{
    private readonly string _original = original;

    public EditableTag Tag { get; } = tag;
    public string Label { get; } = label;
    public bool IsNumber { get; } = TagEdits.IsNumber(tag);
    public bool IsMultiline => Tag == EditableTag.Comment;

    public string Hint => Tag is EditableTag.Artist or EditableTag.AlbumArtist or EditableTag.Composer or EditableTag.Genre
        ? "Separate several with ;"
        : "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Problem), nameof(HasProblem), nameof(IsChanged))]
    public partial string? Value { get; set; } = original;

    // Text boxes set an emptied value to null.
    public string NewValue => Value?.Trim() ?? "";
    public bool IsChanged => NewValue != _original;

    // A value that was already in the file is not the user's mistake.
    public string? Problem => IsChanged ? TagEdits.Validate(Tag, NewValue) : null;
    public bool HasProblem => Problem is not null;
}
