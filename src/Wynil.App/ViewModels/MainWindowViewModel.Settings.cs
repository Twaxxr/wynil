using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using Wynil.App.Controls;
using Wynil.Core;
using Wynil.Core.Artwork;
using Wynil.Core.Configuration;
using Wynil.Core.Models;
using Wynil.Core.Runtime;
using Wynil.Settings;
using Forms = System.Windows.Forms;

namespace Wynil.App.ViewModels;

// Settings apply at once, save themselves a moment later and can be undone.
public sealed partial class MainWindowViewModel
{
    private const string AllMonitors = "All monitors";
    private const string PrimaryMonitor = "Primary monitor";

    private readonly UndoHistory _undo;
    private AppOptions _options;
    private WallpaperSettings _previewSettings;
    private IReadOnlyList<MonitorChoice> _monitors = [];
    private IReadOnlyList<LookItem> _looks = [];
    private IReadOnlyList<string> _lookNames = [];
    private string _savedSnapshot;
    private string _newLookName = string.Empty;
    private double _previewAspect = 16d / 9;
    private bool _namingLook;
    private Task _saving = Task.CompletedTask;

    /// <summary>Raised after every applied change, for the theme and the global shortcuts.</summary>
    public event EventHandler? SettingsApplied;

    /// <summary>Replaced as a whole when many values change at once, because the option classes do not raise change events.</summary>
    public AppOptions Options { get => _options; private set => SetProperty(ref _options, value); }
    public WallpaperSettings PreviewSettings { get => _previewSettings; private set => SetProperty(ref _previewSettings, value); }
    public double PreviewAspect { get => _previewAspect; private set => SetProperty(ref _previewAspect, value); }

    // ---- Look --------------------------------------------------------------------------

    public IReadOnlyList<LookItem> Looks { get => _looks; private set => SetProperty(ref _looks, value); }
    public IReadOnlyList<string> LookNames { get => _lookNames; private set => SetProperty(ref _lookNames, value); }
    public string NewLookName { get => _newLookName; set => SetProperty(ref _newLookName, value); }
    public bool NamingLook { get => _namingLook; set => SetProperty(ref _namingLook, value); }

    public DeskMaterial Desk
    {
        get => Options.Scene.DeskMaterial;
        set
        {
            if (value == DeskMaterial.CustomImage && !File.Exists(Options.Scene.CustomDeskImagePath))
            {
                // Nothing to show yet: the choice only counts once a picture has been picked.
                _ = _dispatcher.BeginInvoke(() => { OnPropertyChanged(); ChooseDeskImageCommand.Execute(null); });
                return;
            }
            Options.Scene.DeskMaterial = value;
            OnPropertyChanged(nameof(HasCustomDesk));
        }
    }

    public bool HasCustomDesk => Options.Scene.DeskMaterial == DeskMaterial.CustomImage;

    // ComboBoxes report null while their list is being replaced; that is not a choice.
    public string DayLook { get => Options.Schedule.DayLook; set { if (value is not null) Options.Schedule.DayLook = value; } }
    public string NightLook { get => Options.Schedule.NightLook; set { if (value is not null) Options.Schedule.NightLook = value; } }

    // ---- Displays ------------------------------------------------------------------------

    public IReadOnlyList<MonitorChoice> Monitors { get => _monitors; private set => SetProperty(ref _monitors, value); }
    public string SelectedMonitor { get => Options.Scene.SelectedMonitor; set { if (!string.IsNullOrEmpty(value)) Options.Scene.SelectedMonitor = value; } }
    public bool ShowsOneDisplay => DisplayMode == DisplayMode.OneDisplay;

    public DisplayMode DisplayMode
    {
        get => Options.Scene.SpanAcrossMonitors ? DisplayMode.Stretched : Options.Scene.SelectedMonitor == AllMonitors ? DisplayMode.EveryDisplay : DisplayMode.OneDisplay;
        set
        {
            Options.Scene.SpanAcrossMonitors = value == DisplayMode.Stretched;
            Options.Scene.SelectedMonitor = value == DisplayMode.OneDisplay ? PrimaryMonitor : AllMonitors;
            RefreshMonitors();
            OnPropertyChanged(nameof(ShowsOneDisplay));
        }
    }

