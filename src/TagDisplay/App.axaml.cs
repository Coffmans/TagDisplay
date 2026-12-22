using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using TagDisplay.Playback;
using TagDisplay.ViewModels;
using TagDisplay.Views;

namespace TagDisplay;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var player = new LibVlcAudioPlayer();
            var viewModel = new MainWindowViewModel(player);
            desktop.MainWindow = new MainWindow { DataContext = viewModel };

            // The player never needs the UI thread, so waiting for it here cannot deadlock.
            desktop.Exit += (_, _) => player.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(3));

            // Lets Windows "Open with" and the command line pass files or folders.
            if (desktop.Args is { Length: > 0 } paths) _ = viewModel.OpenAsync(paths);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
