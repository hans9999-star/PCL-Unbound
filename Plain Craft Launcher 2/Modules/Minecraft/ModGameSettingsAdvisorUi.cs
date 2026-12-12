using System.IO;
using System.Text;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.Utils.OS;

namespace PCL;

/// <summary>
///     硬件适配建议的界面层：在启动前判断要不要弹窗、弹什么、以及把用户勾选的结果写回。<br/>
///     分支说明：<br/>
///     - 只在**启动之前**调用（游戏跑起来后 options.txt 会被占用）。<br/>
///     - 同一份建议只弹一次：把「实例路径 + 建议内容」的指纹记在配置里，
///       内容没变就不打扰用户；硬件或设置变了导致建议变化时会重新弹出。<br/>
///     - 用户可以直接取消，此时**什么都不写**。
/// </summary>
internal static class ModGameSettingsAdvisorUi
{
    /// <summary>
    ///     若有必要就弹出建议窗。<br/>
    ///     调用方负责判断配置开关；这里只做「该不该弹」与「弹什么」。
    /// </summary>
    public static void MaybeAdvise(McInstance? instance)
    {
        if (instance is null) return;

        try
        {
            // 先确保硬件信息已就绪（首次调用时可能还没收集过）
            if (HardwareInfo.GPUs.Count == 0) HardwareInfo.GetHardwareInfo();

            var tier = ModGameSettingsAdvisor.ClassifyGpu(HardwareInfo.GPUs, out var gpuName);
            var current = ModGameSettingsFile.Read(instance);
            var screenWidth = GetPrimaryScreenWidth();

            var suggestions = ModGameSettingsAdvisor.Build(
                tier, gpuName, HardwareInfo.SystemMemorySize, current, screenWidth, HardwareInfo.RefreshRate);

            if (suggestions.Count == 0)
            {
                ModBase.Log("[Settings] 当前设置与硬件匹配，无需建议", ModBase.LogLevel.Debug);
                return;
            }

            // 每个实例只提醒一次：只要给过建议就记下来，不管用户最后选了什么，
            // 之后同一实例不再打扰（想再看可以去设置页的卡片里点「重新检测」）。
            if (HasAdvised(instance))
            {
                ModBase.Log("[Settings] 该实例已提醒过设置建议，跳过", ModBase.LogLevel.Debug);
                return;
            }

            ModBase.Log($"[Settings] 生成 {suggestions.Count} 条硬件适配建议（{gpuName}）");

            // 关键：本方法由启动流程在**后台线程**调用，而 MyMsgBox 依赖主窗口的弹窗容器。
            // 在非 UI 线程上它会退化成老土的系统对话框，所以必须切到 UI 线程并等结果。
            List<SettingsSuggestion>? accepted = null;
            ModBase.RunInUiWait(() => accepted = ShowDialog(suggestions));

            // 无论用户选「全部应用」还是「跳过」，都标记为已提醒 —— 这就是「只提醒一次」。
            MarkAdvised(instance);

            if (accepted is null)
            {
                ModBase.Log("[Settings] 用户跳过了设置建议（该实例不再提醒）");
                return;
            }

            if (accepted.Count == 0) return;

            var changes = ModGameSettingsFile.ToChanges(accepted);
            var n = ModGameSettingsFile.Apply(instance, changes);
            ModBase.Log($"[Settings] 已应用 {n} 项设置建议");
            if (n > 0)
                HintService.Hint($"已按硬件优化 {n} 项游戏设置（原文件已备份）");
        }
        catch (Exception ex)
        {
            // 建议功能失败绝不能挡住启动
            ModBase.Log(ex, "[Settings] 生成设置建议失败，跳过", ModBase.LogLevel.Developer);
        }
    }

    /// <summary>用于记账的实例标识：优先用实例路径（唯一且稳定）。</summary>
    private static string InstanceKey(McInstance instance) =>
        string.IsNullOrWhiteSpace(instance.PathInstance) ? instance.Name : instance.PathInstance;

    /// <summary>该实例是否已经提醒过。</summary>
    private static bool HasAdvised(McInstance instance)
    {
        var key = InstanceKey(instance);
        if (string.IsNullOrWhiteSpace(key)) return false;

        return Config.Tool.GameSettingsAdviceSeen
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Contains(key, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>把实例记为「已提醒」。用换行分隔，方便人工查看与清理。</summary>
    private static void MarkAdvised(McInstance instance)
    {
        var key = InstanceKey(instance);
        if (string.IsNullOrWhiteSpace(key)) return;

        if (HasAdvised(instance)) return;

        var current = Config.Tool.GameSettingsAdviceSeen;
        Config.Tool.GameSettingsAdviceSeen =
            string.IsNullOrWhiteSpace(current) ? key : current.TrimEnd('\n') + "\n" + key;

        ModBase.Log($"[Settings] 已将实例记为「已提醒设置建议」：{key}", ModBase.LogLevel.Debug);
    }

    /// <summary>
    ///     清空「已提醒」记录 —— 供设置页的「重新检测」使用，
    ///     让当前实例下次启动时会重新给建议。
    /// </summary>
    public static void ResetAdvised(McInstance? instance)
    {
        if (instance is null)
        {
            Config.Tool.GameSettingsAdviceSeen = "";
            return;
        }

        var key = InstanceKey(instance);
        var rest = Config.Tool.GameSettingsAdviceSeen
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(k => !k.Equals(key, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        Config.Tool.GameSettingsAdviceSeen = string.Join("\n", rest);
        ModBase.Log("[Settings] 已清除该实例的「已提醒」记录");
    }

    private static int GetPrimaryScreenWidth()
    {
        try
        {
            return (int)System.Windows.SystemParameters.PrimaryScreenWidth;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    ///     弹出建议窗。<br/>
    ///     返回 null 表示用户取消（什么都不写）；返回列表表示要应用的建议。<br/>
    ///     分支说明：做成**一次总览**而不是逐条询问 —— 逐条弹 6 个框对玩家是折磨。
    ///     对话框支持 Markdown，所以能把每条的理由排版清楚。
    /// </summary>
    private static List<SettingsSuggestion>? ShowDialog(List<SettingsSuggestion> suggestions)
    {
        var markdown = new StringBuilder();
        markdown.AppendLine("### 按当前硬件，这些游戏设置可以优化");
        markdown.AppendLine();
        markdown.AppendLine("| 设置 | 当前 | 建议 |");
        markdown.AppendLine("|---|---|---|");
        foreach (var s in suggestions)
            markdown.AppendLine($"| {s.Label} | {s.CurrentValue ?? "未设置"} | **{s.SuggestedValue}** |");
        markdown.AppendLine();
        markdown.AppendLine("**为什么要改：**");
        markdown.AppendLine();
        foreach (var s in suggestions)
            markdown.AppendLine($"- **{s.Label}**：{s.Reason}");

        var result = ModMain.MyMsgBoxMarkdown(markdown.ToString(), "硬件适配建议",
            "全部应用", "跳过", forceWait: true);

        if (result != 1)
        {
            ModBase.Log("[Settings] 用户跳过了设置建议");
            return null;
        }

        return suggestions;
    }
}