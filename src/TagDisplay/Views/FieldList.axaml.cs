using Avalonia;
using Avalonia.Controls;
using TagDisplay.Core;

namespace TagDisplay.Views;

/// <summary>A scrolling list of name and value pairs whose text can be selected and copied.</summary>
public partial class FieldList : UserControl
{
    public static readonly StyledProperty<IReadOnlyList<TagField>?> FieldsProperty =
        AvaloniaProperty.Register<FieldList, IReadOnlyList<TagField>?>(nameof(Fields));

    public FieldList() => InitializeComponent();

    public IReadOnlyList<TagField>? Fields
    {
        get => GetValue(FieldsProperty);
        set => SetValue(FieldsProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FieldsProperty) Items.ItemsSource = Fields;
    }
}
