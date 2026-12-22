using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using TagDisplay.ViewModels;

namespace TagDisplay.Views;

public partial class DetailWindow : Window
{
    public DetailWindow() => InitializeComponent();

    private DetailWindowViewModel ViewModel => (DetailWindowViewModel)DataContext!;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape) Close();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!ViewModel.TryClose()) e.Cancel = true;
        base.OnClosing(e);
    }

    private async void OnChooseCover(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a cover image",
            FileTypeFilter = [new FilePickerFileType("Images") { Patterns = ["*.jpg", "*.jpeg", "*.png"] }],
        });
        if (files.Count == 0) return;

        await using var stream = await files[0].OpenReadAsync();
        using var image = new MemoryStream();
        await stream.CopyToAsync(image);
        ViewModel.ReplaceCover(image.ToArray());
    }
}
