using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Wynil.App.ViewModels;
using Wynil.Core.Runtime;

namespace Wynil.App.Controls;

public partial class PlayerBar : System.Windows.Controls.UserControl
{
    private const double KeyboardSeekSeconds = 5;

    public PlayerBar() => InitializeComponent();

    private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

    private void Sleep_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } viewModel) return;
        var menu = new ContextMenu { PlacementTarget = SleepButton, Placement = PlacementMode.Top };
        foreach (var mode in Enum.GetValues<SleepMode>())
        {
            var item = new MenuItem { Header = LabelConverter.Label(mode), IsChecked = viewModel.SleepMode == mode };
            item.Click += (_, _) => viewModel.SleepMode = mode;
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void Progress_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (ViewModel is { } viewModel) viewModel.IsSeeking = true;
    }

    private async void Progress_MouseUp(object sender, MouseButtonEventArgs e) => await SeekAsync(((Slider)sender).Value);

    // Capture can be taken away (Alt+Tab while dragging); without this the progress would stay frozen.
    private void Progress_LostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (ViewModel is { } viewModel && e.LeftButton == MouseButtonState.Released) viewModel.IsSeeking = false;
    }

    private async void Progress_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        var offset = e.Key switch { Key.Left or Key.Down => -KeyboardSeekSeconds, Key.Right or Key.Up => KeyboardSeekSeconds, _ => 0 };
        if (offset == 0 || ViewModel is not { } viewModel) return;
        e.Handled = true;
        await SeekAsync(viewModel.PositionSeconds + offset);
    }

    private async Task SeekAsync(double seconds)
    {
        if (ViewModel is not { } viewModel) return;
        try { await viewModel.SeekAsync(seconds); }
        catch (Exception exception) { Wynil.Core.Logging.AppLog.Error("media.seek_failed", exception); }
        finally { viewModel.IsSeeking = false; }
    }
}
