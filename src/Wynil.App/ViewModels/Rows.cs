using Wynil.App.Controls;
using Wynil.Core.Configuration;
using Wynil.Core.Mvvm;

namespace Wynil.App.ViewModels;

/// <summary>The list, the closed ComboBox and screen readers all show the name.</summary>
public sealed record MonitorChoice(string Id, string Name)
{
    public override string ToString() => Name;
}

public sealed record LookItem(SceneLook Look, bool IsOwn, bool IsCurrent)
{
    public string Name => Look.Name;
    public override string ToString() => Name;
}

public sealed record HistoryItem(string Title, string Artist, string When, string? ArtworkPath)
{
    public override string ToString() => $"{Title}, {Artist}, {When}";
}

public sealed class PlayerRow(string name, Action<string, PlayerRule> changed) : ObservableObject
{
    private string _detail = string.Empty;
    private PlayerRule _rule;

    public string Name { get; } = name;
    public string Detail { get => _detail; set => SetProperty(ref _detail, value); }
    public PlayerRule Rule { get => _rule; set { if (SetProperty(ref _rule, value)) changed(Name, value); } }

    /// <summary>Shows a rule that is already stored, without reporting it as a choice.</summary>
    public void Show(PlayerRule rule)
    {
        if (_rule == rule) return;
        _rule = rule;
        OnPropertyChanged(nameof(Rule));
    }
}

public sealed class ShortcutRow(ShortcutAction action, Action<ShortcutAction, string> changed) : ObservableObject
{
    private string _keys = string.Empty;
    private string _problem = string.Empty;

    public ShortcutAction Action { get; } = action;
    public string Title { get; } = LabelConverter.Label(action);
    public string Keys { get => _keys; set { if (SetProperty(ref _keys, value ?? string.Empty)) changed(Action, _keys); } }
    public string Problem { get => _problem; set => SetProperty(ref _problem, value); }

    public void Show(string keys)
    {
        if (_keys == keys) return;
        _keys = keys;
        OnPropertyChanged(nameof(Keys));
    }
}
