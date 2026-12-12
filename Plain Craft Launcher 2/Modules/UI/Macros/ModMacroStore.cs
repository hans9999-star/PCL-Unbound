using System.IO;
using System.Text.Json;

namespace PCL;

/// <summary>宏中的一个动作类型。</summary>
internal enum MacroStepKind
{
    /// <summary>敲一下某个键。</summary>
    Key,

    /// <summary>组合键（修饰键 + 主键）。</summary>
    Combo,

    /// <summary>按住某个键若干毫秒再松开（长按）。</summary>
    KeyHold,

    /// <summary>按住修饰键 + 主键若干毫秒再松开（组合长按，例如按住 Shift 再长按某键）。</summary>
    ComboHold,

    /// <summary>鼠标点击（在当前位置）。</summary>
    MouseClick,

    /// <summary>按住鼠标键若干毫秒再松开（长按鼠标）。</summary>
    MouseHold,

    /// <summary>鼠标相对移动（拖动视角 / 拖动鼠标）。</summary>
    MouseMove,

    /// <summary>滚轮滚动。</summary>
    Wheel,

    /// <summary>等待若干毫秒。</summary>
    Delay,

    /// <summary>输入一段文本（支持中文）。</summary>
    Text
}

/// <summary>宏中的单个动作。</summary>
internal sealed class MacroStep
{
    public MacroStepKind Kind { get; set; } = MacroStepKind.Key;

    /// <summary>Key 用：虚拟键码。</summary>
    public int Vk { get; set; }

    /// <summary>Combo 用：修饰键虚拟键码。</summary>
    public int[] Modifiers { get; set; } = [];

    /// <summary>MouseClick 用：0=左键 1=右键 2=中键。</summary>
    public int Button { get; set; }

    /// <summary>Wheel 用：滚动格数，正数向上。</summary>
    public int Notches { get; set; }

    /// <summary>Delay 用：等待毫秒数。</summary>
    public int DelayMs { get; set; } = 100;

    /// <summary>KeyHold / MouseHold 用：按住的毫秒数。</summary>
    public int HoldMs { get; set; } = 200;

    /// <summary>MouseMove 用：相对水平位移。</summary>
    public int Dx { get; set; }

    /// <summary>MouseMove 用：相对垂直位移。</summary>
    public int Dy { get; set; }

    /// <summary>Text 用：要输入的文本。</summary>
    public string Text { get; set; } = "";

    /// <summary>一句话描述，供界面展示。</summary>
    public string Describe()
    {
        return Kind switch
        {
            MacroStepKind.Key => $"按键 {DescribeVk(Vk)}",
            MacroStepKind.Combo => $"组合 {string.Join("+", Modifiers.Select(DescribeVk))}+{DescribeVk(Vk)}",
            MacroStepKind.KeyHold => $"按住 {DescribeVk(Vk)} {HoldMs} 毫秒",
            MacroStepKind.ComboHold => $"按住 {string.Join("+", Modifiers.Select(DescribeVk))}+{DescribeVk(Vk)} {HoldMs} 毫秒",
            MacroStepKind.MouseClick => Button switch
            {
                1 => "鼠标右键",
                2 => "鼠标中键",
                _ => "鼠标左键"
            },
            MacroStepKind.MouseHold => Button switch
            {
                1 => $"按住鼠标右键 {HoldMs} 毫秒",
                2 => $"按住鼠标中键 {HoldMs} 毫秒",
                _ => $"按住鼠标左键 {HoldMs} 毫秒"
            },
            MacroStepKind.MouseMove => $"鼠标移动 ({Dx:+0;-0;0}, {Dy:+0;-0;0})",
            MacroStepKind.Wheel => Notches >= 0 ? $"滚轮向上 {Notches} 格" : $"滚轮向下 {-Notches} 格",
            MacroStepKind.Delay => $"等待 {DelayMs} 毫秒",
            MacroStepKind.Text => $"输入「{Text}」",
            _ => Kind.ToString()
        };
    }

