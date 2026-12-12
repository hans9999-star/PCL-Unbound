using System.IO;

namespace PCL;

/// <summary>
///     options.txt 的安全读写。<br/>
///     分支说明：<br/>
///     - **只改白名单里的键**，其它行原样保留（玩家的大量设置不能被我们弄丢）。<br/>
///     - 改之前**先备份**成 <c>options.txt.pclbackup</c>，出问题可以还原。<br/>
///     - 保留原有的行序与换行风格；键不存在时追加到末尾。<br/>
///     - 游戏运行时不能写（文件被占用），所以只在启动**之前**调用。
/// </summary>
internal static class ModGameSettingsFile
{
    /// <summary>允许我们修改的键（其余一律不碰）。</summary>
    private static readonly HashSet<string> EditableKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "renderDistance",
        "simulationDistance",
        "graphicsPreset",
        "particles",
        "entityShadows",
        "maxFps",
        "guiScale",
        "cloudRange",
        "enableVsync",
        "biomeBlendRadius",
        "entityDistanceScaling",
        "mipmapLevels",
        "ao",
        "bobView",
        "screenEffectScale"
    };

    /// <summary>options.txt 的完整路径。</summary>
    public static string GetPath(McInstance? instance) =>
        instance is null ? "" : Path.Combine(instance.PathIndie, "options.txt");

    // 下面两个按路径的公开重载把核心逻辑与 McInstance 解耦，便于单独测试。
    /// <summary>按 options.txt 的完整路径读取。</summary>
    public static Dictionary<string, string> ReadByPath(string? path) => ReadCore(path);

    /// <summary>按 options.txt 的完整路径写入。</summary>
    public static int ApplyByPath(string? path, IReadOnlyDictionary<string, string> changes) =>
        ApplyCore(path, changes);

    /// <summary>
    ///     读取 key → 原样字符串值（已去掉引号与首尾空白）。<br/>
    ///     文件不存在时返回空字典，不抛异常。
    /// </summary>
    public static Dictionary<string, string> Read(McInstance? instance) => ReadCore(GetPath(instance));

    private static Dictionary<string, string> ReadCore(string? path)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return result;

            foreach (var line in File.ReadAllLines(path))
            {
                var idx = line.IndexOf(':');
                if (idx <= 0) continue;

                var key = line[..idx].Trim();
                var value = line[(idx + 1)..].Trim().Trim('"');
                if (key.Length == 0) continue;

                result[key] = value;
            }
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Settings] 读取 options.txt 失败", ModBase.LogLevel.Developer);
        }

        return result;
    }

    /// <summary>
    ///     把若干修改写入 options.txt。<br/>
    ///     只处理 <see cref="EditableKeys" /> 里的键；写入前会备份原文件。
    /// </summary>
    /// <returns>实际改动的键数量；文件不存在或失败时返回 0。</returns>
    public static int Apply(McInstance? instance, IReadOnlyDictionary<string, string> changes) =>
        ApplyCore(GetPath(instance), changes);

    private static int ApplyCore(string? path, IReadOnlyDictionary<string, string> changes)
    {
        var changed = 0;
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                ModBase.Log("[Settings] options.txt 不存在，跳过写入", ModBase.LogLevel.Debug);
                return 0;
            }

            // 先备份：只保留一份，反复启动不会堆出一堆备份文件
            var backup = path + ".pclbackup";
            try
            {
                File.Copy(path, backup, overwrite: true);
            }
            catch (Exception ex)
            {
                ModBase.Log(ex, "[Settings] 备份 options.txt 失败", ModBase.LogLevel.Developer);
            }

            // 探测原文件的换行风格，写回时保持一致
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
                if (!EditableKeys.Contains(key)) continue;          // 白名单之外，绝不碰
                if (!changes.TryGetValue(key, out var newValue)) continue;
                if (touched.Contains(key)) continue;                 // 重复键只改第一次

                var oldValue = line[(idx + 1)..].Trim();
                // 保持原有的引号风格：原值是带引号的字符串（如 "custom"）就继续带引号
                var quoted = oldValue.StartsWith('"');
                var formatted = Format(newValue, quoted);

                if (oldValue == formatted) { touched.Add(key); continue; }

                lines[i] = key + ":" + formatted;
                touched.Add(key);
                changed++;
                ModBase.Log($"[Settings] {key}: {oldValue} → {formatted}");
            }

            // 文件里没有的键：追加到末尾（并保持引号风格由值本身决定）
            foreach (var (key, value) in changes)
            {
                if (touched.Contains(key)) continue;
                if (!EditableKeys.Contains(key)) continue;

                // 新键按「看起来像字符串」来决定是否加引号
                var needQuote = value.Length == 0 || !IsNumericOrBool(value);
                lines.Add(key + ":" + Format(value, needQuote));
                changed++;
                ModBase.Log($"[Settings] 新增 {key}:{Format(value, needQuote)}");
            }

            if (changed > 0)
            {
                File.WriteAllText(path, string.Join(newline, lines));
                ModBase.Log($"[Settings] 已写入 options.txt（{changed} 项），备份在 {Path.GetFileName(backup)}");
            }

            return changed;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Settings] 写入 options.txt 失败", ModBase.LogLevel.Hint);
            return changed;
        }
    }

    private static string Format(string value, bool quoted) =>
        quoted ? $"\"{value}\"" : value;

    private static bool IsNumericOrBool(string value) =>
        bool.TryParse(value, out _) ||
        double.TryParse(value, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out _);

    /// <summary>把建议列表转成可以直接交给 <see cref="Apply" /> 的字典。</summary>
    public static Dictionary<string, string> ToChanges(IEnumerable<SettingsSuggestion> suggestions) =>
        suggestions
            .GroupBy(s => s.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().SuggestedValue, StringComparer.OrdinalIgnoreCase);
}
