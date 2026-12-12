using System.Windows.Threading;
using Microsoft.Win32;
using Wynil.Core.Configuration;
using Wynil.Core.Logging;
using Wynil.Core.Models;
using Wynil.Core.Rendering;
using Wynil.Core.Runtime;
using Forms = System.Windows.Forms;

namespace Wynil.Wallpaper;

public sealed class NativeWallpaperHost : IWallpaperHost
{
    private readonly List<WallpaperWindow> _windows = [];
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly RuntimePausePolicy _pausePolicy = new();
    private readonly DispatcherTimer _inputTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly DispatcherTimer _runtimeTimer = new() { Interval = TimeSpan.FromMilliseconds(750) };
    private readonly DispatcherTimer _healthTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _rebuildTimer = new() { Interval = TimeSpan.FromMilliseconds(800) };
    private WallpaperSettings _settings = new();
    private LiveTrack _track = LiveTrack.Empty;
    private PauseRules _pauseRules = new(true, true, true);
    private bool _reduceEffectsOnBattery = true;
    private bool _hardwareAcceleration = true;
    private bool _sessionLocked;
    private bool _onBattery;

    public NativeWallpaperHost()
    {
        _inputTimer.Tick += OnInputTick;
        _runtimeTimer.Tick += (_, _) => EvaluateRuntimeState();
        _healthTimer.Tick += OnHealthTick;
        _rebuildTimer.Tick += OnRebuildTick;
    }

