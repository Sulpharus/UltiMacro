namespace UltiMacro.Input;

/// <summary>Key names ↔ Windows virtual keys ↔ USB HID usages.</summary>
public static class KeyMap
{
    public const int VkShift = 0x10, VkCtrl = 0x11, VkAlt = 0x12, VkWin = 0x5B, VkEnter = 0x0D;

    // First name listed for a virtual key is the one used when recording.
    private static readonly (string Name, int Vk)[] Named =
    {
        ("Ctrl", VkCtrl), ("Control", VkCtrl), ("Shift", VkShift), ("Alt", VkAlt), ("Win", VkWin),
        ("Enter", VkEnter), ("Return", VkEnter), ("Esc", 0x1B), ("Escape", 0x1B), ("Space", 0x20), ("Tab", 0x09),
        ("Backspace", 0x08), ("Delete", 0x2E), ("Del", 0x2E), ("Insert", 0x2D), ("Home", 0x24), ("End", 0x23),
        ("PageUp", 0x21), ("PageDown", 0x22), ("Up", 0x26), ("Down", 0x28), ("Left", 0x25), ("Right", 0x27),
        ("CapsLock", 0x14), ("PrintScreen", 0x2C), ("Pause", 0x13), ("Menu", 0x5D), ("NumLock", 0x90), ("ScrollLock", 0x91),
        ("Plus", 0xBB), ("Minus", 0xBD), ("Comma", 0xBC), ("Period", 0xBE),
        ("NumMultiply", 0x6A), ("NumAdd", 0x6B), ("NumSubtract", 0x6D), ("NumDecimal", 0x6E), ("NumDivide", 0x6F),
    };

    private static readonly Dictionary<string, int> NameToVk = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<int, string> VkToName = new();

    // Keys that carry the "extended" flag (E0 scan-code prefix).
    private static readonly HashSet<int> Extended = new()
    {
        0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, // navigation cluster
        0x5B, 0x5C, 0x5D, 0x6F, 0xA3, 0xA5,                         // Win, Menu, Num /, right Ctrl, right Alt
    };

    // PS/2 set-1 scan code → HID keyboard usage. Scan codes are physical positions, so this is layout-independent.
    private static readonly Dictionary<int, byte> ScanToUsage = new()
    {
        [0x01] = 0x29, [0x02] = 0x1E, [0x03] = 0x1F, [0x04] = 0x20, [0x05] = 0x21, [0x06] = 0x22, [0x07] = 0x23,
        [0x08] = 0x24, [0x09] = 0x25, [0x0A] = 0x26, [0x0B] = 0x27, [0x0C] = 0x2D, [0x0D] = 0x2E, [0x0E] = 0x2A,
        [0x0F] = 0x2B, [0x10] = 0x14, [0x11] = 0x1A, [0x12] = 0x08, [0x13] = 0x15, [0x14] = 0x17, [0x15] = 0x1C,
        [0x16] = 0x18, [0x17] = 0x0C, [0x18] = 0x12, [0x19] = 0x13, [0x1A] = 0x2F, [0x1B] = 0x30, [0x1C] = 0x28,
        [0x1D] = 0xE0, [0x1E] = 0x04, [0x1F] = 0x16, [0x20] = 0x07, [0x21] = 0x09, [0x22] = 0x0A, [0x23] = 0x0B,
        [0x24] = 0x0D, [0x25] = 0x0E, [0x26] = 0x0F, [0x27] = 0x33, [0x28] = 0x34, [0x29] = 0x35, [0x2A] = 0xE1,
        [0x2B] = 0x31, [0x2C] = 0x1D, [0x2D] = 0x1B, [0x2E] = 0x06, [0x2F] = 0x19, [0x30] = 0x05, [0x31] = 0x11,
        [0x32] = 0x10, [0x33] = 0x36, [0x34] = 0x37, [0x35] = 0x38, [0x36] = 0xE5, [0x37] = 0x55, [0x38] = 0xE2,
        [0x39] = 0x2C, [0x3A] = 0x39, [0x3B] = 0x3A, [0x3C] = 0x3B, [0x3D] = 0x3C, [0x3E] = 0x3D, [0x3F] = 0x3E,
        [0x40] = 0x3F, [0x41] = 0x40, [0x42] = 0x41, [0x43] = 0x42, [0x44] = 0x43, [0x45] = 0x53, [0x46] = 0x47,
        [0x47] = 0x5F, [0x48] = 0x60, [0x49] = 0x61, [0x4A] = 0x56, [0x4B] = 0x5C, [0x4C] = 0x5D, [0x4D] = 0x5E,
        [0x4E] = 0x57, [0x4F] = 0x59, [0x50] = 0x5A, [0x51] = 0x5B, [0x52] = 0x62, [0x53] = 0x63, [0x56] = 0x64,
        [0x57] = 0x44, [0x58] = 0x45,
    };

