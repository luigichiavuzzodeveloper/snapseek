using System.Globalization;

namespace Snapseek.Core.Settings;

/// <summary>Values match the Win32 MOD_* flags used by RegisterHotKey.</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 0x1,
    Control = 0x2,
    Shift = 0x4,
    Windows = 0x8,
}

/// <summary>A global shortcut: modifiers plus a Win32 virtual-key code. Text form: "Ctrl + Alt + Space".</summary>
public readonly record struct HotkeyGesture(HotkeyModifiers Modifiers, int VirtualKey)
{
    public const int VkSpace = 0x20;

    public static HotkeyGesture Default { get; } = new(HotkeyModifiers.Alt, VkSpace);

    /// <summary>Suggested replacements when the default is taken by another application.</summary>
    public static IReadOnlyList<HotkeyGesture> Alternatives { get; } = new[]
    {
        new HotkeyGesture(HotkeyModifiers.Control | HotkeyModifiers.Alt, VkSpace),
        new HotkeyGesture(HotkeyModifiers.Alt | HotkeyModifiers.Shift, VkSpace),
        new HotkeyGesture(HotkeyModifiers.Control | HotkeyModifiers.Shift, VkSpace),
        new HotkeyGesture(HotkeyModifiers.Windows | HotkeyModifiers.Alt, VkSpace),
    };

    private static readonly Dictionary<int, string> KeyNames = BuildKeyNames();
    private static readonly Dictionary<string, int> KeysByName =
        KeyNames.GroupBy(p => p.Value, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Key, StringComparer.OrdinalIgnoreCase);

    public bool IsValid => Modifiers != HotkeyModifiers.None && KeyNames.ContainsKey(VirtualKey);

    public override string ToString()
    {
        var parts = new List<string>(5);
        if (Modifiers.HasFlag(HotkeyModifiers.Control))
        {
            parts.Add("Ctrl");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Windows))
        {
            parts.Add("Win");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        parts.Add(KeyName(VirtualKey));
        return string.Join(" + ", parts);
    }

    public static string KeyName(int virtualKey) =>
        KeyNames.TryGetValue(virtualKey, out var name) ? name : "0x" + virtualKey.ToString("X2", CultureInfo.InvariantCulture);

    public static bool IsSupportedKey(int virtualKey) => KeyNames.ContainsKey(virtualKey);

    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var modifiers = HotkeyModifiers.None;
        int? key = null;
        foreach (var raw in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (raw.ToUpperInvariant())
            {
                case "CTRL" or "CONTROL":
                    modifiers |= HotkeyModifiers.Control;
                    break;
                case "ALT":
                    modifiers |= HotkeyModifiers.Alt;
                    break;
                case "SHIFT":
                    modifiers |= HotkeyModifiers.Shift;
                    break;
                case "WIN" or "WINDOWS":
                    modifiers |= HotkeyModifiers.Windows;
                    break;
                default:
                    if (key is not null || !KeysByName.TryGetValue(raw, out var vk))
                    {
                        return false;
                    }

                    key = vk;
                    break;
            }
        }

        if (key is null)
        {
            return false;
        }

        gesture = new HotkeyGesture(modifiers, key.Value);
        return gesture.IsValid;
    }

    private static Dictionary<int, string> BuildKeyNames()
    {
        var names = new Dictionary<int, string>
        {
            [0x08] = "Backspace", [0x09] = "Tab", [0x0D] = "Enter", [0x13] = "Pause", [0x20] = "Space",
            [0x21] = "PageUp", [0x22] = "PageDown", [0x23] = "End", [0x24] = "Home",
            [0x25] = "Left", [0x26] = "Up", [0x27] = "Right", [0x28] = "Down",
            [0x2D] = "Insert", [0x2E] = "Delete",
            [0xBA] = ";", [0xBB] = "=", [0xBC] = ",", [0xBD] = "-", [0xBE] = ".", [0xBF] = "/",
            [0xC0] = "`", [0xDB] = "[", [0xDC] = "\\", [0xDD] = "]", [0xDE] = "'",
        };
        for (var c = '0'; c <= '9'; c++)
        {
            names[c] = c.ToString();
        }

        for (var c = 'A'; c <= 'Z'; c++)
        {
            names[c] = c.ToString();
        }

        for (var i = 0; i <= 9; i++)
        {
            names[0x60 + i] = "Num" + i.ToString(CultureInfo.InvariantCulture);
        }

        for (var i = 1; i <= 24; i++)
        {
            names[0x6F + i] = "F" + i.ToString(CultureInfo.InvariantCulture);
        }

        return names;
    }
}
