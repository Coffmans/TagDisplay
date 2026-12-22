using CommunityToolkit.Mvvm.ComponentModel;
using TagDisplay.Core;

namespace TagDisplay.ViewModels;

/// <summary>One text box of the editor.</summary>
public abstract partial class EditField(string label, string original) : ObservableObject
{
    private readonly string _original = original;

    public string Label { get; } = label;
    public string Hint { get; protected init; } = "";
    public bool IsShort { get; protected init; }
    public bool IsMultiline { get; protected init; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Problem), nameof(HasProblem), nameof(IsChanged))]
    public partial string? Value { get; set; } = original;

    // Text boxes set an emptied value to null.
    public string NewValue => Value?.Trim() ?? "";
    public bool IsChanged => NewValue.ReplaceLineEndings("\n") != _original.ReplaceLineEndings("\n");

    // A value that was already in the file is not the user's mistake.
    public string? Problem => IsChanged ? Validate(NewValue) : null;
    public bool HasProblem => Problem is not null;

    protected abstract string? Validate(string value);
}

public sealed class TagEditField : EditField
{
    public TagEditField(EditableTag tag, string original) : base(TagEdits.NameOf(tag), original)
    {
        Tag = tag;
        IsShort = TagEdits.IsNumber(tag);
        IsMultiline = tag == EditableTag.Comment;
        if (tag is EditableTag.Artist or EditableTag.AlbumArtist or EditableTag.Composer or EditableTag.Genre)
        {
            Hint = "Separate several with ;";
        }
    }

    public EditableTag Tag { get; }

    protected override string? Validate(string value) => TagEdits.Validate(Tag, value);
}

/// <summary>A Cart or BWF field.</summary>
public sealed class WaveEditField : EditField
{
    private readonly WaveFieldInfo _info;

    public WaveEditField(WaveFieldInfo info, string original) : base(info.Label, original)
    {
        _info = info;
        IsShort = info.Kind is not (WaveFieldKind.Text or WaveFieldKind.LongText);
        IsMultiline = info.Kind == WaveFieldKind.LongText || info.Field == WaveField.Description;
        Hint = info.Kind switch
        {
            WaveFieldKind.Date => "yyyy-mm-dd",
            WaveFieldKind.Time => "hh:mm:ss",
            WaveFieldKind.Position => "hh:mm:ss.000",
            WaveFieldKind.Timer => "Name and time",
            _ => "",
        };
    }

    public WaveField Field => _info.Field;
    public bool IsCart => _info.IsCart;

    protected override string? Validate(string value) => _info.Validate(value);
}
