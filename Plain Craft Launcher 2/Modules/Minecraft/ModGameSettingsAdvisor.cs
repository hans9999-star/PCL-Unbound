using PCL.Core.Utils.OS;

namespace PCL;

/// <summary>一条硬件适配建议。</summary>
internal sealed class SettingsSuggestion
{
    /// <summary>options.txt 里的键名（例如 renderDistance）。</summary>
    public string Key { get; init; } = "";

    /// <summary>供人看的名字（例如「渲染距离」）。</summary>
    public string Label { get; init; } = "";

    /// <summary>当前值（读不到时为 null）。</summary>
    public string? CurrentValue { get; init; }

    /// <summary>建议值。</summary>
    public string SuggestedValue { get; init; } = "";

    /// <summary>为什么这么建议 —— 必须写清楚，否则用户不知道该不该接受。</summary>
    public string Reason { get; init; } = "";

    /// <summary>是否默认勾选。影响明显且低风险的默认勾上。</summary>
    public bool DefaultChecked { get; init; } = true;

    public override string ToString() => $"{Label}: {CurrentValue ?? "(无)"} → {SuggestedValue}";
}

/// <summary>游戏内设置（options.txt）的硬件适配建议器。<br/>
///     分支说明：<br/>
///     - 只产出**建议**，不写文件 —— 是否采纳由用户决定，避免擅自改动玩家的配置。<br/>
///     - 规则按「显卡类型 + 显存 + 物理内存 + 分辨率」分档，每档给出可解释的理由。<br/>
///     - 全部是纯函数（输入硬件 + 当前 options），方便单独测试，不必启动游戏验证。
/// </summary>
internal static class ModGameSettingsAdvisor
{
    /// <summary>显卡类型，用于分档。</summary>
    internal enum GpuTier
    {
        /// <summary>核显（Intel HD/UHD/Iris/Arc、AMD Vega/Radeon Graphics 等）。</summary>
        Integrated,

        /// <summary>独显，显存 &lt; 4 GB。</summary>
        DedicatedLow,

        /// <summary>独显，显存 4..8 GB。</summary>
        DedicatedMid,

        /// <summary>独显，显存 &gt;= 8 GB。</summary>
        DedicatedHigh,

        /// <summary>认不出来。</summary>
        Unknown
    }

