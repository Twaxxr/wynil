using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using Microsoft.Win32;
using Wynil.App.ViewModels;
using Wynil.Core;
using Wynil.Core.Configuration;
using Wynil.Core.Logging;
using Wynil.Media;
using Wynil.Settings;
using Wynil.Wallpaper;
using Forms = System.Windows.Forms;

namespace Wynil.App;

public partial class App : System.Windows.Application, IDisposable
{
    private Mutex? _instanceMutex;
    private EventWaitHandle? _showRequest;
    private RegisteredWaitHandle? _showRegistration;
    private Forms.NotifyIcon? _trayIcon;
    private MainWindowViewModel? _viewModel;
    private MainWindow? _mainWindow;
    private MiniPlayerWindow? _miniPlayer;
    private GlobalShortcuts? _shortcuts;
    private bool _exiting;

    protected override async void OnStartup(StartupEventArgs e)
    {
        Environment.SetEnvironmentVariable("WEBVIEW2_DEFAULT_BACKGROUND_COLOR", "FF0B111A");
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += (_, args) => AppLog.Error("app.unhandled", args.Exception);
        var background = e.Args.Contains("--background", StringComparer.OrdinalIgnoreCase);

        try
        {
            if (!ClaimSingleInstance(showExisting: !background))
            {
                Shutdown();
                return;
            }

            var options = await JsonConfigurationService.LoadAsync(File.Exists(WynilPaths.Settings)
                ? WynilPaths.Settings
                : Path.Combine(AppContext.BaseDirectory, "appsettings.json"));
            // The installer and Task Manager change the same registration, so Windows has the last word.
            options.General.StartWithWindows = StartupRegistrationService.IsEnabled(options.ProductName);

            IMediaSessionService mediaService = options.DeveloperSimulationMode
                ? new SimulationMediaSessionService()
                : new WindowsMediaSessionService(new ArtworkCache());
            BrowserFallbackServer? bridge = null;
            if (options.Media.BrowserFallbackEnabled)
            {
                bridge = new BrowserFallbackServer();
                mediaService = new HybridMediaSessionService(mediaService, bridge);
            }

            _viewModel = new MainWindowViewModel(options, mediaService, new NativeWallpaperHost(), WynilPaths.Settings, new AudioReactiveService(), bridge, bridge?.Token);
            _shortcuts = new GlobalShortcuts(OnShortcut);
            _viewModel.SettingsApplied += (_, _) => ApplyInterface();
            _viewModel.PropertyChanged += OnViewModelChanged;
            _viewModel.MiniPlayerRequested += (_, _) => ToggleMiniPlayer();
            SystemEvents.UserPreferenceChanged += OnWindowsThemeChanged;
            ApplyInterface();
            CreateTrayIcon(options.ProductName);
            if (!background) ShowSettings();
            await _viewModel.InitializeAsync();
        }
        catch (Exception exception)
        {
            AppLog.Error("app.start_failed", exception);
            System.Windows.MessageBox.Show(exception.Message, "Wynil could not start", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void ApplyInterface()
    {
        if (_viewModel is not { } viewModel) return;
        ThemeManager.Apply(viewModel.Options.Interface, viewModel.CurrentTrack.ArtworkPath);
        if (viewModel.RecordingShortcut) _shortcuts?.Release();
        else if (_shortcuts?.Apply(viewModel.Options.Shortcuts) is { } rejected) viewModel.ShowShortcutProblems(rejected);
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainWindowViewModel.CurrentTrack) or nameof(MainWindowViewModel.RecordingShortcut)) ApplyInterface();
    }

    private void OnWindowsThemeChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General) _ = Dispatcher.BeginInvoke(ApplyInterface);
    }

    private void OnShortcut(ShortcutAction action)
    {
        if (_viewModel is not { } viewModel) return;
        if (action == ShortcutAction.OpenWynil) { ShowSettings(); return; }
        var command = action switch
        {
            ShortcutAction.ToggleWallpaper => viewModel.ToggleWallpaperCommand,
            ShortcutAction.PlayPause => viewModel.TogglePlaybackCommand,
            ShortcutAction.NextTrack => viewModel.NextCommand,
            ShortcutAction.PreviousTrack => viewModel.PreviousCommand,
            ShortcutAction.NextLook => viewModel.NextLookCommand,
            _ => viewModel.ToggleMiniPlayerCommand
        };
        command.Execute(null);
    }

    private void ToggleMiniPlayer()
    {
        if (_viewModel is null || _exiting) return;
        if (_miniPlayer is not null) { _miniPlayer.Close(); return; }
        _miniPlayer = new MiniPlayerWindow(_viewModel, ShowSettings);
        _miniPlayer.Closed += (_, _) => _miniPlayer = null;
        _miniPlayer.Show();
    }

    /// <summary>Two instances would stack two wallpapers and fight over the bridge port; the second one only opens the first.</summary>
    private bool ClaimSingleInstance(bool showExisting)
    {
        // An isolated profile (WYNIL_DATA_DIR) is a separate instance on purpose.
        var custom = Environment.GetEnvironmentVariable("WYNIL_DATA_DIR");
        var suffix = string.IsNullOrWhiteSpace(custom) ? string.Empty
            : "." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(WynilPaths.Root)))[..12];
        _instanceMutex = new Mutex(false, "Wynil.SingleInstance" + suffix, out var created);
        _showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, "Wynil.ShowSettings" + suffix);
        if (!created)
        {
            if (showExisting) _showRequest.Set();
            return false;
        }
        _showRegistration = ThreadPool.RegisterWaitForSingleObject(_showRequest,
            (_, _) => Dispatcher.BeginInvoke(ShowSettings), null, Timeout.Infinite, executeOnlyOnce: false);
        return true;
    }

    private void CreateTrayIcon(string productName)
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open Wynil", null, (_, _) => ShowSettings());
        menu.Items.Add("Mini player", null, (_, _) => ToggleMiniPlayer());
        menu.Items.Add(new Forms.ToolStripSeparator());
        var wallpaper = menu.Items.Add("Start wallpaper", null, (_, _) => _viewModel?.ToggleWallpaperCommand.Execute(null));
        var resume = menu.Items.Add("Resume wallpaper", null, (_, _) => _viewModel?.ResumeWallpaperCommand.Execute(null));
        menu.Items.Add("Next look", null, (_, _) => _viewModel?.NextLookCommand.Execute(null));
        menu.Items.Add(new Forms.ToolStripSeparator());
        var playback = menu.Items.Add("Play", null, (_, _) => _viewModel?.TogglePlaybackCommand.Execute(null));
        var next = menu.Items.Add("Next song", null, (_, _) => _viewModel?.NextCommand.Execute(null));
        var previous = menu.Items.Add("Previous song", null, (_, _) => _viewModel?.PreviousCommand.Execute(null));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, async (_, _) => await ExitAsync());
        menu.Opening += (_, _) =>
        {
            if (_viewModel is not { } viewModel) return;
            wallpaper.Text = viewModel.WallpaperButtonText;
            resume.Visible = viewModel.CanResumeWallpaper;
            playback.Text = viewModel.CurrentTrack.IsPlaying ? "Pause" : "Play";
            playback.Enabled = viewModel.CurrentTrack.CanPlayPause;
            next.Enabled = viewModel.CurrentTrack.CanSkipNext;
            previous.Enabled = viewModel.CurrentTrack.CanSkipPrevious;
        };

        _trayIcon = new Forms.NotifyIcon { Icon = LoadTrayIcon(), Text = productName, Visible = true, ContextMenuStrip = menu };
        _trayIcon.DoubleClick += (_, _) => ShowSettings();
    }

    private static Icon LoadTrayIcon()
    {
        using var stream = GetResourceStream(new Uri("pack://application:,,,/Wynil.App;component/Assets/logo.ico")).Stream;
        return new Icon(stream, Forms.SystemInformation.SmallIconSize);
    }

    private void ShowSettings()
    {
        if (_viewModel is null || _exiting) return;
        // Created on first use: a start in the background needs neither the window nor its preview browser.
        if (_mainWindow is null)
        {
            _mainWindow = new MainWindow(_viewModel);
            _mainWindow.Closing += OnMainWindowClosing;
        }
        _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized) _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
    }

    private async void OnMainWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_exiting) return;
        e.Cancel = true;
        if (_viewModel?.Options.General.MinimizeToTray != false) _mainWindow?.Hide();
        // Closing a window from inside its own Closing event is not allowed.
        else await Dispatcher.InvokeAsync(ExitAsync).Task.Unwrap();
    }

    private async Task ExitAsync()
    {
        if (_exiting) return;
        _exiting = true;
        _trayIcon?.Dispose();
        _trayIcon = null;
        SystemEvents.UserPreferenceChanged -= OnWindowsThemeChanged;
        _shortcuts?.Dispose();
        _shortcuts = null;
        _miniPlayer?.Close();
        try { if (_viewModel is not null) await _viewModel.DisposeAsync(); }
        catch (Exception exception) { AppLog.Error("app.exit_failed", exception); }
        _viewModel = null;
        _mainWindow?.Close();
        Shutdown();
    }

    public void Dispose()
    {
        _trayIcon?.Dispose();
        _trayIcon = null;
        _shortcuts?.Dispose();
        _ = _showRegistration?.Unregister(null);
        _showRequest?.Dispose();
        _instanceMutex?.Dispose();
        GC.SuppressFinalize(this);
    }
}
