using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using Wynil.App.ViewModels;

namespace Wynil.App;

public partial class MainWindow : Window
{
    private const int DarkTitleBar = 20;
    private const int CornerPreference = 33;

    public static readonly DependencyProperty InspectorWidthProperty = DependencyProperty.Register(nameof(InspectorWidth), typeof(double), typeof(MainWindow), new PropertyMetadata(470d));
    public static readonly DependencyProperty InspectorLengthProperty = DependencyProperty.Register(nameof(InspectorLength), typeof(GridLength), typeof(MainWindow), new PropertyMetadata(new GridLength(470)));

    private readonly MainWindowViewModel _viewModel;
    private bool _trackSettingsChanges;

    public MainWindow(MainWindowViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        DataContext = viewModel;
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 40);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 40);
        SourceInitialized += OnSourceInitialized;
        ContentRendered += OnContentRendered;
        StateChanged += OnStateChanged;
        SizeChanged += (_, e) => Adapt(e.NewSize.Width);
        IsVisibleChanged += (_, _) => UpdateVisibility();
        ThemeManager.Changed += OnThemeChanged;
    }

    public double InspectorWidth { get => (double)GetValue(InspectorWidthProperty); private set => SetValue(InspectorWidthProperty, value); }
    /// <summary>The same width for the grid column of the title bar and the scene.</summary>
    public GridLength InspectorLength { get => (GridLength)GetValue(InspectorLengthProperty); private set => SetValue(InspectorLengthProperty, value); }

    private void Adapt(double width)
    {
        InspectorWidth = width >= 1700 ? 560 : width >= 1300 ? 470 : 420;
        InspectorLength = new GridLength(InspectorWidth);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var rounded = 2;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, CornerPreference, ref rounded, sizeof(int));
        OnThemeChanged(this, EventArgs.Empty);
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        var dark = ThemeManager.IsDark ? 1 : 0;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, DarkTitleBar, ref dark, sizeof(int));
    }

    private void OnContentRendered(object? sender, EventArgs e)
    {
        if (_trackSettingsChanges) return;
        Pages.AddHandler(ToggleButton.ClickEvent, new RoutedEventHandler(OnSettingChanged));
        Pages.AddHandler(Selector.SelectionChangedEvent, new RoutedEventHandler(OnSettingChanged));
        Pages.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new RoutedEventHandler(OnSettingChanged));
        Pages.AddHandler(RangeBase.ValueChangedEvent, new RoutedEventHandler(OnSettingChanged));
        _ = Dispatcher.BeginInvoke(() => _trackSettingsChanges = true, DispatcherPriority.ContextIdle);
    }

    // Changing pages and opening drop-downs raise these events too. The view model compares values, so they never count as a change.
    private void OnSettingChanged(object sender, RoutedEventArgs e)
    {
        if (_trackSettingsChanges) _viewModel.NotifySettingsEdited();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void OnStateChanged(object? sender, EventArgs e)
    {
        var maximized = WindowState == WindowState.Maximized;
        MaximizeButton.Content = maximized ? "" : "";
        System.Windows.Automation.AutomationProperties.SetName(MaximizeButton, maximized ? "Restore" : "Maximize");
        // Windows places a maximized frame slightly beyond the screen edges.
        WindowFrame.Margin = new Thickness(maximized ? 7 : 0);
        UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        var visible = IsVisible && WindowState != WindowState.Minimized;
        Preview.SetPaused(!visible);
        _viewModel.SetWindowVisible(visible);
    }

    protected override void OnClosed(EventArgs e)
    {
        ThemeManager.Changed -= OnThemeChanged;
        Preview.Dispose();
        base.OnClosed(e);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int attributeValue, int attributeSize);
}
