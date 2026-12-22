using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using TagDisplay.Core;
using TagDisplay.ViewModels;

namespace TagDisplay.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DragDrop.AddDragOverHandler(this, OnDragOver);
        DragDrop.AddDropHandler(this, OnDrop);

        // The grid uses Enter to move down a row, so this has to see the key first.
        FileGrid.AddHandler(KeyDownEvent, OnGridKeyDown, RoutingStrategies.Tunnel);
    }

    private MainWindowViewModel ViewModel => (MainWindowViewModel)DataContext!;

    private async void OnOpenFolder(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Open a folder of audio files",
        });
        await OpenAsync(folders);
    }

    private async void OnOpenFiles(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open audio files",
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("Audio files") { Patterns = AudioScanner.FilePatterns }],
        });
        await OpenAsync(files);
    }

    private static void OnDragOver(object? sender, DragEventArgs e) =>
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;

    private async void OnDrop(object? sender, DragEventArgs e) => await OpenAsync(e.DataTransfer.TryGetFiles() ?? []);

    private Task OpenAsync(IEnumerable<IStorageItem> items) =>
        ViewModel.OpenAsync(items.Select(item => item.TryGetLocalPath()).OfType<string>().ToList());

    private async void OnGridDoubleTapped(object? sender, TappedEventArgs e)
    {
        // Ignore double-clicks on column headers and empty space.
        if ((e.Source as Control)?.FindAncestorOfType<DataGridRow>(includeSelf: true) is not null)
        {
            await ShowDetailsAsync();
        }
    }

    private async void OnGridKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await ShowDetailsAsync();
        }
        else if (e.Key == Key.Space)
        {
            e.Handled = true;
            if (ViewModel.PlaySelectedCommand.CanExecute(null)) ViewModel.PlaySelectedCommand.Execute(null);
        }
    }

    private async void OnViewDetails(object? sender, RoutedEventArgs e) => await ShowDetailsAsync();

    private async Task ShowDetailsAsync()
    {
        if (ViewModel.SelectedFile is not { } file) return;
        var details = await DetailWindowViewModel.LoadAsync(file.Summary.Path);
        await new DetailWindow { DataContext = details }.ShowDialog(this);
    }
}