    public bool IsRunning { get; private set; }
    public PauseReason PauseReason { get; private set; }
    public event EventHandler<RendererCommand>? CommandReceived;
    public event EventHandler? PauseReasonChanged;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycle.WaitAsync(cancellationToken);
        try
        {
            if (IsRunning) return;
            _onBattery = ReadOnBattery();
            await CreateWindowsAsync(cancellationToken);
            IsRunning = true;
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.SessionSwitch += OnSessionSwitch;
            _inputTimer.Start();
            _runtimeTimer.Start();
            _healthTimer.Start();
            EvaluateRuntimeState();
        }
        finally { _lifecycle.Release(); }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycle.WaitAsync(cancellationToken);
        try
        {
            if (!IsRunning) return;
            IsRunning = false;
            _inputTimer.Stop();
            _runtimeTimer.Stop();
            _healthTimer.Stop();
            _rebuildTimer.Stop();
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            CloseWindows();
            SetPauseReason(PauseReason.None);
        }
        finally { _lifecycle.Release(); }
    }

    public void UpdateTrack(MediaTrack track)
    {
        _track = new LiveTrack(track);
        foreach (var window in _windows) window.SetTrack(track);
    }

    public void UpdateAudio(AudioFrame frame)
    {
        foreach (var window in _windows) window.SetAudio(frame);
    }

    public async Task<bool> UpdateSettingsAsync(AppOptions options, bool requireAcknowledgement = true, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        var needsRebuild = _settings.SpanAcrossMonitors != options.Scene.SpanAcrossMonitors ||
            !string.Equals(_settings.SelectedMonitor, options.Scene.SelectedMonitor, StringComparison.Ordinal) ||
            _hardwareAcceleration != options.Performance.HardwareAcceleration;
        _settings = options.Scene.Clone();
        _hardwareAcceleration = options.Performance.HardwareAcceleration;
        _reduceEffectsOnBattery = options.Performance.DisableEffectsOnBattery;
        _pauseRules = new(options.General.PauseWhenLocked, options.General.PauseOnBattery, options.General.ResumeAutomatically);
        if (!IsRunning) return true;
        EvaluateRuntimeState();
        if (!needsRebuild) return await PushSettingsAsync(requireAcknowledgement, cancellationToken);
        // New windows receive the current settings as soon as their scene loads.
        await RebuildAsync();
        return _windows.Count > 0;
    }

    public void ResumeNow()
    {
        _pausePolicy.Resume();
        EvaluateRuntimeState();
    }

    private async Task<bool> PushSettingsAsync(bool requireAcknowledgement, CancellationToken cancellationToken = default)
    {
        var effective = EffectiveSettings();
        var results = await Task.WhenAll(_windows.ToArray().Select(window => window.SetSettingsAsync(effective, requireAcknowledgement, cancellationToken)));
        return Array.TrueForAll(results, accepted => accepted);
    }

    private WallpaperSettings EffectiveSettings()
    {
        var effective = _settings.Clone();
        if (_onBattery && _reduceEffectsOnBattery) effective.LowPowerMode = true;
        return effective;
    }

    private async Task CreateWindowsAsync(CancellationToken cancellationToken)
    {
        try
        {
            WorkerWInterop.RequestWallpaperLayer();
            foreach (var bounds in GetTargetBounds())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var foreground = WorkerWInterop.ForegroundWindow;
                var window = new WallpaperWindow(bounds);
                _windows.Add(window);
                window.CommandReceived += OnCommandReceived;
                window.BrowserLost += OnBrowserLost;
                var attached = false;
                window.SourceInitialized += (_, _) => attached = WorkerWInterop.AttachBehindDesktopIcons(window.Handle, bounds);
                window.Show();
                if (!attached)
                    throw new InvalidOperationException("Windows desktop WorkerW could not be validated. The wallpaper was not shown above desktop icons.");
                // WPF finishes its own layout during Show and can move a window that targets another monitor.
                _ = WorkerWInterop.Place(window.Handle, bounds);
                window.SetTrack(_track.Now);
                _ = await window.SetSettingsAsync(EffectiveSettings(), false, cancellationToken);
                WorkerWInterop.ReturnForeground(foreground, window.Handle);
                await window.InitializeAsync(_hardwareAcceleration);
                WorkerWInterop.ReturnForeground(foreground, window.Handle);
            }
        }
        catch
        {
            CloseWindows();
            throw;
        }
    }

    private void CloseWindows()
    {
        foreach (var window in _windows.ToArray())
        {
            window.CommandReceived -= OnCommandReceived;
            window.BrowserLost -= OnBrowserLost;
            if (!window.IsDisposed) window.Close();
        }
        _windows.Clear();
    }

    /// <summary>Recreates every window in place. On failure the health timer keeps trying, e.g. until Explorer is back.</summary>
    private async Task RebuildAsync()
    {
        await _lifecycle.WaitAsync();
        try
        {
            if (!IsRunning) return;
            CloseWindows();
            await CreateWindowsAsync(CancellationToken.None);
            EvaluateRuntimeState();
            AppLog.Write("wallpaper.rebuilt", new { windows = _windows.Count });
        }
        catch (Exception exception) { AppLog.Error("wallpaper.rebuild_failed", exception); }
        finally { _lifecycle.Release(); }
    }

    private System.Drawing.Rectangle[] GetTargetBounds()
    {
        if (_settings.SpanAcrossMonitors) return [Forms.SystemInformation.VirtualScreen];
        var screens = Forms.Screen.AllScreens;
        if (string.Equals(_settings.SelectedMonitor, "Primary monitor", StringComparison.OrdinalIgnoreCase))
            return [screens.First(screen => screen.Primary).Bounds];
        var selected = screens.FirstOrDefault(screen => string.Equals(screen.DeviceName, _settings.SelectedMonitor, StringComparison.OrdinalIgnoreCase));
        // An unplugged monitor falls back to all of them, rather than to no wallpaper.
        return selected is not null ? [selected.Bounds] : [.. screens.Select(screen => screen.Bounds)];
    }

    private void OnCommandReceived(object? sender, RendererCommand command) => CommandReceived?.Invoke(this, command);
    private void OnBrowserLost(object? sender, EventArgs e) => ScheduleRebuild();

    private void OnInputTick(object? sender, EventArgs e)
    {
        // Always polled, so a click made before Alt was pressed is consumed here and not replayed later.
        var clicked = WorkerWInterop.ConsumeLeftClick();
        if (!WorkerWInterop.TryGetCursorPosition(out var cursor)) return;
        var interactive = WorkerWInterop.IsAltPressed() && WorkerWInterop.IsDesktopAt(cursor);
        foreach (var window in _windows)
        {
            var hovered = interactive && window.Bounds.Contains(cursor);
            if (_settings.MouseParallaxEnabled || hovered) window.SetPointer(cursor);
            window.SetInteraction(hovered);
            // The icon list always covers the wallpaper, so Windows never delivers clicks to it; forward them.
            if (hovered && clicked) window.Click();
        }
    }

    private void OnHealthTick(object? sender, EventArgs e)
    {
        if (_lifecycle.CurrentCount == 0) return;
        if (_windows.Count > 0 && _windows.TrueForAll(window => !window.IsDisposed && WorkerWInterop.IsAttached(window.Handle))) return;
        AppLog.Write("wallpaper.detached", new { windows = _windows.Count });
        _ = RebuildAsync();
    }

    private void EvaluateRuntimeState()
    {
        if (!IsRunning) return;
        var reason = _pausePolicy.Evaluate(new(_sessionLocked, _onBattery), _pauseRules);
        var fullscreen = _settings.PauseDuringFullscreenApps ? WorkerWInterop.GetFullscreenApplicationBounds() : null;
        var anyCovered = false;
        foreach (var window in _windows)
        {
            var covered = fullscreen is { } area && area.Contains(window.Bounds);
            anyCovered |= covered;
            window.SetActivity(covered || reason == PauseReason.Locked ? SceneActivity.Suspended
                : reason != PauseReason.None ? SceneActivity.Frozen : SceneActivity.Running);
        }
        SetPauseReason(reason == PauseReason.None && anyCovered ? PauseReason.Fullscreen : reason);
    }

    private void SetPauseReason(PauseReason reason)
    {
        if (PauseReason == reason) return;
        PauseReason = reason;
        AppLog.Write("wallpaper.pause_reason", new { reason = reason.ToString() });
        PauseReasonChanged?.Invoke(this, EventArgs.Empty);
    }

    private static bool ReadOnBattery() => Forms.SystemInformation.PowerStatus.PowerLineStatus == Forms.PowerLineStatus.Offline;

    private void ScheduleRebuild()
    {
        _rebuildTimer.Stop();
        _rebuildTimer.Start();
    }

    private void OnRebuildTick(object? sender, EventArgs e)
    {
        _rebuildTimer.Stop();
        _ = RebuildAsync();
    }

    // A resolution change arrives as a burst of events; the timer folds them into one rebuild.
    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => _dispatcher.BeginInvoke(ScheduleRebuild);

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e) => _dispatcher.BeginInvoke(() =>
    {
        if (!IsRunning) return;
        var onBattery = ReadOnBattery();
        var changed = onBattery != _onBattery;
        _onBattery = onBattery;
        EvaluateRuntimeState();
        if (changed) _ = PushSettingsAsync(false);
    });

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e) => _dispatcher.BeginInvoke(() =>
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect) _sessionLocked = true;
        else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.SessionLogon) _sessionLocked = false;
        else return;
        EvaluateRuntimeState();
    });

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _lifecycle.Dispose();
    }
}
