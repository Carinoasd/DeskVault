namespace DeskVault.Core.Infrastructure;

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 0x1,
    Control = 0x2,
    Shift = 0x4,
    Win = 0x8,
}

/// <summary>Parses and normalises textual hotkeys such as "Alt+Q" or "ctrl + shift + f1".</summary>
public sealed record HotkeyGesture(HotkeyModifiers Modifiers, string Key)
{
    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = new HotkeyGesture(HotkeyModifiers.None, "");
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;
        var mods = HotkeyModifiers.None;
        string? key = null;
        foreach (var raw in parts)
        {
            switch (raw.ToLowerInvariant())
            {
                case "alt": mods |= HotkeyModifiers.Alt; break;
                case "ctrl":
                case "control": mods |= HotkeyModifiers.Control; break;
                case "shift": mods |= HotkeyModifiers.Shift; break;
                case "win":
                case "windows": mods |= HotkeyModifiers.Win; break;
                default:
                    if (key != null) return false;
                    key = NormalizeKey(raw);
                    break;
            }
        }
        if (key == null || mods == HotkeyModifiers.None) return false;
        gesture = new HotkeyGesture(mods, key);
        return true;
    }

    private static string NormalizeKey(string raw)
    {
        if (raw.Length == 1) return raw.ToUpperInvariant() is var s && char.IsDigit(s[0]) ? "D" + s : raw.ToUpperInvariant();
        if (raw.Length >= 2 && (raw[0] == 'f' || raw[0] == 'F') && int.TryParse(raw[1..], out var n) && n is >= 1 and <= 24) return "F" + n;
        return char.ToUpperInvariant(raw[0]) + raw[1..];
    }

    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        parts.Add(Key.Length == 2 && Key[0] == 'D' && char.IsDigit(Key[1]) ? Key[1..] : Key);
        return string.Join("+", parts);
    }
}
