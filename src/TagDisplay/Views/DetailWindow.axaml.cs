using Avalonia.Controls;
using Avalonia.Input;

namespace TagDisplay.Views;

public partial class DetailWindow : Window
{
    public DetailWindow() => InitializeComponent();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape) Close();
    }
}