    private static string DescribeVk(int vk)
    {
        if (vk is >= 0x30 and <= 0x39) return ((char)vk).ToString();
        if (vk is >= 0x41 and <= 0x5A) return ((char)vk).ToString();
        return vk switch
        {
            0x10 => "Shift",
            0x11 => "Ctrl",
            0x12 => "Alt",
            0x20 => "空格",
            0x0D => "回车",
            0x1B => "Esc",
            0x09 => "Tab",
            0x08 => "Backspace",
            0x25 => "←",
            0x26 => "↑",
            0x27 => "→",
            0x28 => "↓",
            >= 0x70 and <= 0x7B => $"F{vk - 0x6F}",
            _ => $"0x{vk:X2}"
        };
    }
}

/// <summary>一个自定义宏。</summary>
internal sealed class MacroDefinition
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];

    public string Name { get; set; } = "新宏";

    public List<MacroStep> Steps { get; set; } = [];

    /// <summary>重复次数；<see cref="Loop" /> 为 true 时忽略。</summary>
    public int RepeatCount { get; set; } = 1;

    /// <summary>是否反复执行直到手动停止。</summary>
    public bool Loop { get; set; }

    /// <summary>循环每轮之间的间隔（毫秒）。</summary>
    public int LoopIntervalMs { get; set; } = 200;

    /// <summary>供界面展示的摘要，例如「5 步 · 重复 3 次」。</summary>
    public string Summary =>
        $"{Steps.Count} 步 · " + (Loop ? "循环直到停止" : RepeatCount > 1 ? $"重复 {RepeatCount} 次" : "执行一次");
}

/// <summary>
///     自定义宏的存取。<br/>
///     分支说明：宏是「用户自己攒出来的一串动作」，结构比普通配置项复杂得多，
///     因此单独存成一个 JSON 文件，而不是塞进 Config 的 ConfigItem 体系里 ——
///     后者每加一个字段都要走一遍配置迁移，不适合这种可变长度的列表。
///     文件位置跟随项目既有约定（与日志同级的 PCL 数据目录）。
/// </summary>
internal static class ModMacroStore
{
    private static readonly string FilePath =
        Path.Combine(ModBase.exePath, "PCL", "Macros.json");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,

        // 让反序列化尊重可空性标注：手改坏的 JSON（例如 "Steps": null）会直接抛错，
        // 从而走下面的「损坏文件」分支退回空列表，而不是把一个 Steps 为 null 的宏
        // 放进内存 —— 那样会在点执行时才炸出 NullReferenceException。
        RespectNullableAnnotations = true
    };

    private static List<MacroDefinition>? _macros;

    /// <summary>全部宏，按添加顺序。首次访问时自动读盘。</summary>
    public static List<MacroDefinition> All
    {
        get
        {
            if (_macros is null) Load();
            return _macros!;
        }
    }

    public static void Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                _macros = [];
                return;
            }

            var json = File.ReadAllText(FilePath);
            _macros = JsonSerializer.Deserialize<List<MacroDefinition>>(json, Options) ?? [];
            ModBase.Log($"[Macro] 已载入 {_macros.Count} 个自定义宏");
        }
        catch (Exception ex)
        {
            // 文件损坏时不要让面板打不开：退回空列表，并把坏文件挪开留证
            ModBase.Log(ex, "[Macro] 读取自定义宏失败，将使用空列表", ModBase.LogLevel.Hint);
            _macros = [];
            try
            {
                File.Move(FilePath, FilePath + ".broken", overwrite: true);
            }
            catch
            {
                // 挪不动就算了
            }
        }
    }

    public static void Save()
    {
        try
        {
            var folder = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

            File.WriteAllText(FilePath, JsonSerializer.Serialize(All, Options));
            ModBase.Log($"[Macro] 已保存 {All.Count} 个自定义宏", ModBase.LogLevel.Debug);
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Macro] 保存自定义宏失败", ModBase.LogLevel.Hint);
        }
    }

    public static void AddOrUpdate(MacroDefinition macro)
    {
        var index = All.FindIndex(m => m.Id == macro.Id);
        if (index >= 0) All[index] = macro;
        else All.Add(macro);
        Save();
    }

    public static void Remove(string id)
    {
        All.RemoveAll(m => m.Id == id);
        Save();
    }

    /// <summary>移动顺序，<paramref name="delta" /> 为 -1 向前、+1 向后。</summary>
    public static void Move(string id, int delta)
    {
        var index = All.FindIndex(m => m.Id == id);
        if (index < 0) return;

        var target = index + delta;
        if (target < 0 || target >= All.Count) return;

        (All[index], All[target]) = (All[target], All[index]);
        Save();
    }
}
