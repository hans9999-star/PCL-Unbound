using System.Windows;
using System.Windows.Input;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.Utils.OS;

namespace PCL;

/// <summary>
///     设置页「硬件适配建议」卡片的交互逻辑。<br/>
///     分支说明：卡片本身放在 PageSetupLaunch 里，逻辑拆到这个部分类，
///     避免把已经很长的 PageSetupLaunch.xaml.cs 继续撑大。
/// </summary>
public partial class PageSetupLaunch
{
    /// <summary>把配置与硬件信息刷到卡片上。</summary>
    private void RefreshAdvice()
    {
        try
        {
            CheckAdviceEnabled.Checked = Config.Tool.GameSettingsAdvice;

            // 硬件摘要
            if (HardwareInfo.GPUs.Count == 0) HardwareInfo.GetHardwareInfo();

            var tier = ModGameSettingsAdvisor.ClassifyGpu(HardwareInfo.GPUs, out var gpuName);
            LabAdviceGpu.Text = string.IsNullOrWhiteSpace(gpuName)
                ? Lang.Text("Setup.Launch.Advice.Gpu.Unknown")
                : Lang.Text("Setup.Launch.Advice.Gpu").Replace("%s", gpuName);

            LabAdviceMemory.Text = Lang.Text("Setup.Launch.Advice.Memory")
                .Replace("%s", (HardwareInfo.SystemMemorySize / 1024.0).ToString("N1"));

            LabAdviceTier.Text = Lang.Text("Setup.Launch.Advice.Tier").Replace("%s", TierName(tier));

            // 刷新率也显示出来：这样能一眼看出检测结果对不对，
            // 而不是只看到「建议把帧率上限降到 N」却不知道为什么是 N。
            LabAdviceRefresh.Text = HardwareInfo.RefreshRate > 0
                ? Lang.Text("Setup.Launch.Advice.RefreshRate")
                    .Replace("%s", HardwareInfo.RefreshRate.ToString())
                : Lang.Text("Setup.Launch.Advice.RefreshRate.Unknown");

            RefreshAdvicePreview(tier, gpuName);
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Settings] 刷新硬件建议卡片失败", ModBase.LogLevel.Developer);
        }
    }

    private static string TierName(ModGameSettingsAdvisor.GpuTier tier) => tier switch
    {
        ModGameSettingsAdvisor.GpuTier.Integrated => Lang.Text("Setup.Launch.Advice.Tier.Integrated"),
        ModGameSettingsAdvisor.GpuTier.DedicatedLow => Lang.Text("Setup.Launch.Advice.Tier.DedicatedLow"),
        ModGameSettingsAdvisor.GpuTier.DedicatedMid => Lang.Text("Setup.Launch.Advice.Tier.DedicatedMid"),
        ModGameSettingsAdvisor.GpuTier.DedicatedHigh => Lang.Text("Setup.Launch.Advice.Tier.DedicatedHigh"),
        _ => Lang.Text("Setup.Launch.Advice.Tier.Unknown")
    };

    /// <summary>
    ///     刷新建议预览。<br/>
    ///     分支说明：这里针对**当前选中的实例**算建议，因为不同实例的 options.txt 不同。
    ///     没有选中实例时给出提示，而不是显示一份假的建议。
    /// </summary>
    private void RefreshAdvicePreview(ModGameSettingsAdvisor.GpuTier tier, string gpuName)
    {
        var instance = ModInstanceList.McMcInstanceSelected;
        if (instance is null)
        {
            LabAdvicePreview.Text = Lang.Text("Setup.Launch.Advice.NoInstance");
            BtnAdviceApply.IsEnabled = false;
            return;
        }

        try
        {
            var current = ModGameSettingsFile.Read(instance);
            if (current.Count == 0)
            {
                // options.txt 还没生成（实例从没启动过），没有可比较的基准
                LabAdvicePreview.Text = Lang.Text("Setup.Launch.Advice.NoOptions");
                BtnAdviceApply.IsEnabled = false;
                return;
            }

            var suggestions = ModGameSettingsAdvisor.Build(
                tier, gpuName, HardwareInfo.SystemMemorySize, current,
                (int)System.Windows.SystemParameters.PrimaryScreenWidth, HardwareInfo.RefreshRate);

            if (suggestions.Count == 0)
            {
                LabAdvicePreview.Text = Lang.Text("Setup.Launch.Advice.AllGood");
                BtnAdviceApply.IsEnabled = false;
                return;
            }

            var text = string.Join("\n",
                suggestions.Select(s =>
                    $"· {s.Label}：{s.CurrentValue ?? "-"} → {s.SuggestedValue}"));
            LabAdvicePreview.Text = text;
            BtnAdviceApply.IsEnabled = true;
            BtnAdviceApply.Tag = suggestions;   // 点按钮时直接用这份，避免重新算一遍
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Settings] 计算建议预览失败", ModBase.LogLevel.Developer);
            LabAdvicePreview.Text = Lang.Text("Setup.Launch.Advice.Failed");
            BtnAdviceApply.IsEnabled = false;
        }
    }

    /// <summary>点「应用建议」：把预览里的建议写进当前实例的 options.txt。</summary>
    private void BtnAdviceApply_Click(object sender, MouseButtonEventArgs e)
    {
        if (BtnAdviceApply.Tag is not List<SettingsSuggestion> suggestions || suggestions.Count == 0)
            return;

        var instance = ModInstanceList.McMcInstanceSelected;
        if (instance is null) return;

        var detail = string.Join("\n", suggestions.Select(s => $"· {s.Label}：{s.SuggestedValue}"));
        if (ModMain.MyMsgBox(
                Lang.Text("Setup.Launch.Advice.Confirm").Replace("%s", detail),
                Lang.Text("Setup.Launch.Advice.Title"),
                Lang.Text("Common.Action.Confirm"),
                Lang.Text("Common.Action.Cancel")) != 1)
            return;

        var n = ModGameSettingsFile.Apply(instance, ModGameSettingsFile.ToChanges(suggestions));
        if (n > 0)
        {
            HintService.Hint(Lang.Text("Setup.Launch.Advice.Applied").Replace("%s", n.ToString()));
            ModBase.Log($"[Settings] 从设置页应用了 {n} 项优化");
        }
        else
        {
            HintService.Hint(Lang.Text("Setup.Launch.Advice.NothingApplied"));
        }

        RefreshAdvice();   // 重新预览，应用过的项会消失
    }

    /// <summary>
    ///     点「重新检测」：重读硬件与 options.txt，并清除「已提醒」记录 ——
    ///     这样当前实例下次启动时会重新给出建议（否则已经提醒过的实例不会再弹）。
    /// </summary>
    private void BtnAdviceRefresh_Click(object sender, MouseButtonEventArgs e)
    {
        HardwareInfo.GetHardwareInfo();
        ModGameSettingsAdvisorUi.ResetAdvised(ModInstanceList.McMcInstanceSelected);
        RefreshAdvice();
        HintService.Hint(Lang.Text("Setup.Launch.Advice.Refreshed"));
    }
}
