using System.Runtime.InteropServices;
using System.Windows.Interop;
using Wynil.Core.Configuration;
using Wynil.Core.Runtime;

namespace Wynil.App;

/// <summary>Key combinations that reach Wynil while another program is in front.</summary>
internal sealed class GlobalShortcuts : IDisposable
{
    private const int HotKeyMessage = 0x0312;
    private const uint NoRepeat = 0x4000;
    private static readonly nint MessageOnlyParent = -3;

    private readonly HwndSource _source;
    private readonly Action<ShortcutAction> _pressed;
    private readonly HashSet<ShortcutAction> _registered = [];
    private string _applied = string.Empty;

    public GlobalShortcuts(Action<ShortcutAction> pressed)
    {
        _pressed = pressed;
        _source = new HwndSource(new HwndSourceParameters("Wynil shortcuts") { WindowStyle = 0, ParentWindow = MessageOnlyParent });
        _source.AddHook(OnMessage);
    }

    /// <summary>Returns the actions whose keys already belong to another program, or null when nothing had to change.</summary>
    public IReadOnlyCollection<ShortcutAction>? Apply(IReadOnlyDictionary<ShortcutAction, string> shortcuts)
    {
        var wanted = string.Join(';', shortcuts.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}={pair.Value}"));
        if (wanted == _applied) return null;
        Release();
        _applied = wanted;
        var rejected = new List<ShortcutAction>();
        foreach (var (action, keys) in shortcuts)
        {
            if (!Shortcut.TryParse(keys, out var shortcut)) continue;
            if (RegisterHotKey(_source.Handle, (int)action + 1, (uint)shortcut.Modifiers | NoRepeat, (uint)shortcut.VirtualKey)) _registered.Add(action);
            else rejected.Add(action);
        }
        return rejected;
    }

    public void Release()
    {
        foreach (var action in _registered) _ = UnregisterHotKey(_source.Handle, (int)action + 1);
        _registered.Clear();
        _applied = string.Empty;
    }

    private nint OnMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != HotKeyMessage) return 0;
        handled = true;
        _pressed((ShortcutAction)((int)wParam - 1));
        return 0;
    }

    public void Dispose()
    {
        Release();
        _source.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint window, int id);
}
