namespace PCL;

/// <summary>
///     宏里的键名与虚拟键码互转。<br/>
///     分支说明：编辑器里只用**一个文本框**填写按键，组合键写成 <c>Ctrl+Shift+A</c> 这种形式 ——
///     比在面板里摆一堆修饰键复选框简单得多，也不容易填错。
///     中英文别名都认，另外允许直接写 <c>0x41</c> 这样的十六进制值兜底。
/// </summary>
internal static class ModMacroKeyMap
{
    private static readonly Dictionary<string, int> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["空格"] = 0x20, ["space"] = 0x20,
        ["回车"] = 0x0D, ["enter"] = 0x0D, ["return"] = 0x0D,
        ["esc"] = 0x1B, ["escape"] = 0x1B,
        ["tab"] = 0x09,
        ["backspace"] = 0x08, ["退格"] = 0x08,
        ["delete"] = 0x2E, ["del"] = 0x2E, ["删除键"] = 0x2E,
        ["insert"] = 0x2D,
        ["home"] = 0x24, ["end"] = 0x23,
        ["pageup"] = 0x21, ["pagedown"] = 0x22,
        ["上"] = 0x26, ["up"] = 0x26,
        ["下"] = 0x28, ["down"] = 0x28,
        ["左"] = 0x25, ["left"] = 0x25,
        ["右"] = 0x27, ["right"] = 0x27,
        ["shift"] = 0x10, ["ctrl"] = 0x11, ["control"] = 0x11, ["alt"] = 0x12,
        ["-"] = 0xBD, ["="] = 0xBB, ["["] = 0xDB, ["]"] = 0xDD,
        ["\\"] = 0xDC, [";"] = 0xBA, ["'"] = 0xDE, [","] = 0xBC, ["."] = 0xBE, ["/"] = 0xBF, ["`"] = 0xC0
    };

    private static readonly Dictionary<int, string> Display = new()
    {
        [0x20] = "空格", [0x0D] = "回车", [0x1B] = "Esc", [0x09] = "Tab",
        [0x08] = "Backspace", [0x2E] = "Delete", [0x10] = "Shift",
        [0x11] = "Ctrl", [0x12] = "Alt",
        [0x25] = "左", [0x26] = "上", [0x27] = "右", [0x28] = "下"
    };

    /// <summary>把虚拟键码转成可读名字。</summary>
    public static string Name(int vk)
    {
        if (Display.TryGetValue(vk, out var named)) return named;
        if (vk is >= 0x30 and <= 0x39) return ((char)vk).ToString();
        if (vk is >= 0x41 and <= 0x5A) return ((char)vk).ToString();
        if (vk is >= 0x70 and <= 0x7B) return $"F{vk - 0x6F}";
        return $"0x{vk:X2}";
    }

    /// <summary>把「Ctrl+Shift+A」这样的文本解析成主键与修饰键。</summary>
    public static bool TryParse(string? text, out int vk, out int[] modifiers)
    {
        vk = 0;
        modifiers = [];

        if (string.IsNullOrWhiteSpace(text)) return false;

        // 空段要**逐个判断**，不能用 RemoveEmptyEntries 一把抹掉：
        // 否则 "Ctrl+" 会退化成 ["Ctrl"]，被当成「单按 Ctrl 键」而静默通过 ——
        // 用户漏打主键时会存下一个错误的宏，却没有任何提示。
        var pieces = text.Split('+');
        var parts = new List<string>(pieces.Length);
        foreach (var piece in pieces)
        {
            var trimmed = piece.Trim();
            if (trimmed.Length == 0) return false;
            parts.Add(trimmed);
        }

        if (parts.Count == 0) return false;

        var mods = new List<int>();
        for (var i = 0; i < parts.Count - 1; i++)
        {
            if (!TryParseSingle(parts[i], out var m)) return false;
            // 只接受真正的修饰键，避免把「A+B」这种误解析成组合键
            if (m is not (0x10 or 0x11 or 0x12)) return false;
            mods.Add(m);
        }

        if (!TryParseSingle(parts[^1], out vk)) return false;

        modifiers = mods.Distinct().ToArray();
        return true;
    }

    /// <summary>把主键与修饰键还原成「Ctrl+Shift+A」形式。</summary>
    public static string Format(int vk, IReadOnlyList<int>? modifiers)
    {
        if (modifiers is null || modifiers.Count == 0) return Name(vk);
        return string.Join("+", modifiers.Select(Name)) + "+" + Name(vk);
    }

    private static bool TryParseSingle(string token, out int vk)
    {
        vk = 0;
        if (string.IsNullOrEmpty(token)) return false;

        if (token.Length == 1)
        {
            var ch = char.ToUpperInvariant(token[0]);
            if (ch is >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                vk = ch;
                return true;
            }
        }

        // F1..F12
        if (token.Length is 2 or 3 && (token[0] == 'F' || token[0] == 'f') &&
            int.TryParse(token[1..], out var fn) && fn is >= 1 and <= 12)
        {
            vk = 0x6F + fn;
            return true;
        }

        // 0x41 这样的十六进制兜底
        if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(token[2..], System.Globalization.NumberStyles.HexNumber, null, out var hex))
        {
            vk = hex;
            return true;
        }

        if (Named.TryGetValue(token, out var found))
        {
            vk = found;
            return true;
        }

        return false;
    }
}
