using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TagDisplay.Core;
using TagDisplay.ViewModels;
using TagDisplay.Views;

namespace TagDisplay.Tests;

/// <summary>The detail window's editor, together with the list and the player.</summary>
public sealed class TagEditingTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly FakeAudioPlayer _engine = new();
    private readonly MainWindowViewModel _main;

    public TagEditingTests() => _main = new MainWindowViewModel(_engine);

    [AvaloniaFact]
    public async Task Saving_updates_the_file_the_window_and_the_list()
    {
        var (row, details) = await OpenAsync();
        details.EditCommand.Execute(null);
        Assert.False(details.SaveCommand.CanExecute(null));

        Field(details, EditableTag.Title).Value = "Edited";
        details.ReplaceCover(TagWriterTests.Png);
        await details.SaveCommand.ExecuteAsync(null);

        Assert.Null(details.Message);
        Assert.False(details.IsEditing);
        Assert.Equal("Edited", details.Heading);
        Assert.Equal("Edited", row.Title);
        Assert.Equal("Edited", AudioFileReader.ReadSummary(row.Summary.Path).Title);
        Assert.Equal(TagWriterTests.Png, AudioFileReader.ReadCover(row.Summary.Path));
    }

    [AvaloniaFact]
    public async Task Playback_stops_for_the_save_and_then_continues()
    {
        var (row, details) = await OpenAsync();
        await _main.Player.PlayOrPauseAsync(row);
        Dispatcher.UIThread.RunJobs();
        _engine.MoveTo(0.5);
        Dispatcher.UIThread.RunJobs();

        details.EditCommand.Execute(null);
        Field(details, EditableTag.Title).Value = "Edited";
        await details.SaveCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["play tone.mp3 0", "stop", "play tone.mp3 0.5"], _engine.Calls);
        Assert.Equal("Edited", _main.Player.Title);
        Assert.True(_main.Player.IsPlaying);
    }

    [AvaloniaFact]
    public async Task Mistakes_are_explained_and_block_saving()
    {
        var (_, details) = await OpenAsync();
        details.EditCommand.Execute(null);
        var year = Field(details, EditableTag.Year);

        year.Value = "20x";
        Assert.NotNull(year.Problem);
        Assert.False(details.SaveCommand.CanExecute(null));

        year.Value = "1999";
        Assert.Null(year.Problem);
        Assert.True(details.SaveCommand.CanExecute(null));

        details.ReplaceCover([1, 2, 3]);
        Assert.NotNull(details.Message);
    }

    [AvaloniaFact]
    public async Task A_failed_save_keeps_what_was_typed()
    {
        var (row, details) = await OpenAsync();
        details.EditCommand.Execute(null);
        Field(details, EditableTag.Title).Value = "Edited";
        File.SetAttributes(row.Summary.Path, FileAttributes.ReadOnly);

        await details.SaveCommand.ExecuteAsync(null);
        File.SetAttributes(row.Summary.Path, FileAttributes.Normal);

        Assert.NotNull(details.Message);
        Assert.True(details.IsEditing);
        Assert.Equal("Edited", Field(details, EditableTag.Title).Value);
        Assert.Equal("Test Tone", row.Title);
    }

    [AvaloniaFact]
    public async Task Closing_with_unsaved_changes_needs_cancel_first()
    {
        var (_, details) = await OpenAsync();
        var window = new DetailWindow { DataContext = details };
        window.Show();
        details.EditCommand.Execute(null);
        Field(details, EditableTag.Title).Value = "Edited";

        window.Close();
        Assert.True(window.IsVisible);
        Assert.NotNull(details.Message);

        details.CancelCommand.Execute(null);
        window.Close();
        Assert.False(window.IsVisible);
    }

    [AvaloniaFact]
    public async Task Cart_data_can_be_added_to_a_wave_file_from_its_tags()
    {
        var path = _folder.File("new.wav");
        WaveFileBuilder.Write(path);
        await _main.OpenAsync([path]);
        var row = _main.SelectedFile!;
        var details = await _main.LoadDetailsAsync(row);
        Assert.True(details.ShowsCart);

        details.EditCommand.Execute(null);
        Field(details, EditableTag.Title).Value = "Morning ID";
        details.CopyTagsToCartCommand.Execute(null);
        details.CartFields.Single(field => field.Field == WaveField.CartCutNumber).Value = "10234";
        await details.SaveCommand.ExecuteAsync(null);

        Assert.Null(details.Message);
        Assert.True(row.Summary.HasCart);
        Assert.False(row.Summary.HasBroadcastWave);
        Assert.Contains(new TagField("Title", "Morning ID"), details.Details.CartFields);
        Assert.Contains(new TagField("Cut number", "10234"), details.Details.CartFields);
    }

    [AvaloniaFact]
    public async Task A_mistake_on_another_tab_is_named()
    {
        var path = _folder.File("cart.wav");
        WaveFileBuilder.Write(path, WaveFileBuilder.Cart("T", "A", "1"));
        await _main.OpenAsync([path]);
        var details = await _main.LoadDetailsAsync(_main.SelectedFile!);

        details.EditCommand.Execute(null);
        details.CartFields.Single(field => field.Field == WaveField.CartEndDate).Value = "31/12/2026";

        Assert.False(details.SaveCommand.CanExecute(null));
        Assert.Equal("Check End date on the Cart tab.", details.Status);
    }

    [AvaloniaFact]
    public async Task Other_formats_have_no_cart_or_bwf_tab()
    {
        var (_, details) = await OpenAsync();
        details.EditCommand.Execute(null);

        Assert.False(details.ShowsCart || details.ShowsBroadcastWave || details.IsEditingWave);
    }

    public void Dispose() => _folder.Dispose();

    private async Task<(AudioFileRow, DetailWindowViewModel)> OpenAsync()
    {
        await _main.OpenAsync([_folder.CopyFixture("tone.mp3")]);
        var row = _main.SelectedFile!;
        return (row, await _main.LoadDetailsAsync(row));
    }

    private static TagEditField Field(DetailWindowViewModel details, EditableTag tag) =>
        details.Fields.Single(field => field.Tag == tag);
}