    // ---- Shortcuts --------------------------------------------------------------------------

    public IReadOnlyList<ShortcutRow> Shortcuts { get; }

    /// <summary>While keys are being recorded, the global shortcuts must not react to them.</summary>
    public bool RecordingShortcut { get => _recordingShortcut; set => SetProperty(ref _recordingShortcut, value); }
    private bool _recordingShortcut;

    public void ShowShortcutProblems(IReadOnlyCollection<ShortcutAction> rejected)
    {
        foreach (var row in Shortcuts) row.Problem = rejected.Contains(row.Action) ? "Another program already uses these keys." : string.Empty;
    }

    private void SetShortcut(ShortcutAction action, string keys)
    {
        if (Shortcut.TryParse(keys, out _)) Options.Shortcuts[action] = keys; else _ = Options.Shortcuts.Remove(action);
        NotifySettingsEdited();
    }

    /// <summary>Where a window was left is worth remembering but not worth undoing.</summary>
    public void RememberMiniPlayer(double left, double top)
    {
        Options.Interface.MiniPlayerLeft = left;
        Options.Interface.MiniPlayerTop = top;
        _undo.Rebase(JsonConfigurationService.Snapshot(Options));
        _saveTimer.Start();
    }

    // ---- Applying and saving -------------------------------------------------------------------

    /// <summary>Called for every control event. Dragging a slider raises dozens per second; they are applied together.</summary>
    public void NotifySettingsEdited()
    {
        _editTimer.Stop();
        _editTimer.Start();
    }

    private async void OnEditTimerTick(object? sender, EventArgs e)
    {
        try { await ApplyEditsAsync(); }
        catch (Exception exception) { ReportError("settings.apply_failed", exception, "The change could not be applied"); }
    }

    private async Task ApplyEditsAsync(bool undoable = true)
    {
        _editTimer.Stop();
        if (_disposed) return;
        _ = WallpaperSettingsValidator.ValidateAndNormalize(Options.Scene);
        if (!Options.Schedule.Enabled) Options.Schedule.AppliedLook = string.Empty;
        var snapshot = JsonConfigurationService.Snapshot(Options);
        if (snapshot == _undo.Current && snapshot == _savedSnapshot && _settingsApplied) return;
        _settingsApplied = true;
        if (undoable) _undo.Record(snapshot); else _undo.Rebase(snapshot);
        _undoCommand.NotifyCanExecuteChanged();
        _redoCommand.NotifyCanExecuteChanged();
        if (snapshot != _savedSnapshot) { _saveTimer.Stop(); _saveTimer.Start(); }

        PreviewSettings = Options.Scene.Clone();
        RefreshLooks();
        OnPropertyChanged(nameof(HistoryEnabled));
        _broadcaster?.PublishSettings(Options.Scene);
        _mediaService.ApplyOptions(Options.Media);
        ConfigureAudioReactive();
        SettingsApplied?.Invoke(this, EventArgs.Empty);
        _ = await _wallpaperHost.UpdateSettingsAsync(Options, false);
        await FollowScheduleAsync();
    }

    private bool _settingsApplied;

    private Task ReplaceOptionsAsync(AppOptions options, bool undoable = true)
    {
        Options = options;
        ShowOptions();
        return ApplyEditsAsync(undoable);
    }

    private void ShowOptions()
    {
        foreach (var name in new[] { nameof(Desk), nameof(HasCustomDesk), nameof(DisplayMode), nameof(ShowsOneDisplay), nameof(DayLook), nameof(NightLook), nameof(HistoryEnabled) })
            OnPropertyChanged(name);
        foreach (var row in Shortcuts) row.Show(Options.Shortcuts.GetValueOrDefault(row.Action, string.Empty));
        RefreshMonitors();
        RefreshPlayers();
    }

