using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using Wynil.App.Controls;
using Wynil.Core;
using Wynil.Core.Configuration;
using Wynil.Core.Logging;
using Wynil.Core.Models;
using Wynil.Core.Mvvm;
using Wynil.Core.Rendering;
using Wynil.Core.Runtime;
using Wynil.Media;
using Wynil.Wallpaper;

namespace Wynil.App.ViewModels;

// Media, wallpaper and status. The settings live in the other half of this class.
public sealed partial class MainWindowViewModel : ObservableObject, IAsyncDisposable
{
    private const long MaximumDeskImageBytes = 40 * 1024 * 1024;
    private const int AutomaticStartAttempts = 10;
    private const string SampleSource = "simulation.sample";

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly IMediaSessionService _mediaService;
    private readonly IWallpaperHost _wallpaperHost;
    private readonly IRendererBroadcaster? _broadcaster;
    private readonly AudioReactiveService? _audioReactiveService;
    private readonly string _configurationPath;
    private readonly string? _browserToken;
    private readonly AsyncRelayCommand _undoCommand;
    private readonly AsyncRelayCommand _redoCommand;
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(2.4) };
    private readonly DispatcherTimer _progressTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _editTimer = new() { Interval = TimeSpan.FromMilliseconds(80) };
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };
    /// <summary>Listening time, the sleep timer, the schedule and the list of players.</summary>
    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly SleepTimer _sleepTimer = new();

    private LiveTrack _liveTrack = LiveTrack.Empty;
    private MediaTrack _currentTrack = MediaTrack.Empty;
    private DateTimeOffset _lastMediaChange = DateTimeOffset.MinValue;
    private string _status = "Looking for a player…";
    private string _toastText = string.Empty;
    private string _lastError = "None";
    private string _memoryUsage = string.Empty;
    private bool _wallpaperRunning;
    private bool _windowVisible;
    private bool _isToastVisible;
    private bool _isSeeking;
    private bool _audioFailed;
    private bool _disposed;

    public MainWindowViewModel(AppOptions options, IMediaSessionService mediaService, IWallpaperHost wallpaperHost, string configurationPath,
        AudioReactiveService? audioReactiveService = null, IRendererBroadcaster? broadcaster = null, string? browserToken = null)
    {
        _options = options;
        _savedSnapshot = JsonConfigurationService.Snapshot(options);
        _undo = new UndoHistory(_savedSnapshot);
        _previewSettings = options.Scene.Clone();
        _mediaService = mediaService;
        _wallpaperHost = wallpaperHost;
        _configurationPath = configurationPath;
        _audioReactiveService = audioReactiveService;
        _broadcaster = broadcaster;
        _browserToken = browserToken;

        ToggleWallpaperCommand = new AsyncRelayCommand(ToggleWallpaperAsync);
        UndoCommand = _undoCommand = new AsyncRelayCommand(UndoAsync, () => _undo.CanUndo);
        RedoCommand = _redoCommand = new AsyncRelayCommand(RedoAsync, () => _undo.CanRedo);
        TogglePlaybackCommand = new AsyncRelayCommand(_mediaService.TogglePlayPauseAsync);
        NextCommand = new AsyncRelayCommand(_mediaService.SkipNextAsync);
        PreviousCommand = new AsyncRelayCommand(_mediaService.SkipPreviousAsync);
        ClearArtworkCacheCommand = new AsyncRelayCommand(ClearArtworkCacheAsync);
        ApplyLookCommand = new AsyncRelayCommand<LookItem>(ApplyLookItemAsync);
        DeleteLookCommand = new AsyncRelayCommand<LookItem>(DeleteLookAsync);
        NextLookCommand = new AsyncRelayCommand(NextLookAsync);
        SurpriseCommand = new AsyncRelayCommand(SurpriseAsync);
        SaveLookCommand = new AsyncRelayCommand(SaveLookAsync);
        ClearHistoryCommand = new AsyncRelayCommand(ClearHistoryAsync);
        ToggleMiniPlayerCommand = new AsyncRelayCommand(() => { MiniPlayerRequested?.Invoke(this, EventArgs.Empty); return Task.CompletedTask; });
        ChooseDeskImageCommand = new AsyncRelayCommand(ChooseDeskImageAsync);
        CopyBrowserTokenCommand = new AsyncRelayCommand(CopyBrowserTokenAsync, () => _browserToken is not null);
        ResumeWallpaperCommand = new AsyncRelayCommand(ResumeWallpaperAsync);
        RestartWallpaperCommand = new AsyncRelayCommand(RestartWallpaperAsync);
        TestSampleSongCommand = new AsyncRelayCommand(TestSampleSongAsync);
        ExportSettingsCommand = new AsyncRelayCommand(ExportSettingsAsync);
        ImportSettingsCommand = new AsyncRelayCommand(ImportSettingsAsync);
        ResetSettingsCommand = new AsyncRelayCommand(ResetSettingsAsync);
        OpenLogsCommand = new AsyncRelayCommand(OpenLogsAsync);

        _mediaService.CurrentTrackChanged += OnTrackChanged;
        _wallpaperHost.CommandReceived += OnRendererCommand;
        _wallpaperHost.PauseReasonChanged += OnPauseReasonChanged;
        if (_audioReactiveService is not null) _audioReactiveService.FrameAvailable += OnAudioFrame;
        if (_broadcaster is not null)
        {
            _broadcaster.CommandReceived += OnRendererCommand;
            _broadcaster.ViewersChanged += OnViewersChanged;
        }
        AsyncRelayCommand.UnhandledException += OnCommandFailed;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        _toastTimer.Tick += OnToastTimerTick;
        _progressTimer.Tick += OnProgressTick;
        _editTimer.Tick += OnEditTimerTick;
        _saveTimer.Tick += OnSaveTimerTick;
        _clockTimer.Tick += OnClockTick;
        Shortcuts = [.. Enum.GetValues<ShortcutAction>().Select(action => new ShortcutRow(action, SetShortcut))];
        ShowOptions();
        RefreshLooks();
    }

    // ---- Now playing ---------------------------------------------------------

    public string ProductName => Options.ProductName;
    public string PlaybackIcon => CurrentTrack.IsPlaying ? "\uE769" : "\uE768";
    public string PlaybackText => CurrentTrack.IsPlaying ? "Pause" : "Play";
    public string DisplayTitle => CurrentTrack == MediaTrack.Empty ? "Nothing is playing" : Fallback(CurrentTrack.Title, "Unknown track");
    public string DisplayArtist => CurrentTrack == MediaTrack.Empty ? "Start a song in any player" : Fallback(CurrentTrack.Artist, "Unknown artist");
    public string DisplaySource => CurrentTrack == MediaTrack.Empty ? "Idle" : Fallback(CurrentTrack.SourceApplication, "Local media");
    public double DurationSeconds => Math.Max(1, CurrentTrack.Duration.TotalSeconds);
    public double PositionSeconds => _liveTrack.Position.TotalSeconds;
    public string PositionText => FormatTime(_liveTrack.Position);
    public string DurationText => FormatTime(CurrentTrack.Duration);

    /// <summary>Stops live progress from pulling the handle back while the user drags it.</summary>
    public bool IsSeeking
    {
        get => _isSeeking;
        set { if (SetProperty(ref _isSeeking, value) && !value) RaiseProgress(); }
    }

    public MediaTrack CurrentTrack
    {
        get => _currentTrack;
        private set
        {
            _liveTrack = new LiveTrack(value);
            if (!SetProperty(ref _currentTrack, value)) return;
            foreach (var name in new[]
            {
                nameof(PlaybackIcon), nameof(PlaybackText), nameof(DisplayTitle), nameof(DisplayArtist), nameof(DisplaySource),
                nameof(DurationSeconds), nameof(DurationText), nameof(ActiveSessionDescription), nameof(CurrentTrackIdentity)
            }) OnPropertyChanged(name);
            RaiseProgress();
        }
    }

    // ---- Commands --------------------------------------------------------------

    public ICommand ToggleWallpaperCommand { get; }
    public ICommand ResumeWallpaperCommand { get; }
    public ICommand UndoCommand { get; }
    public ICommand RedoCommand { get; }
    public ICommand TogglePlaybackCommand { get; }
    public ICommand NextCommand { get; }
    public ICommand PreviousCommand { get; }
    public ICommand ClearArtworkCacheCommand { get; }
    public ICommand ApplyLookCommand { get; }
    public ICommand DeleteLookCommand { get; }
    public ICommand NextLookCommand { get; }
    public ICommand SurpriseCommand { get; }
    public ICommand SaveLookCommand { get; }
    public ICommand ClearHistoryCommand { get; }
    public ICommand ToggleMiniPlayerCommand { get; }
    public ICommand ChooseDeskImageCommand { get; }
    public ICommand CopyBrowserTokenCommand { get; }
    public ICommand RestartWallpaperCommand { get; }
    public ICommand TestSampleSongCommand { get; }
    public ICommand ExportSettingsCommand { get; }
    public ICommand ImportSettingsCommand { get; }
    public ICommand ResetSettingsCommand { get; }
    public ICommand OpenLogsCommand { get; }

    // ---- Status and diagnostics --------------------------------------------------

    /// <summary>One line in the title bar: a short confirmation while there is one, otherwise what Wynil is doing.</summary>
    public string StatusText => IsToastVisible ? _toastText : _status;
    public bool IsToastVisible { get => _isToastVisible; private set { if (SetProperty(ref _isToastVisible, value)) OnPropertyChanged(nameof(StatusText)); } }
    private string Status { set { _status = value; OnPropertyChanged(nameof(StatusText)); } }
    public string WallpaperButtonText => WallpaperRunning ? "Stop wallpaper" : "Start wallpaper";
    public string WallpaperStateText => !WallpaperRunning ? "Off" : _wallpaperHost.PauseReason == PauseReason.None ? "On" : "Paused";
    public bool CanResumeWallpaper => _wallpaperHost.PauseReason == PauseReason.AwaitingResume;
    public string WallpaperStatus => !WallpaperRunning ? "Wallpaper stopped" : _wallpaperHost.PauseReason switch
    {
        PauseReason.Locked => "Wallpaper paused · screen locked",
        PauseReason.Battery => "Wallpaper paused · on battery",
        PauseReason.Fullscreen => "Wallpaper paused · fullscreen app",
        PauseReason.AwaitingResume => "Wallpaper paused · waiting for you",
        _ => "Wallpaper running"
    };
    public string ApplicationVersion => $"{Options.ProductName} {typeof(MainWindowViewModel).Assembly.GetName().Version?.ToString(3) ?? "Unknown"}";
    public string WindowsVersion { get; } = RuntimeInformation.OSDescription;
    public string SettingsFilePath => _configurationPath;
    public string CurrentTrackIdentity => MediaStateReducer.Identity(CurrentTrack);
    public string LastMediaChangeText => _lastMediaChange == DateTimeOffset.MinValue ? "No media event yet" : _lastMediaChange.ToLocalTime().ToString("G", CultureInfo.CurrentCulture);
    public string LastError { get => _lastError; private set => SetProperty(ref _lastError, value); }
    public string MemoryUsage { get => _memoryUsage; private set => SetProperty(ref _memoryUsage, value); }
    public string BrowserExtensionStatus => _broadcaster is null ? "Disabled"
        : _broadcaster.HasViewers ? "Listening on this PC only · Lively scene connected" : "Listening on this PC only";
    public string ActiveSessionDescription => CurrentTrack == MediaTrack.Empty ? "No active session" : $"{DisplaySource} · {CurrentTrack.SourceId}";

    public bool WallpaperRunning
    {
        get => _wallpaperRunning;
        private set
        {
            if (!SetProperty(ref _wallpaperRunning, value)) return;
            OnPropertyChanged(nameof(WallpaperButtonText));
            RaiseWallpaperStatus();
        }
    }

    // ---- Lifecycle -----------------------------------------------------------------

    public async Task InitializeAsync()
    {
        _broadcaster?.PublishSettings(Options.Scene);
        _mediaService.ApplyOptions(Options.Media);
        try
        {
            await _mediaService.StartAsync();
            Present(_mediaService.CurrentTrack);
            if (CurrentTrack == MediaTrack.Empty) Status = "Waiting for music";
        }
        catch (Exception exception)
        {
            ReportError("media.start_failed", exception, "Media detection is unavailable");
        }
        await _history.LoadAsync(WynilPaths.History);
        ShowHistory();
        await ApplyEditsAsync();
        _clockTimer.Start();
        if (Options.General.StartWallpaperAutomatically) await StartWallpaperAtSignInAsync();
    }

    /// <summary>At sign-in Wynil can be ready before Explorer has created the desktop, so a failed start is worth repeating.</summary>
    private async Task StartWallpaperAtSignInAsync()
    {
        for (var attempt = 1; !_disposed && !WallpaperRunning; attempt++)
        {
            if (await TryStartWallpaperAsync() || attempt == AutomaticStartAttempts) return;
            await Task.Delay(TimeSpan.FromSeconds(3));
        }
    }

    public void SetWindowVisible(bool visible)
    {
        _windowVisible = visible;
        if (!visible) { _progressTimer.Stop(); return; }
        if (_progressTimer.IsEnabled) return;
        RaiseProgress();
        RefreshPlayers();
        _progressTimer.Start();
    }

    private async Task<bool> TryStartWallpaperAsync()
    {
        try
        {
            _ = await _wallpaperHost.UpdateSettingsAsync(Options, false);
            _wallpaperHost.UpdateTrack(_liveTrack.Now);
            await _wallpaperHost.StartAsync();
            WallpaperRunning = true;
            ConfigureAudioReactive();
            ShowToast("Wallpaper started");
            return true;
        }
        catch (Exception exception)
        {
            ReportError("wallpaper.start_failed", exception, "Wallpaper could not start");
            return false;
        }
    }

    private async Task StopWallpaperAsync()
    {
        await _wallpaperHost.StopAsync();
        WallpaperRunning = false;
        ConfigureAudioReactive();
        ShowToast("Wallpaper stopped");
    }

    private Task ToggleWallpaperAsync() => WallpaperRunning ? StopWallpaperAsync() : TryStartWallpaperAsync();

    private async Task RestartWallpaperAsync()
    {
        await _wallpaperHost.StopAsync();
        WallpaperRunning = false;
        _ = await TryStartWallpaperAsync();
    }

    private Task ResumeWallpaperAsync()
    {
        _wallpaperHost.ResumeNow();
        return Task.CompletedTask;
    }

    // ---- Media and audio -----------------------------------------------------------------

    public async Task SeekAsync(double seconds)
    {
        if (!CurrentTrack.CanSeek) return;
        _ = await _mediaService.SeekAsync(TimeSpan.FromSeconds(Math.Clamp(seconds, 0, CurrentTrack.Duration.TotalSeconds)));
    }

    private void Present(MediaTrack track)
    {
        CurrentTrack = track;
        _wallpaperHost.UpdateTrack(track);
        _broadcaster?.PublishTrack(track);
        RecordHistory();
        if (_windowVisible) RefreshPlayers();
    }

    private void OnTrackChanged(object? sender, MediaTrack track) => _dispatcher.BeginInvoke(() =>
    {
        if (_disposed) return;
        Present(track);
        _lastMediaChange = DateTimeOffset.Now;
        OnPropertyChanged(nameof(LastMediaChangeText));
        CheckSleepTimer();
        Status = track == MediaTrack.Empty ? "Waiting for music" : $"Following {DisplaySource}";
    });

    private void OnRendererCommand(object? sender, RendererCommand command) => _dispatcher.BeginInvoke(async () =>
    {
        try
        {
            _ = command.Kind switch
            {
                RendererCommandKind.Toggle => await _mediaService.TogglePlayPauseAsync(),
                RendererCommandKind.Next => await _mediaService.SkipNextAsync(),
                RendererCommandKind.Previous => await _mediaService.SkipPreviousAsync(),
                RendererCommandKind.Seek => await _mediaService.SeekAsync(command.Position),
                _ => false
            };
        }
        catch (Exception exception) { ReportError("media.command_failed", exception, "The player did not accept the command"); }
    });

    private void OnAudioFrame(object? sender, AudioFrame frame)
    {
        _broadcaster?.PublishAudio(frame);
        _ = _dispatcher.BeginInvoke(() => { if (WallpaperRunning) _wallpaperHost.UpdateAudio(frame); });
    }

    private void ConfigureAudioReactive()
    {
        if (_audioReactiveService is null) return;
        var wallpaperVisible = WallpaperRunning && _wallpaperHost.PauseReason is PauseReason.None or PauseReason.Fullscreen;
        var wanted = Options.Scene is { AudioReactiveEnabled: true, ReduceMotion: false, LowPowerMode: false }
            && (wallpaperVisible || _broadcaster is { HasViewers: true });
        if (!wanted)
        {
            _audioFailed = false;
            _audioReactiveService.Stop();
            _wallpaperHost.UpdateAudio(AudioFrame.Silent);
            return;
        }
        // Without this, every settings edit would retry and show the same message again.
        if (_audioFailed) return;
        try { _audioReactiveService.Start(); }
        catch (Exception exception)
        {
            _audioFailed = true;
            ReportError("audio_reactive.start_failed", exception, "Audio-reactive mode is unavailable");
        }
    }

    private void OnPauseReasonChanged(object? sender, EventArgs e)
    {
        RaiseWallpaperStatus();
        ConfigureAudioReactive();
    }

    private void OnViewersChanged(object? sender, EventArgs e) => _dispatcher.BeginInvoke(() =>
    {
        if (_disposed) return;
        OnPropertyChanged(nameof(BrowserExtensionStatus));
        ConfigureAudioReactive();
    });

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => _dispatcher.BeginInvoke(() => { if (!_disposed) RefreshMonitors(); });

    // ---- Players ----------------------------------------------------------------------------

    public ObservableCollection<PlayerRow> Players { get; } = [];
    public bool HasPlayers => Players.Count > 0;

    private void RefreshPlayers()
    {
        var media = Options.Media;
        var running = _mediaService.Players.Where(track => track.SourceApplication.Length > 0).GroupBy(track => track.SourceApplication, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.OrderByDescending(track => track.IsPlaying).First(), StringComparer.OrdinalIgnoreCase);
        // Players with a rule stay listed while closed; otherwise the rule could not be removed.
        var names = running.Keys.Concat(media.IgnoredApplications).Append(media.PreferredSource).Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var gone in Players.Where(row => !names.Contains(row.Name, StringComparer.OrdinalIgnoreCase)).ToArray()) Players.Remove(gone);
        foreach (var name in names)
        {
            var row = Players.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
            if (row is null) Players.Add(row = new PlayerRow(name, SetPlayerRule));
            row.Detail = !running.TryGetValue(name, out var track) ? "Not running" : track.Title.Length == 0 ? "Idle" : $"{(track.IsPlaying ? "Playing" : "Paused")}: {track.Title}";
            row.Show(media.IgnoredApplications.Contains(name, StringComparer.OrdinalIgnoreCase) ? PlayerRule.Ignored
                : string.Equals(media.PreferredSource, name, StringComparison.OrdinalIgnoreCase) ? PlayerRule.Preferred : PlayerRule.Automatic);
        }
        OnPropertyChanged(nameof(HasPlayers));
    }

    private void SetPlayerRule(string name, PlayerRule rule)
    {
        var media = Options.Media;
        media.IgnoredApplications = [.. media.IgnoredApplications.Where(item => !string.Equals(item, name, StringComparison.OrdinalIgnoreCase))];
        if (rule == PlayerRule.Ignored) media.IgnoredApplications = [.. media.IgnoredApplications, name];
        if (rule == PlayerRule.Preferred) media.PreferredSource = name;
        else if (string.Equals(media.PreferredSource, name, StringComparison.OrdinalIgnoreCase)) media.PreferredSource = string.Empty;
        // Only one player can be preferred, so the other rows may have changed too.
        _ = _dispatcher.BeginInvoke(RefreshPlayers);
        NotifySettingsEdited();
    }

    // ---- Sleep timer and other clockwork --------------------------------------------------------

    public event EventHandler? MiniPlayerRequested;

    public bool SleepTimerActive => _sleepTimer.Mode != SleepMode.Off;
    public string SleepText => _sleepTimer.Mode switch
    {
        SleepMode.Off => string.Empty,
        SleepMode.EndOfSong => "After this song",
        _ => $"{Math.Ceiling(_sleepTimer.Remaining!.Value.TotalMinutes):F0} min"
    };

    public SleepMode SleepMode
    {
        get => _sleepTimer.Mode;
        set
        {
            _sleepTimer.Set(value, CurrentTrack);
            RaiseSleep();
            ShowToast(value switch
            {
                SleepMode.Off => "Sleep timer off",
                SleepMode.EndOfSong => "Music pauses after this song",
                _ => $"Music pauses {LabelConverter.Label(value).ToLowerInvariant()}"
            });
        }
    }

    private void RaiseSleep()
    {
        OnPropertyChanged(nameof(SleepMode));
        OnPropertyChanged(nameof(SleepTimerActive));
        OnPropertyChanged(nameof(SleepText));
    }

    private async void CheckSleepTimer()
    {
        if (!SleepTimerActive) return;
        var expired = _sleepTimer.Expired(CurrentTrack);
        RaiseSleep();
        if (!expired || !CurrentTrack.IsPlaying) return;
        try
        {
            _ = await _mediaService.TogglePlayPauseAsync();
            ShowToast("Paused by the sleep timer");
        }
        catch (Exception exception) { ReportError("media.command_failed", exception, "The player did not accept the command"); }
    }

    private async void OnClockTick(object? sender, EventArgs e)
    {
        try
        {
            CheckSleepTimer();
            if (CurrentTrack.IsPlaying) RecordHistory();
            if (_windowVisible) RefreshPlayers();
            await SaveHistoryAsync();
            await FollowScheduleAsync();
        }
        catch (Exception exception) { ReportError("app.clock_failed", exception, "Something went wrong"); }
    }

    // ---- Tools ------------------------------------------------------------------------------

    private Task ClearArtworkCacheAsync()
    {
        var removed = new ArtworkCache().Clear();
        ShowToast(removed == 1 ? "One artwork file cleared" : $"{removed} artwork files cleared");
        return Task.CompletedTask;
    }

    private Task CopyBrowserTokenAsync()
    {
        System.Windows.Clipboard.SetText(_browserToken!);
        ShowToast("Token copied · paste it in the extension options");
        return Task.CompletedTask;
    }

    private Task TestSampleSongAsync()
    {
        Present(new MediaTrack("A Very Long Sample Song Title for Layout Testing", "Wynil Studio Ensemble", "Desktop Sessions, Volume One",
            "Simulation", SampleSource, null, true, TimeSpan.FromSeconds(61), TimeSpan.FromSeconds(213), true, true, true));
        ShowToast("Sample song loaded");
        return Task.CompletedTask;
    }

    private static Task OpenLogsAsync()
    {
        Directory.CreateDirectory(WynilPaths.Logs);
        Process.Start(new ProcessStartInfo(WynilPaths.Logs) { UseShellExecute = true })?.Dispose();
        return Task.CompletedTask;
    }

    // ---- Notifications ------------------------------------------------------------------------

    private void OnCommandFailed(object? sender, Exception exception) => ReportError("app.command_failed", exception, "Something went wrong");

    private void ReportError(string eventName, Exception exception, string message)
    {
        AppLog.Error(eventName, exception);
        LastError = exception.Message;
        Status = $"{message}: {exception.Message}";
        ShowToast(message);
    }

    private void ShowToast(string message)
    {
        _toastText = message;
        IsToastVisible = true;
        OnPropertyChanged(nameof(StatusText));
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void OnToastTimerTick(object? sender, EventArgs e)
    {
        _toastTimer.Stop();
        IsToastVisible = false;
    }

    private void OnProgressTick(object? sender, EventArgs e)
    {
        MemoryUsage = $"{Environment.WorkingSet / 1_048_576d:F0} MB, without WebView2";
        if (CurrentTrack.IsPlaying) RaiseProgress();
    }

    private void RaiseProgress()
    {
        if (IsSeeking) return;
        OnPropertyChanged(nameof(PositionSeconds));
        OnPropertyChanged(nameof(PositionText));
    }

    private void RaiseWallpaperStatus()
    {
        OnPropertyChanged(nameof(WallpaperStatus));
        OnPropertyChanged(nameof(WallpaperStateText));
        OnPropertyChanged(nameof(CanResumeWallpaper));
    }

    private static string Fallback(string value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value;

    private static string FormatTime(TimeSpan value) => value <= TimeSpan.Zero ? "0:00"
        : value.TotalHours >= 1 ? $"{(int)value.TotalHours}:{value.Minutes:00}:{value.Seconds:00}" : $"{value.Minutes}:{value.Seconds:00}";

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _editTimer.Stop();
        _clockTimer.Stop();
        try
        {
            await SaveAsync();
            RecordHistory();
            await SaveHistoryAsync(now: true);
        }
        catch (Exception exception) { AppLog.Error("settings.save_failed", exception); }
        _disposed = true;
        _toastTimer.Stop();
        _progressTimer.Stop();
        AsyncRelayCommand.UnhandledException -= OnCommandFailed;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _mediaService.CurrentTrackChanged -= OnTrackChanged;
        _wallpaperHost.CommandReceived -= OnRendererCommand;
        _wallpaperHost.PauseReasonChanged -= OnPauseReasonChanged;
        if (_broadcaster is not null)
        {
            _broadcaster.CommandReceived -= OnRendererCommand;
            _broadcaster.ViewersChanged -= OnViewersChanged;
        }
        if (_audioReactiveService is not null)
        {
            _audioReactiveService.FrameAvailable -= OnAudioFrame;
            _audioReactiveService.Dispose();
        }
        // The desktop comes back first; a slow player must not keep the wallpaper on screen.
        await _wallpaperHost.DisposeAsync();
        await _mediaService.DisposeAsync();
    }
}
