using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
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
            var viewModel = new MainWindowViewModel();
            desktop.MainWindow = new MainWindow { DataContext = viewModel };

            // Lets Windows "Open with" and the command line pass files or folders.
            if (desktop.Args is { Length: > 0 } paths) _ = viewModel.OpenAsync(paths);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
