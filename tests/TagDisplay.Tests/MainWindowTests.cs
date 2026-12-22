using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TagDisplay.Tests;
using TagDisplay.ViewModels;
using TagDisplay.Views;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace TagDisplay.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public class MainWindowTests
{
    [AvaloniaFact]
    public async Task Opening_a_folder_fills_the_grid()
    {
        using var folder = SampleFolder();
        var (window, viewModel) = Show();

        await viewModel.OpenAsync([folder.Path]);

        Assert.Equal(5, viewModel.Files.Count);
        Assert.Equal("5 files, 1 unreadable", viewModel.Status);
        Assert.False(viewModel.IsScanning);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Filter_narrows_the_list()
    {
        using var folder = SampleFolder();
        var (window, viewModel) = Show();
        await viewModel.OpenAsync([folder.Path]);

        viewModel.FilterText = "sweeper";
        Assert.Equal("Sweeper", Assert.Single(viewModel.Files.Cast<AudioFileRow>()).Title);

        viewModel.FilterText = "";
        Assert.Equal(5, viewModel.Files.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Selecting_a_file_shows_its_cover()
    {
        using var folder = SampleFolder();
        var (window, viewModel) = Show();
        await viewModel.OpenAsync([folder.Path]);

        viewModel.SelectedFile = Row(viewModel, "tone.mp3");
        await WaitFor(() => viewModel.SelectedCover is not null);

        viewModel.SelectedFile = Row(viewModel, "cart.wav");
        Assert.Null(viewModel.SelectedCover);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Opening_a_single_file_selects_it()
    {
        var (window, viewModel) = Show();

        await viewModel.OpenAsync([TempFolder.Fixture("tone.flac")]);

        Assert.Equal("Test Tone", viewModel.SelectedFile?.Title);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Only_visible_rows_load_thumbnails()
    {
        using var folder = new TempFolder();
        for (var i = 0; i < 200; i++) folder.CopyFixture("tone.mp3", $"{i:000}.mp3");
        var (window, viewModel) = Show();

        await viewModel.OpenAsync([folder.Path]);
        window.CaptureRenderedFrame();
        await WaitFor(() => HasLoadedThumbnail(viewModel, 0));

        var loaded = Enumerable.Range(0, 200).Count(i => HasLoadedThumbnail(viewModel, i));
        Assert.InRange(loaded, 1, 60);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_new_scan_replaces_one_in_progress()
    {
        using var large = new TempFolder();
        for (var i = 0; i < 100; i++) large.CopyFixture("tone.mp3", $"{i:000}.mp3");
        using var small = SampleFolder();
        var (window, viewModel) = Show();

        var first = viewModel.OpenAsync([large.Path]);
        await viewModel.OpenAsync([small.Path]);
        await first;

        Assert.Equal(5, viewModel.Files.Count);
        Assert.False(viewModel.IsScanning);
        window.Close();
    }

    [AvaloniaFact]
    public void Enter_with_nothing_selected_does_nothing()
    {
        var (window, _) = Show();
        window.FindControl<DataGrid>("FileGrid")!.Focus();

        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);

        Assert.Empty(window.OwnedWindows);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Double_click_opens_details_and_escape_closes_them()
    {
        using var folder = SampleFolder();
        var (window, viewModel) = Show();
        await viewModel.OpenAsync([folder.Path]);
        window.CaptureRenderedFrame();
        var row = window.GetVisualDescendants().OfType<DataGridRow>()
            .First(row => (row.DataContext as AudioFileRow)?.FileName == "cart.wav");
        var point = row.TranslatePoint(new Point(120, 24), window)!.Value;

        for (var click = 0; click < 2; click++)
        {
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
        }

        await WaitFor(() => window.OwnedWindows.Count == 1);
        var details = Assert.IsType<DetailWindow>(window.OwnedWindows[0]);
        var content = Assert.IsType<DetailWindowViewModel>(details.DataContext);
        Assert.True(content.HasCart);
        Assert.True(content.HasBroadcastWave);

        details.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await WaitFor(() => window.OwnedWindows.Count == 0);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Space_plays_the_selected_file_but_not_an_unreadable_one()
    {
        using var folder = SampleFolder();
        var player = new FakeAudioPlayer();
        var (window, viewModel) = Show(player);
        await viewModel.OpenAsync([folder.Path]);
        window.FindControl<DataGrid>("FileGrid")!.Focus();

        viewModel.SelectedFile = Row(viewModel, "broken.mp3");
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.Empty(player.Calls);

        viewModel.SelectedFile = Row(viewModel, "tone.mp3");
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        await WaitFor(() => viewModel.Player.IsPlaying);
        Assert.Equal(["play tone.mp3 0"], player.Calls);
        window.Close();
    }

    private static (MainWindow Window, MainWindowViewModel ViewModel) Show(FakeAudioPlayer? player = null)
    {
        var viewModel = new MainWindowViewModel(player ?? new FakeAudioPlayer());
        var window = new MainWindow { DataContext = viewModel };
        window.Show();
        return (window, viewModel);
    }

    private static TempFolder SampleFolder()
    {
        var folder = new TempFolder();
        folder.CopyFixture("tone.mp3");
        folder.CopyFixture("tone.flac");
        folder.CopyFixture("tone.ogg");
        WaveFileBuilder.Write(folder.File("cart.wav"),
            WaveFileBuilder.BroadcastWave("Sweeper master", "Studio B", 0),
            WaveFileBuilder.Cart("Sweeper", "Station Voice", "10234"));
        File.WriteAllText(folder.File("broken.mp3"), "not audio");
        return folder;
    }

    private static AudioFileRow Row(MainWindowViewModel viewModel, string fileName) =>
        viewModel.Files.Cast<AudioFileRow>().Single(row => row.FileName == fileName);

    // Reads the field, because reading the property would itself start a load.
    private static bool HasLoadedThumbnail(MainWindowViewModel viewModel, int index) =>
        typeof(AudioFileRow)
            .GetField("_thumbnail", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(viewModel.Files.Cast<AudioFileRow>().ElementAt(index)) is not null;

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 250 && !condition(); i++)
        {
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.True(condition());
    }
}
