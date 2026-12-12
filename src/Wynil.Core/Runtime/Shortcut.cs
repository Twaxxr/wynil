namespace Wynil.Core.Runtime;

/// <summary>Values match the flags of the Windows RegisterHotKey function.</summary>
[Flags]
public enum ShortcutModifiers { None = 0, Alt = 1, Ctrl = 2, Shift = 4, Win = 8 }

/// <summary>A key combination that works while any program is in front, written like "Ctrl+Alt+W".</summary>
public readonly record struct Shortcut(ShortcutModifiers Modifiers, int VirtualKey)
{
    private static readonly Dictionary<int, string> Names = new()
    {
        [0x20] = "Space", [0x21] = "PageUp", [0x22] = "PageDown", [0x23] = "End", [0x24] = "Home",
        [0x25] = "Left", [0x26] = "Up", [0x27] = "Right", [0x28] = "Down", [0x2D] = "Insert", [0x2E] = "Delete"
    };

    private bool IsFunctionKey => VirtualKey is >= 0x70 and <= 0x87;

    /// <summary>One modifier is too little for a global shortcut: Ctrl+C would stop copying everywhere.</summary>
    public bool IsUsable => KeyName(VirtualKey) is not null
        && System.Numerics.BitOperations.PopCount((uint)Modifiers) >= (IsFunctionKey ? 1 : 2);

    public static bool TryParse(string? text, out Shortcut shortcut)
    {
        shortcut = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        var modifiers = ShortcutModifiers.None;
        foreach (var part in parts[..^1])
        {
            if (!Enum.TryParse<ShortcutModifiers>(part, true, out var modifier) || !Enum.IsDefined(modifier)) return false;
            modifiers |= modifier;
        }
        if (FindKey(parts[^1]) is not { } key) return false;
        shortcut = new Shortcut(modifiers, key);
        return shortcut.IsUsable;
    }

    public override string ToString()
    {
        var parts = new List<string>();
        foreach (var modifier in new[] { ShortcutModifiers.Ctrl, ShortcutModifiers.Alt, ShortcutModifiers.Shift, ShortcutModifiers.Win })
            if (Modifiers.HasFlag(modifier)) parts.Add(modifier.ToString());
        parts.Add(KeyName(VirtualKey) ?? "?");
        return string.Join('+', parts);
    }

    private static string? KeyName(int key) => key switch
    {
        >= 'A' and <= 'Z' or >= '0' and <= '9' => ((char)key).ToString(),
        >= 0x70 and <= 0x87 => $"F{key - 0x6F}",
        _ => Names.GetValueOrDefault(key)
    };

    private static int? FindKey(string name)
    {
        for (var key = 0x20; key <= 0x87; key++)
            if (string.Equals(KeyName(key), name, StringComparison.OrdinalIgnoreCase)) return key;
        return null;
    }
}