    private async void OnSaveTimerTick(object? sender, EventArgs e)
    {
        try { await SaveAsync(); }
        catch (Exception exception) { ReportError("settings.save_failed", exception, "Settings could not be saved"); }
    }

    private Task SaveAsync()
    {
        _saveTimer.Stop();
        return _saving = SaveAfterAsync(_saving);

        async Task SaveAfterAsync(Task previous)
        {
            try { await previous; } catch (Exception) when (previous.IsFaulted) { }
            var snapshot = JsonConfigurationService.Snapshot(Options);
            if (snapshot == _savedSnapshot) return;
            await JsonConfigurationService.SaveAsync(_configurationPath, JsonConfigurationService.Parse(snapshot));
            _savedSnapshot = snapshot;
            if (Options.General.StartWithWindows != StartupRegistrationService.IsEnabled(ProductName))
                StartupRegistrationService.SetEnabled(ProductName, Environment.ProcessPath ?? string.Empty, Options.General.StartWithWindows);
        }
    }

    private Task UndoAsync() => TimeTravelAsync(_undo.Undo(), "Undone");
    private Task RedoAsync() => TimeTravelAsync(_undo.Redo(), "Redone");

    private async Task TimeTravelAsync(string? snapshot, string message)
    {
        if (snapshot is null) return;
        await ReplaceOptionsAsync(JsonConfigurationService.Parse(snapshot), undoable: false);
        ShowToast(message);
    }

    // ---- Looks ------------------------------------------------------------------------------------

    private void RefreshLooks()
    {
        var items = LookCatalog.All(Options).Select(look => new LookItem(look, Options.Looks.Contains(look), look.Matches(Options.Scene))).ToArray();
        if (!items.SequenceEqual(Looks)) Looks = items;
        var names = items.Select(item => item.Name).ToArray();
        if (names.SequenceEqual(LookNames)) return;
        LookNames = names;
        OnPropertyChanged(nameof(DayLook));
        OnPropertyChanged(nameof(NightLook));
    }

    private async Task ApplyLookAsync(SceneLook look, string message, bool undoable = true)
    {
        var options = JsonConfigurationService.Clone(Options);
        look.ApplyTo(options.Scene);
        await ReplaceOptionsAsync(options, undoable);
        ShowToast(message);
    }

    private Task ApplyLookItemAsync(LookItem item) => ApplyLookAsync(item.Look, item.Name);

    private Task NextLookAsync()
    {
        var look = LookCatalog.Next(Options);
        return ApplyLookAsync(look, look.Name);
    }

    private Task SurpriseAsync() => ApplyLookAsync(LookCatalog.Surprise(Random.Shared, Options.Scene), "A new combination");

    private async Task SaveLookAsync()
    {
        if (!NamingLook) { NewLookName = string.Empty; NamingLook = true; return; }
        var options = JsonConfigurationService.Clone(Options);
        if (!LookCatalog.TrySave(options, NewLookName))
        {
            ShowToast(NewLookName.Trim().Length == 0 ? "Give the look a name" : "Choose a different name");
            return;
        }
        NamingLook = false;
        await ReplaceOptionsAsync(options);
        ShowToast("Look saved");
    }

    private async Task DeleteLookAsync(LookItem item)
    {
        var options = JsonConfigurationService.Clone(Options);
        _ = options.Looks.RemoveAll(look => look.Name == item.Name);
        await ReplaceOptionsAsync(options);
        ShowToast($"{item.Name} deleted · Ctrl+Z brings it back");
    }

    /// <summary>The schedule acts once per change of period, so a look chosen by hand stays until the next one.</summary>
    private async Task FollowScheduleAsync()
    {
        var schedule = Options.Schedule;
        if (!schedule.Enabled) return;
        var name = schedule.LookAt(DateTime.Now.TimeOfDay);
        if (schedule.AppliedLook == name) return;
        var options = JsonConfigurationService.Clone(Options);
        options.Schedule.AppliedLook = name;
        LookCatalog.Find(options, name)?.ApplyTo(options.Scene);
        await ReplaceOptionsAsync(options, undoable: false);
    }

