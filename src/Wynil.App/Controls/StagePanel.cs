using System.Windows;
using System.Windows.Controls;
using Size = System.Windows.Size;

namespace Wynil.App.Controls;

/// <summary>
/// Stacks the scene, the player and the recent covers. The scene has the proportions of the display and gets the
/// height the others leave; in a low window the covers give way before the scene becomes small.
/// </summary>
public sealed class StagePanel : System.Windows.Controls.Panel
{
    private const double SmallestScene = .85;

    public static readonly DependencyProperty AspectProperty = DependencyProperty.Register(nameof(Aspect), typeof(double), typeof(StagePanel),
        new FrameworkPropertyMetadata(16d / 9, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double Aspect { get => (double)GetValue(AspectProperty); set => SetValue(AspectProperty, value); }

    private UIElement Scene => InternalChildren[0];
    private UIElement Player => InternalChildren[1];
    private UIElement Recent => InternalChildren[2];

    protected override Size MeasureOverride(Size availableSize)
    {
        var unlimited = new Size(availableSize.Width, double.PositiveInfinity);
        Player.Measure(unlimited);
        Recent.Measure(unlimited);
        Scene.Measure(Fit(availableSize, out _));
        return new Size(availableSize.Width, 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var scene = Fit(finalSize, out var showRecent);
        Scene.Arrange(new Rect(new System.Windows.Point(Math.Floor((finalSize.Width - scene.Width) / 2), 0), scene));
        Player.Arrange(new Rect(0, scene.Height, finalSize.Width, Player.DesiredSize.Height));
        Recent.Opacity = showRecent ? 1 : 0;
        Recent.IsHitTestVisible = showRecent;
        Recent.Arrange(new Rect(0, scene.Height + Player.DesiredSize.Height, finalSize.Width, Recent.DesiredSize.Height));
        return finalSize;
    }

    private Size Fit(Size available, out bool showRecent)
    {
        var left = available.Height - Player.DesiredSize.Height;
        var alone = Fit(available.Width, left);
        var shared = Fit(available.Width, left - Recent.DesiredSize.Height);
        showRecent = shared.Height >= alone.Height * SmallestScene;
        return showRecent ? shared : alone;
    }

    // Whole pixels: a fractional edge would show a blurred line around the scene.
    private Size Fit(double width, double height)
    {
        height = Math.Max(0, height);
        return width / Aspect <= height ? new Size(width, Math.Floor(width / Aspect)) : new Size(Math.Floor(height * Aspect), height);
    }
}
