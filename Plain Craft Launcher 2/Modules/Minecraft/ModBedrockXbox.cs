using Microsoft.Win32;

namespace PCL;

/// <summary>
///     系统级 Xbox 账号信息。<br/>
///     分支说明：基岩版（Windows 版）读取的是 **Windows 系统级 Xbox 账号**，
///     不是启动器自己的登录态。所以启动器只要读这个账号，显示的就是游戏真正会用的账号 ——
///     两者是同一份数据，不需要「把登录传递进游戏」。
/// </summary>
internal sealed class BedrockXboxAccount
{
    /// <summary>XUID（Xbox 用户 ID），未登录时为空。</summary>
    public string Xuid { get; init; } = "";

    /// <summary>传统 Gamertag。</summary>
    public string Gamertag { get; init; } = "";

    /// <summary>现代 Gamertag（不带后缀）。</summary>
    public string ModernGamertag { get; init; } = "";

    /// <summary>唯一 Gamertag（带 #后缀）。</summary>
    public string UniqueGamertag { get; init; } = "";

    /// <summary>微软账号邮箱。</summary>
    public string Email { get; init; } = "";

    /// <summary>年龄组（Adult / Child 等）。</summary>
    public string AgeGroup { get; init; } = "";

    /// <summary>是否确实登录过。</summary>
    public bool IsSignedIn { get; init; }

    /// <summary>优先显示的 Gamertag。</summary>
    public string DisplayGamertag =>
        !string.IsNullOrWhiteSpace(UniqueGamertag) ? UniqueGamertag :
        !string.IsNullOrWhiteSpace(ModernGamertag) ? ModernGamertag :
        Gamertag;
}

/// <summary>
///     基岩版正版登录状态检测。<br/>
///     分支说明：<br/>
///     · 基岩版使用 **Windows 系统级 Xbox 账号**，账号信息存在
///       <c>HKCU\Software\Microsoft\XboxLive</c> 注册表里（Xuid / Gamertag / 邮箱等）。<br/>
///     · 这里只做**读取与引导**：不创建账号、不模拟登录、不绕过验证。
///       真正的登录交给 Windows / Xbox 应用完成，这也是基岩版官方的账号体系。<br/>
///     · 未登录时提供两个引导入口：打开 Xbox 应用、打开 Windows 账户设置。
/// </summary>
internal static class ModBedrockXbox
{
    private const string XboxLiveRegistryPath = @"Software\Microsoft\XboxLive";

    /// <summary>Xbox 应用的 AUMID（用于启动登录界面）。</summary>
    private const string XboxAppAumid = "Microsoft.GamingApp_8wekyb3d8bbwe!Microsoft.Xbox.App";

    /// <summary>
    ///     读取系统级 Xbox 账号。<br/>
    ///     未登录、或注册表不可读时返回 null。
    /// </summary>
    public static BedrockXboxAccount? GetAccount()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(XboxLiveRegistryPath);
            if (key is null) return null;

            var xuid = key.GetValue("Xuid") as string ?? "";
            var gamertag = key.GetValue("Gamertag") as string ?? "";
            var modern = key.GetValue("ModernGamertag") as string ?? "";
            var unique = key.GetValue("UniqueModernGamertag") as string ?? "";
            var email = key.GetValue("UserName") as string ?? "";
            var age = key.GetValue("AgeGroup") as string ?? "";

            // 分支说明：没有 Xuid 说明没登录过（或已退出登录）
            if (string.IsNullOrWhiteSpace(xuid)) return null;

            return new BedrockXboxAccount
            {
                Xuid = xuid,
                Gamertag = gamertag,
                ModernGamertag = modern,
                UniqueGamertag = unique,
                Email = email,
                AgeGroup = age,
                IsSignedIn = true
            };
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 读取 Xbox 账号失败", ModBase.LogLevel.Developer);
            return null;
        }
    }

    /// <summary>
    ///     打开 Xbox 应用（用于登录 / 切换账号）。<br/>
    ///     分支说明：基岩版的 Xbox 登录由系统 / Xbox 应用完成，
    ///     启动器只负责把用户引到正确的地方，不代替它登录。
    /// </summary>
    public static void OpenXboxApp()
    {
        try
        {
            ModBase.Log("[Bedrock] 打开 Xbox 应用进行账号登录");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"shell:appsFolder\\{XboxAppAumid}",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 打开 Xbox 应用失败", ModBase.LogLevel.Hint);
        }
    }

    /// <summary>打开 Windows 的账户设置页（账户不存在时的备选入口）。</summary>
    public static void OpenWindowsAccountSettings()
    {
        try
        {
            ModBase.Log("[Bedrock] 打开 Windows 账户设置");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "ms-settings:accounts",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 打开 Windows 账户设置失败", ModBase.LogLevel.Hint);
        }
    }
}
