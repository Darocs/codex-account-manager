namespace AccountManager.Core;

public readonly record struct ManagerHotkey(uint Modifiers, uint VirtualKey)
{
    public static bool TryParse(string? value, out ManagerHotkey key)
    {
        key = default;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var parts = value.Split('+');
        if (parts.Length < 2) return false;
        uint mods = 0;
        foreach (string modifier in parts[..^1])
        {
            uint flag = modifier switch { "Ctrl" => 2u, "Alt" => 1u, "Shift" => 4u, "Win" => 8u, _ => 0u };
            if (flag == 0 || (mods & flag) != 0) return false;
            mods |= flag;
        }
        string main = parts[^1];
        uint vk;
        if (main.Length == 1 && (char.IsAsciiLetterUpper(main[0]) || char.IsAsciiDigit(main[0]))) vk = main[0];
        else if (main.StartsWith('F') && int.TryParse(main.AsSpan(1), out int n) && n is >= 1 and <= 24 && main == $"F{n}") vk = (uint)(111 + n);
        else return false;
        if ((mods & 11) == 0) return false;
        key = new(mods, vk);
        return true;
    }
}