    // ---- Files -----------------------------------------------------------------------------------------

    private async Task ResetSettingsAsync()
    {
        var options = JsonConfigurationService.Clone(Options);
        options.Scene = JsonConfigurationService.ResetToDefaults().Scene;
        await ReplaceOptionsAsync(options);
        ShowToast("Wallpaper reset · Ctrl+Z brings it back");
    }

    private async Task ExportSettingsAsync()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "Wynil settings (*.json)|*.json", FileName = "Wynil-settings.json" };
        if (dialog.ShowDialog() != true) return;
        await JsonConfigurationService.ExportAsync(dialog.FileName, Options);
        ShowToast("Settings exported");
    }

    private async Task ImportSettingsAsync()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Wynil settings (*.json)|*.json" };
        if (dialog.ShowDialog() != true) return;
        AppOptions imported;
        try { imported = await JsonConfigurationService.ImportAsync(dialog.FileName); }
        catch (System.Text.Json.JsonException exception)
        {
            ReportError("settings.import_failed", exception, "This file does not contain Wynil settings");
            return;
        }
        // These describe this PC rather than a look worth sharing.
        imported.ProductName = Options.ProductName;
        imported.DeveloperSimulationMode = Options.DeveloperSimulationMode;
        imported.General.StartWithWindows = Options.General.StartWithWindows;
        if (!File.Exists(imported.Scene.CustomDeskImagePath)) imported.Scene.CustomDeskImagePath = Options.Scene.CustomDeskImagePath;
        await ReplaceOptionsAsync(imported);
        ShowToast("Settings imported · Ctrl+Z to undo");
    }

    private async Task ChooseDeskImageAsync()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Images|*.jpg;*.jpeg;*.png;*.webp;*.bmp", Title = "Choose a desk image" };
        if (dialog.ShowDialog() != true) return;
        if (new FileInfo(dialog.FileName).Length > MaximumDeskImageBytes) { ShowToast("Choose an image under 40 MB"); return; }
        var bytes = await File.ReadAllBytesAsync(dialog.FileName);
        var extension = ImageSignature.ContentType(bytes) switch { "image/jpeg" => ".jpg", "image/png" => ".png", "image/webp" => ".webp", "image/bmp" => ".bmp", _ => null };
        if (extension is null) { ShowToast("This file is not a supported image"); return; }

        // The scene can only load files from its own folders, and the original may move or disappear.
        Directory.CreateDirectory(WynilPaths.DeskImages);
        var target = Path.Combine(WynilPaths.DeskImages, Convert.ToHexString(SHA256.HashData(bytes))[..24].ToLowerInvariant() + extension);
        if (!File.Exists(target)) await File.WriteAllBytesAsync(target, bytes);
        var options = JsonConfigurationService.Clone(Options);
        options.Scene.CustomDeskImagePath = target;
        options.Scene.DeskMaterial = DeskMaterial.CustomImage;
        await ReplaceOptionsAsync(options);
        ShowToast("Desk image applied");
    }

    private void RefreshMonitors()
    {
        var choices = new List<MonitorChoice> { new(PrimaryMonitor, "Primary display") };
        choices.AddRange(Forms.Screen.AllScreens.Select((screen, index) => new MonitorChoice(screen.DeviceName, $"Display {index + 1} · {screen.Bounds.Width} × {screen.Bounds.Height}")));
        var selected = Options.Scene.SelectedMonitor;
        if (selected != AllMonitors && !choices.Exists(choice => choice.Id == selected)) choices.Add(new(selected, $"{selected.TrimStart('\\', '.')} · disconnected"));
        if (!choices.SequenceEqual(Monitors)) Monitors = choices;
        OnPropertyChanged(nameof(SelectedMonitor));

        var bounds = Options.Scene.SpanAcrossMonitors ? Forms.SystemInformation.VirtualScreen
            : (Array.Find(Forms.Screen.AllScreens, screen => screen.DeviceName == selected) ?? Forms.Screen.PrimaryScreen)?.Bounds ?? new(0, 0, 16, 9);
        PreviewAspect = Math.Clamp((double)bounds.Width / Math.Max(1, bounds.Height), .5, 6);
    }

    // ---- Listening history ---------------------------------------------------------------------------------

    public bool HistoryEnabled { get => Options.History.Enabled; set { Options.History.Enabled = value; OnPropertyChanged(); } }
    public IReadOnlyList<HistoryItem> HistoryItems { get => _historyItems; private set => SetProperty(ref _historyItems, value); }
    public IReadOnlyList<HistoryItem> RecentItems { get => _recentItems; private set => SetProperty(ref _recentItems, value); }
    public bool HasHistory => HistoryItems.Count > 0;
    public string ListenedToday { get; private set; } = string.Empty;
    public string ListenedThisWeek { get; private set; } = string.Empty;
    public string SongsThisWeek { get; private set; } = string.Empty;
    public string TopArtist { get; private set; } = string.Empty;

    private readonly ListeningHistory _history = new();
    private IReadOnlyList<HistoryItem> _historyItems = [];
    private IReadOnlyList<HistoryItem> _recentItems = [];
    private bool _historyUnsaved;
    private DateTime _historySavedAt;

    private void RecordHistory()
    {
        var record = Options.History.Enabled && CurrentTrack.SourceId != SampleSource;
        if (_history.Update(record ? CurrentTrack : MediaTrack.Empty)) { _historyUnsaved = true; ShowHistory(); }
    }

    private void ShowHistory()
    {
        var today = DateTime.Today;
        var items = _history.Songs.Select(song => new HistoryItem(song.Title, song.Artist, FormatWhen(song.StartedAt.LocalDateTime, today), song.ArtworkPath)).ToArray();
        if (!items.SequenceEqual(HistoryItems))
        {
            HistoryItems = items;
            RecentItems = [.. items.DistinctBy(item => (item.Title, item.Artist)).Take(16)];
            OnPropertyChanged(nameof(HasHistory));
        }
        var summary = _history.Summarize();
        ListenedToday = FormatListened(summary.Today);
        ListenedThisWeek = FormatListened(summary.Week);
        SongsThisWeek = summary.SongsThisWeek.ToString(CultureInfo.CurrentCulture);
        TopArtist = summary.TopArtist is { } artist ? $"You played {artist} the most this week." : "Songs appear here after you have listened for 20 seconds.";
        foreach (var name in new[] { nameof(ListenedToday), nameof(ListenedThisWeek), nameof(SongsThisWeek), nameof(TopArtist) }) OnPropertyChanged(name);
    }

    private async Task SaveHistoryAsync(bool now = false)
    {
        if (!_historyUnsaved || (!now && DateTime.UtcNow - _historySavedAt < TimeSpan.FromMinutes(1))) return;
        _historyUnsaved = false;
        _historySavedAt = DateTime.UtcNow;
        await _history.SaveAsync(WynilPaths.History);
    }

    private async Task ClearHistoryAsync()
    {
        _history.Clear();
        _historyUnsaved = true;
        ShowHistory();
        await SaveHistoryAsync(now: true);
        ShowToast("History cleared");
    }

    private static string FormatWhen(DateTime time, DateTime today)
    {
        var clock = time.ToString("t", CultureInfo.CurrentCulture);
        return time.Date == today ? $"Today, {clock}" : time.Date == today.AddDays(-1) ? $"Yesterday, {clock}" : $"{time.ToString("M", CultureInfo.CurrentCulture)}, {clock}";
    }

    private static string FormatListened(TimeSpan time) => time.TotalHours >= 1 ? $"{(int)time.TotalHours} h {time.Minutes} min" : $"{(int)time.TotalMinutes} min";
}
