using Avalonia.Input;

namespace StereoKeeper.Gui.Model;

/// <summary>Modifier keys for a Windows global hotkey (matches Win32 MOD_* flags).</summary>
[Flags]
public enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,
    Win = 0x0008
}

/// <summary>
/// A validated global keyboard shortcut: at least one modifier key plus a non-modifier virtual key.
/// Serialized in a stable, human-readable form such as <c>Ctrl+Alt+S</c>.
/// </summary>
public readonly record struct HotkeyBinding(HotkeyModifiers Modifiers, uint VirtualKey)
{
    public const uint NoRepeatFlag = 0x4000;

    public bool IsValid => Modifiers != HotkeyModifiers.None && TryFormatKey(VirtualKey) is not null;

    /// <summary>The modifier bitmask to pass to Win32 <c>RegisterHotKey</c>, with <c>MOD_NOREPEAT</c>.</summary>
    public uint NativeModifiers => (uint)Modifiers | NoRepeatFlag;

    public string Format()
    {
        var keyName = TryFormatKey(VirtualKey);
        if (Modifiers == HotkeyModifiers.None || keyName is null)
            return "";

        var parts = new List<string>(5);
        if (Modifiers.HasFlag(HotkeyModifiers.Control))
            parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt))
            parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift))
            parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Win))
            parts.Add("Win");
        parts.Add(keyName);
        return string.Join('+', parts);
    }

    public override string ToString() => Format();

    public static bool TryParse(string? value, out HotkeyBinding binding)
    {
        binding = default;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var parts = value.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
            return false;

        var modifiers = HotkeyModifiers.None;
        for (var index = 0; index < parts.Length - 1; index++)
        {
            var token = parts[index];
            if (token.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= HotkeyModifiers.Control;
            }
            else if (token.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= HotkeyModifiers.Alt;
            }
            else if (token.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= HotkeyModifiers.Shift;
            }
            else if (token.Equals("Win", StringComparison.OrdinalIgnoreCase) ||
                     token.Equals("Meta", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= HotkeyModifiers.Win;
            }
            else
            {
                return false;
            }
        }

        if (modifiers == HotkeyModifiers.None || !TryParseKey(parts[^1], out var virtualKey))
            return false;

        binding = new HotkeyBinding(modifiers, virtualKey);
        return binding.IsValid;
    }

    /// <summary>Converts an Avalonia key press into a global hotkey, or <c>null</c> if incomplete or unsupported.</summary>
    public static HotkeyBinding? FromKeyInput(Key key, KeyModifiers keyModifiers)
    {
        var modifiers = HotkeyModifiers.None;
        if (keyModifiers.HasFlag(KeyModifiers.Control))
            modifiers |= HotkeyModifiers.Control;
        if (keyModifiers.HasFlag(KeyModifiers.Alt))
            modifiers |= HotkeyModifiers.Alt;
        if (keyModifiers.HasFlag(KeyModifiers.Shift))
            modifiers |= HotkeyModifiers.Shift;
        if (keyModifiers.HasFlag(KeyModifiers.Meta))
            modifiers |= HotkeyModifiers.Win;

        if (modifiers == HotkeyModifiers.None)
            return null;

        if (!TryMapAvaloniaKey(key, out var virtualKey))
            return null;

        var binding = new HotkeyBinding(modifiers, virtualKey);
        return binding.IsValid ? binding : null;
    }

    private static bool TryMapAvaloniaKey(Key key, out uint virtualKey)
    {
        if (key is >= Key.A and <= Key.Z)
        {
            virtualKey = (uint)('A' + (key - Key.A));
            return true;
        }

        if (key is >= Key.D0 and <= Key.D9)
        {
            virtualKey = (uint)('0' + (key - Key.D0));
            return true;
        }

        if (key is >= Key.F1 and <= Key.F24)
        {
            virtualKey = (uint)(0x70 + (key - Key.F1));
            return true;
        }

        virtualKey = key switch
        {
            Key.Space => 0x20,
            Key.PageUp => 0x21,
            Key.PageDown => 0x22,
            Key.End => 0x23,
            Key.Home => 0x24,
            Key.Left => 0x25,
            Key.Up => 0x26,
            Key.Right => 0x27,
            Key.Down => 0x28,
            Key.Insert => 0x2D,
            Key.Delete => 0x2E,
            Key.OemTilde => 0xC0,
            Key.OemMinus => 0xBD,
            Key.OemPlus => 0xBB,
            Key.OemOpenBrackets => 0xDB,
            Key.OemCloseBrackets => 0xDD,
            Key.OemBackslash => 0xDC,
            Key.OemSemicolon => 0xBA,
            Key.OemQuotes => 0xDE,
            Key.OemComma => 0xBC,
            Key.OemPeriod => 0xBE,
            Key.OemQuestion => 0xBF,
            _ => 0
        };
        return virtualKey != 0;
    }

    private static string? TryFormatKey(uint virtualKey)
    {
        if (virtualKey is >= 'A' and <= 'Z')
            return ((char)virtualKey).ToString();

        if (virtualKey is >= '0' and <= '9')
            return ((char)virtualKey).ToString();

        if (virtualKey is >= 0x70 and <= 0x87)
            return $"F{virtualKey - 0x70 + 1}";

        return virtualKey switch
        {
            0x20 => "Space",
            0x21 => "PageUp",
            0x22 => "PageDown",
            0x23 => "End",
            0x24 => "Home",
            0x25 => "Left",
            0x26 => "Up",
            0x27 => "Right",
            0x28 => "Down",
            0x2D => "Insert",
            0x2E => "Delete",
            0xC0 => "`",
            0xBD => "-",
            0xBB => "=",
            0xDB => "[",
            0xDD => "]",
            0xDC => "\\",
            0xBA => ";",
            0xDE => "'",
            0xBC => ",",
            0xBE => ".",
            0xBF => "/",
            _ => null
        };
    }

    private static bool TryParseKey(string token, out uint virtualKey)
    {
        if (token.Length == 1)
        {
            var upper = char.ToUpperInvariant(token[0]);
            if (upper is (>= 'A' and <= 'Z') or (>= '0' and <= '9'))
            {
                virtualKey = upper;
                return true;
            }
        }

        if ((token.Length is 2 or 3) &&
            (token[0] is 'F' or 'f') &&
            int.TryParse(token.AsSpan(1), System.Globalization.CultureInfo.InvariantCulture, out var fNumber) &&
            fNumber is >= 1 and <= 24)
        {
            virtualKey = (uint)(0x70 + fNumber - 1);
            return true;
        }

        virtualKey = token.ToUpperInvariant() switch
        {
            "SPACE" => 0x20,
            "PAGEUP" => 0x21,
            "PAGEDOWN" => 0x22,
            "END" => 0x23,
            "HOME" => 0x24,
            "LEFT" => 0x25,
            "UP" => 0x26,
            "RIGHT" => 0x27,
            "DOWN" => 0x28,
            "INSERT" => 0x2D,
            "DELETE" => 0x2E,
            "`" => 0xC0,
            "-" => 0xBD,
            "=" => 0xBB,
            "[" => 0xDB,
            "]" => 0xDD,
            "\\" => 0xDC,
            ";" => 0xBA,
            "'" => 0xDE,
            "," => 0xBC,
            "." => 0xBE,
            "/" => 0xBF,
            _ => 0
        };
        return virtualKey != 0;
    }
}
