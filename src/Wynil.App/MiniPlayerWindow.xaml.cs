using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Wynil.App.ViewModels;

namespace Wynil.App;

/// <summary>A small record on top of other windows, for when the desktop is out of sight.</summary>
public partial class MiniPlayerWindow : Window
{
    private readonly MainWindowViewModel _viewModel;
    private readonly Action _openWynil;
    private AnimationClock? _spin;

    public MiniPlayerWindow(MainWindowViewModel viewModel, Action openWynil)
    {
        _viewModel = viewModel;
        _openWynil = openWynil;
        InitializeComponent();
        DataContext = viewModel;
        Place();
        _viewModel.PropertyChanged += OnViewModelChanged;
        Loaded += (_, _) => ShowPlayback();
    }

    private void Place()
    {
        var options = _viewModel.Options.Interface;
        var left = options.MiniPlayerLeft ?? SystemParameters.WorkArea.Right - Width - 14;
        var top = options.MiniPlayerTop ?? SystemParameters.WorkArea.Bottom - Height - 14;
        // The display it was left on may be gone.
        Left = Math.Clamp(left, SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Width);
        Top = Math.Clamp(top, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - Height);
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.PlaybackIcon)) ShowPlayback();
    }

    private void ShowPlayback()
    {
        var playing = _viewModel.CurrentTrack.IsPlaying;
        var still = _viewModel.Options.Scene.ReduceMotion || !SystemParameters.ClientAreaAnimation;
        var slide = new DoubleAnimation(playing ? 28 : 2, TimeSpan.FromMilliseconds(still ? 0 : 350)) { EasingFunction = new CubicEase() };
        Record.BeginAnimation(Canvas.LeftProperty, slide);
        if (still) { _spin?.Controller?.Stop(); return; }
        if (_spin is null)
        {
            if (!playing) return;
            // 33⅓ turns per minute. Thirty frames are enough for something this small.
            var turn = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.8)) { RepeatBehavior = RepeatBehavior.Forever };
            Timeline.SetDesiredFrameRate(turn, 30);
            _spin = turn.CreateClock();
            ((RotateTransform)Record.RenderTransform).ApplyAnimationClock(RotateTransform.AngleProperty, _spin);
        }
        else if (playing) _spin.Controller!.Resume();
        else _spin.Controller!.Pause();
    }

    private void Drag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        if (_viewModel.Options.Interface.MiniPlayerLeft == Left && _viewModel.Options.Interface.MiniPlayerTop == Top) return;
        _viewModel.RememberMiniPlayer(Left, Top);
    }

    private void Open_Click(object sender, RoutedEventArgs e) => _openWynil();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.PropertyChanged -= OnViewModelChanged;
        _spin?.Controller?.Remove();
        base.OnClosed(e);
    }
}
