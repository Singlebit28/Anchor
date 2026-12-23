using static Anchor.Windows.Native.NativeMethods;

namespace Anchor.Windows.Hotkeys;

/// <summary>A key combination such as Ctrl+Alt+N.</summary>
public readonly record struct KeyChord(uint Modifiers, uint Key)
{
    private static readonly (string Name, uint Flag)[] ModifierNames = [("Ctrl", 2), ("Alt", 1), ("Shift", 4), ("Win", 8)];

    public static bool TryParse(string? text, out KeyChord chord)
    {
        chord = default;
        uint modifiers = 0, key = 0;
        foreach (var part in (text ?? "").Split('+', StringSplitOptions.TrimEntries))
        {
            var m = ModifierNames.FirstOrDefault(x => x.Name.Equals(part, StringComparison.OrdinalIgnoreCase));
            if (m.Name is not null) { modifiers |= m.Flag; continue; }
            if (key != 0) return false;
            if (part.Length == 1 && char.IsAsciiLetterOrDigit(part[0])) key = char.ToUpperInvariant(part[0]);
            else if (part.Length is 2 or 3 && part[0] is 'F' or 'f' && uint.TryParse(part[1..], out var f) && f is >= 1 and <= 24) key = 0x6F + f;
            else return false;
        }
        // Without Ctrl, Alt or Win the shortcut would swallow ordinary typing in every program.
        if (key == 0 || (modifiers & 0b1011) == 0) return false;
        chord = new KeyChord(modifiers, key);
        return true;
    }

    public override string ToString()
    {
        var self = this;
        return string.Join('+', ModifierNames.Where(m => (self.Modifiers & m.Flag) != 0).Select(m => m.Name).Append(Key >= 0x70 && Key <= 0x87 ? $"F{Key - 0x6F}" : ((char)Key).ToString()));
    }
}

/// <summary>One system-wide shortcut through RegisterHotKey, which needs no keyboard hook.</summary>
public sealed class GlobalHotkey(nint window) : IDisposable
{
    private const int Id = 0x5354;
    private bool _registered;

    public event Action? Pressed;

    /// <summary>Returns false if another program already owns the combination.</summary>
    public bool Register(KeyChord chord)
    {
        Dispose();
        return _registered = RegisterHotKey(window, Id, chord.Modifiers | 0x4000 /* MOD_NOREPEAT */, chord.Key);
    }

    public bool HandleMessage(int message, nint wParam)
    {
        if (message != 0x0312 || wParam != Id) return false;
        Pressed?.Invoke();
        return true;
    }

    public void Dispose()
    {
        if (_registered) UnregisterHotKey(window, Id);
        _registered = false;
    }
}