    /// <summary>
    ///     判断显卡档位。<br/>
    ///     分支说明：虚拟显示驱动（远程控制软件装的 IDD 适配器）不应参与判断 ——
    ///     它们没有 3D 能力，若按它们分档会得出荒谬的结论。
    /// </summary>
    internal static GpuTier ClassifyGpu(IReadOnlyList<HardwareInfo.GPUInfo>? gpus, out string primaryName)
    {
        primaryName = "";

        if (gpus is null || gpus.Count == 0) return GpuTier.Unknown;

        // 先用关键字排查虚拟显示设备
        static bool IsVirtual(string name) =>
            name.Contains("Virtual", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("IDD", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Remote", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Basic Render", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Mirror", StringComparison.OrdinalIgnoreCase);

        var real = gpus.Where(g => !string.IsNullOrWhiteSpace(g.Name) && !IsVirtual(g.Name)).ToList();
        if (real.Count == 0) return GpuTier.Unknown;

        // 有多少显存就算哪档：多显卡时取最强者，避免被弱卡拖低
        var best = real
            .OrderByDescending(g => IsIntegratedName(g.Name) ? 0 : 1)
            .ThenByDescending(g => g.Memory)
            .First();

        primaryName = best.Name;

        if (IsIntegratedName(best.Name)) return GpuTier.Integrated;

        // AdapterRAM 在部分驱动上会溢出/为 0，此时按未知显存处理成中档，避免给出过激建议
        if (best.Memory <= 0) return GpuTier.DedicatedMid;

        if (best.Memory < 4096) return GpuTier.DedicatedLow;
        if (best.Memory < 8192) return GpuTier.DedicatedMid;
        return GpuTier.DedicatedHigh;
    }

    private static bool IsIntegratedName(string name) =>
        name.Contains("Intel", StringComparison.OrdinalIgnoreCase) &&
        (name.Contains("Graphics", StringComparison.OrdinalIgnoreCase) ||
         name.Contains("HD", StringComparison.OrdinalIgnoreCase) ||
         name.Contains("UHD", StringComparison.OrdinalIgnoreCase) ||
         name.Contains("Iris", StringComparison.OrdinalIgnoreCase) ||
         name.Contains("Arc", StringComparison.OrdinalIgnoreCase))
        || name.Contains("Radeon(TM) Graphics", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Radeon Graphics", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Vega", StringComparison.OrdinalIgnoreCase) && name.Contains("Mobile", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Apple M", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    ///     根据硬件与当前设置产出建议。<br/>
    ///     只返回**确实需要改**的项：当前值已达标的不进列表。
    /// </summary>
    /// <param name="gpuTier">显卡档位。</param>
    /// <param name="gpuName">主显卡名（写进理由里）。</param>
    /// <param name="totalMemoryMb">物理内存（MiB）。</param>
    /// <param name="current">当前 options.txt 的键值（键名 → 原样字符串值）。</param>
    /// <param name="screenWidth">主屏宽度（用于判断 guiScale 是否过大），0 表示未知。</param>
    /// <param name="refreshRate">显示器刷新率（Hz），0 表示检测不到。</param>
    public static List<SettingsSuggestion> Build(
        GpuTier gpuTier,
        string gpuName,
        long totalMemoryMb,
        IReadOnlyDictionary<string, string> current,
        int screenWidth = 0,
        int refreshRate = 0)
    {
        var list = new List<SettingsSuggestion>();

        int GetInt(string key, int fallback)
        {
            if (!current.TryGetValue(key, out var raw)) return fallback;
            return int.TryParse(raw.Trim().Trim('"'), out var v) ? v : fallback;
        }

        string GetStr(string key) => current.TryGetValue(key, out var raw) ? raw.Trim().Trim('"') : "";

        var renderDistance = GetInt("renderDistance", -1);
        var simulationDistance = GetInt("simulationDistance", -1);
        var maxFps = GetInt("maxFps", -1);
        var guiScale = GetInt("guiScale", -1);
        var particles = GetStr("particles");
        var graphics = GetStr("graphicsPreset");
        var entityShadows = GetStr("entityShadows");
        var cloudRange = GetInt("cloudRange", -1);

        var lowRam = totalMemoryMb > 0 && totalMemoryMb < 8 * 1024;

        // ── 按显卡档位给渲染距离 ──
        var (rdMax, rdReason) = gpuTier switch
        {
            GpuTier.Integrated => ((int?)8, (string?)$"检测到核显（{gpuName}）：核显与系统共享内存，远距离区块会明显掉帧"),
            GpuTier.DedicatedLow => ((int?)10, (string?)$"显存较小的独显（{gpuName}）：降低渲染距离可减少显存压力"),
            GpuTier.DedicatedMid => ((int?)12, (string?)null),
            GpuTier.DedicatedHigh => ((int?)16, (string?)null),
            _ => ((int?)null, (string?)null)
        };
        if (rdReason is null && rdMax is not null && renderDistance > rdMax)
        {
            // 高配机不强制降，只在超过档位上限时才提示
            rdReason = $"{gpuName} 建议渲染距离不超过 {rdMax}，当前 {renderDistance} 可能带来负担";
        }
        if (lowRam)
        {
            rdMax = Math.Min(rdMax ?? 8, 8);
            rdReason = $"物理内存偏少（{totalMemoryMb / 1024.0:N1} GB），降低渲染距离可显著减少内存与 GC 压力";
        }
        if (rdMax is not null && renderDistance > rdMax)
        {
            list.Add(new SettingsSuggestion
            {
                Key = "renderDistance",
                Label = "渲染距离",
                CurrentValue = renderDistance.ToString(),
                SuggestedValue = rdMax.Value.ToString(),
                Reason = rdReason ?? "按当前硬件建议降低渲染距离",
                DefaultChecked = true
            });
        }

        // ── 模拟距离不应超过渲染距离 ──
        if (simulationDistance > 0 && rdMax is not null && simulationDistance > rdMax)
        {
            list.Add(new SettingsSuggestion
            {
                Key = "simulationDistance",
                Label = "模拟距离",
                CurrentValue = simulationDistance.ToString(),
                SuggestedValue = rdMax.Value.ToString(),
                Reason = "模拟距离超过渲染距离没有意义，还会额外消耗 CPU",
                DefaultChecked = true
            });
        }

        // ── 核显：图形预设 / 实体阴影 / 云 / 粒子 ──
        if (gpuTier == GpuTier.Integrated)
        {
            if (graphics is "fancy" or "fabulous")
            {
                list.Add(new SettingsSuggestion
                {
                    Key = "graphicsPreset",
                    Label = "图形预设",
                    CurrentValue = graphics,
                    SuggestedValue = "fast",
                    Reason = "核显上「高品质」会开启额外半透明渲染通道；「流畅」可省下明显开销",
                    DefaultChecked = true
                });
            }

            if (entityShadows.Equals("true", StringComparison.OrdinalIgnoreCase))
            {
                list.Add(new SettingsSuggestion
                {
                    Key = "entityShadows",
                    Label = "实体阴影",
                    CurrentValue = "true",
                    SuggestedValue = "false",
                    Reason = "实体阴影需要额外的阴影贴图通道，对核显负担较重",
                    DefaultChecked = true
                });
            }

            if (particles is "all")
            {
                list.Add(new SettingsSuggestion
                {
                    Key = "particles",
                    Label = "粒子效果",
                    CurrentValue = "all",
                    SuggestedValue = "decreased",
                    Reason = "大量粒子在核显上会造成瞬时掉帧（爆炸、下雨等场景）",
                    DefaultChecked = true
                });
            }

            if (cloudRange > 8)
            {
                list.Add(new SettingsSuggestion
                {
                    Key = "cloudRange",
                    Label = "云层距离",
                    CurrentValue = cloudRange.ToString(),
                    SuggestedValue = "8",
                    Reason = "云层是整屏半透明绘制，核显上开销跟屏幕像素数成正比",
                    DefaultChecked = true
                });
            }
        }

        // ── 帧率上限：按**真实刷新率**判断，不再硬编码 ──
        // 分支说明：
        // · 之前这里写死了「maxFps > 240 就建议 120」，理由是「拿不到刷新率」——
        //   那是错的，Win32_VideoController.CurrentRefreshRate 就能拿到。
        //   结果就是 165Hz 的屏幕也被建议降到 120，纯属瞎指挥。
        // · 阈值取 1.5 倍而不是 2 倍：165Hz 屏幕设 260 只有 1.58 倍，
        //   按 2 倍算就漏掉了 —— 而这种情况恰恰是最常见的浪费。
        //   1.5 倍以内不提示，留给「喜欢留点余量」的玩家。
        if (refreshRate > 0 && maxFps > refreshRate * 1.5)
        {
            // 建议值取刷新率本身：超过刷新率的帧看不到，只会白烧显卡。
            var suggested = refreshRate;
            list.Add(new SettingsSuggestion
            {
                Key = "maxFps",
                Label = "最大帧率",
                CurrentValue = maxFps.ToString(),
                SuggestedValue = suggested.ToString(),
                Reason = $"检测到显示器刷新率 {refreshRate} Hz，当前帧率上限 {maxFps} 约为它的 "
                         + $"{maxFps / (double)refreshRate:N1} 倍。超出的帧根本不会被显示出来，"
                         + "只会让显卡持续满载、发热和耗电都更高。",
                DefaultChecked = true
            });
        }

        // ── guiScale 过大：低分辨率下 UI 会吃掉不少填充率 ──
        if (guiScale > 3 && screenWidth > 0 && screenWidth <= 1920)
        {
            list.Add(new SettingsSuggestion
            {
                Key = "guiScale",
                Label = "界面缩放",
                CurrentValue = guiScale.ToString(),
                SuggestedValue = "3",
                Reason = $"屏幕宽度仅 {screenWidth}，界面缩放 {guiScale} 会让 UI 元素占据过多像素，影响渲染效率也挤压视野",
                DefaultChecked = false // UI 大小是主观偏好，默认不勾
            });
        }

        return list;
    }
}