    private static readonly Dictionary<int, byte> ExtScanToUsage = new()
    {
        [0x1C] = 0x58, [0x1D] = 0xE4, [0x35] = 0x54, [0x38] = 0xE6, [0x47] = 0x4A, [0x48] = 0x52, [0x49] = 0x4B,
        [0x4B] = 0x50, [0x4D] = 0x4F, [0x4F] = 0x4D, [0x50] = 0x51, [0x51] = 0x4E, [0x52] = 0x49, [0x53] = 0x4C,
        [0x5B] = 0xE3, [0x5C] = 0xE7, [0x5D] = 0x65,
    };

    static KeyMap()
    {
        foreach (var (name, vk) in Named) Add(name, vk);
        for (char c = 'A'; c <= 'Z'; c++) Add(c.ToString(), c);
        for (char c = '0'; c <= '9'; c++) Add(c.ToString(), c);
        for (int i = 1; i <= 24; i++) Add("F" + i, 0x6F + i);
        for (int i = 0; i <= 9; i++) Add("Num" + i, 0x60 + i);
    }

    private static void Add(string name, int vk)
    {
        NameToVk[name] = vk;
        VkToName.TryAdd(vk, name);
    }

    public static bool IsModifier(int vk) => Normalize(vk) is VkShift or VkCtrl or VkAlt or VkWin;
    public static bool IsExtended(int vk) => Extended.Contains(vk);

    /// <summary>Folds left/right modifier variants onto the generic key.</summary>
    public static int Normalize(int vk) => vk switch
    {
        0xA0 or 0xA1 => VkShift,
        0xA2 or 0xA3 => VkCtrl,
        0xA4 or 0xA5 => VkAlt,
        0x5C => VkWin,
        _ => vk,
    };

    public static string? Name(int vk) => VkToName.GetValueOrDefault(Normalize(vk));

    /// <summary>Parses "Ctrl+Shift+A" into virtual keys in press order.</summary>
    public static bool TryParse(string? combo, out int[] vks)
    {
        vks = Array.Empty<int>();
        if (string.IsNullOrWhiteSpace(combo)) return false;
        var parts = combo.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var list = new List<int>(parts.Length);
        foreach (var p in parts)
        {
            if (!NameToVk.TryGetValue(p, out int vk)) return false;
            list.Add(vk);
        }
        vks = list.ToArray();
        return vks.Length > 0;
    }

    /// <summary>Formats modifiers plus one key in canonical order.</summary>
    public static string Format(IEnumerable<int> modifiers, int key)
    {
        var mods = modifiers.Select(Normalize).ToHashSet();
        var parts = new[] { VkCtrl, VkAlt, VkShift, VkWin }.Where(mods.Contains).Select(m => VkToName[m]).ToList();
        parts.Add(Name(key) ?? $"0x{key:X2}");
        return string.Join("+", parts);
    }

    /// <summary>HID keyboard usage for a virtual key under the current keyboard layout, or 0 if unmapped.</summary>
    public static byte ToHidUsage(int vk)
    {
        switch (vk)
        {
            case 0x2C: return 0x46; // PrintScreen
            case 0x13: return 0x48; // Pause
        }
        int scan = (int)(Native.MapVirtualKey((uint)vk, 0) & 0xFF);
        var table = IsExtended(vk) ? ExtScanToUsage : ScanToUsage;
        return table.GetValueOrDefault(scan);
    }
}
