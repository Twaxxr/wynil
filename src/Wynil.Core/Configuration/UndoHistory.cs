namespace Wynil.Core.Configuration;

/// <summary>Earlier versions of the settings. Edits made in quick succession, such as dragging a slider, count as one step.</summary>
public sealed class UndoHistory(string initial, TimeProvider? time = null)
{
    private const int Capacity = 60;
    private static readonly TimeSpan OneGesture = TimeSpan.FromMilliseconds(700);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly List<string> _undo = [];
    private readonly Stack<string> _redo = new();
    private long _lastEdit;

    public string Current { get; private set; } = initial;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public void Record(string snapshot)
    {
        if (snapshot == Current) return;
        var now = _time.GetTimestamp();
        if (_lastEdit == 0 || _undo.Count == 0 || _time.GetElapsedTime(_lastEdit, now) > OneGesture) _undo.Add(Current);
        if (_undo.Count > Capacity) _undo.RemoveAt(0);
        _lastEdit = now;
        _redo.Clear();
        Current = snapshot;
    }

    /// <summary>Accepts a change the user did not make, such as a scheduled look, without offering to undo it.</summary>
    public void Rebase(string snapshot)
    {
        Current = snapshot;
        _lastEdit = 0;
    }

    public string? Undo()
    {
        if (_undo.Count == 0) return null;
        _redo.Push(Current);
        Current = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _lastEdit = 0;
        return Current;
    }

    public string? Redo()
    {
        if (!_redo.TryPop(out var snapshot)) return null;
        _undo.Add(Current);
        _lastEdit = 0;
        return Current = snapshot;
    }
}
