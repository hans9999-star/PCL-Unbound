using System.IO;

namespace PCL;

/// <summary>
///     Minecraft 按键绑定（options.txt 里的 <c>key_*</c> 行）的读取与修改。<br/>
///     分支说明：<br/>
///     - options.txt 里每个按键是一行 <c>key_jump:space</c> 这样的形式；<br/>
///     - 键名（key_*）是 Minecraft 内部标识，显示名走本地化表；表里没有的键回退成键名本身，
///       这样模组新增的按键也能正常显示与修改；<br/>
///     - 写之前备份成 <c>options.txt.pclbackup</c>，与其它游戏设置写入保持一致；<br/>
///     - 游戏运行时文件被占用，写会失败，调用方需提示用户先关游戏。
/// </summary>
internal static class ModKeyBinding
{
    /// <summary>一个按键绑定。</summary>
    public sealed class Binding
    {
        /// <summary>options.txt 里的键名，例如 key_jump。</summary>
        public string Key { get; init; } = "";

        /// <summary>当前绑定的按键值，例如 space / key.keyboard.unknown。</summary>
        public string Value { get; set; } = "";

        /// <summary>游戏内默认值（我们不知道默认值，这里留空，仅用于显示是否被改过）。</summary>
        public string Original { get; init; } = "";

        /// <summary>是否被用户改过。</summary>
        public bool IsChanged => !string.Equals(Value, Original, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     从 options.txt 读出全部按键绑定。<br/>
    ///     返回按游戏内顺序（即文件中的出现顺序）；文件不存在时返回空列表。
    /// </summary>
    public static List<Binding> Read(McInstance? instance)
    {
        var result = new List<Binding>();
        try
        {
            var path = ModGameSettingsFile.GetPath(instance);
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return result;

            foreach (var line in File.ReadAllLines(path))
            {
                var idx = line.IndexOf(':');
                if (idx <= 0) continue;

                var key = line[..idx].Trim();
                if (!key.StartsWith("key_", StringComparison.OrdinalIgnoreCase)) continue;

                var value = line[(idx + 1)..].Trim().Trim('"');
                result.Add(new Binding { Key = key, Value = value, Original = value });
            }
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[KeyBind] 读取按键绑定失败", ModBase.LogLevel.Developer);
        }

        return result;
    }

    /// <summary>
    ///     把若干按键绑定写入 options.txt（键名 → 新值）。<br/>
    ///     只改 <c>key_*</c> 行，其它内容原样保留；写前备份。
    /// </summary>
    /// <returns>实际修改的行数；失败返回 0。</returns>
    public static int Write(McInstance? instance, IReadOnlyDictionary<string, string> changes)
    {
        var changed = 0;
        try
        {
            var path = ModGameSettingsFile.GetPath(instance);
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                ModBase.Log("[KeyBind] options.txt 不存在，无法写入按键", ModBase.LogLevel.Hint);
                return 0;
            }

            // 备份（与其它设置写入共用同一个备份文件，避免堆一堆）
            try
            {
                File.Copy(path, path + ".pclbackup", overwrite: true);
            }
            catch (Exception ex)
            {
                ModBase.Log(ex, "[KeyBind] 备份 options.txt 失败", ModBase.LogLevel.Developer);
            }

            var raw = File.ReadAllText(path);
            var newline = raw.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var lines = raw.Replace("\r\n", "\n").Split('\n').ToList();
            var touched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                var idx = line.IndexOf(':');
                if (idx <= 0) continue;

                var key = line[..idx].Trim();
                if (!key.StartsWith("key_", StringComparison.OrdinalIgnoreCase)) continue;
                if (!changes.TryGetValue(key, out var newValue)) continue;
                if (touched.Contains(key)) continue;

                var oldValue = line[(idx + 1)..].Trim();
                if (oldValue == newValue)
                {
                    touched.Add(key);
                    continue;
                }

                lines[i] = key + ":" + newValue;
                touched.Add(key);
                changed++;
                ModBase.Log($"[KeyBind] {key}: {oldValue} → {newValue}");
            }

            if (changed > 0)
            {
                File.WriteAllText(path, string.Join(newline, lines));
                ModBase.Log($"[KeyBind] 已写入 {changed} 项按键绑定");
            }

            return changed;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[KeyBind] 写入按键绑定失败（游戏可能正在运行）", ModBase.LogLevel.Hint);
            return changed;
        }
    }
}
