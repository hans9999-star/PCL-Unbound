using System.Diagnostics;
using System.IO;
using System.Xml;

namespace PCL;

/// <summary>
///     基岩版多实例共存的「重打包」实现。<br/>
///     分支说明：<br/>
///     · UWP 规则下同一包家族只能装一个版本，所以多版本共存必须**改包身份**：<br/>
///       解包 → 改 AppxManifest 的 Identity（包名 + Publisher）→ 重打包 → 自签名。<br/>
///     · 改 Publisher 是必须的 —— 签名证书的 Subject 必须与 Manifest 的 Publisher 一致，
///       否则签名验证不过。代价是包家族变了。<br/>
///     · **这里不修改游戏的任何授权验证逻辑**。重打包产物就是普通安装包，
///       能否游玩由游戏自身验证决定。Xbox 授权绑定原始包家族，
///       所以重打包实例可能无法通过正版验证 —— 这是该技术路线的客观限制。<br/>
///     · 证书要求：签名证书必须已安装且被系统信任（受信任根存储），否则侧载安装会失败。
/// </summary>
internal static class ModBedrockRepack
{
    /// <summary>用于签名的证书指纹（CN=hans，已存在于受信任根）。</summary>
    private const string SignCertThumbprint = "6387D63CED6D8E5D4EF6B2A1CBBF0B0F7D353F2B";

    /// <summary>签名证书的 Subject，必须与 Manifest 的 Publisher 完全一致。</summary>
    private const string SignCertSubject = "CN=hans";

    /// <summary>重打包工作目录（每次重建，避免残留）。</summary>
    private static string WorkDir => Path.Combine(ModBase.pathTemp, "BedrockRepack");

    /// <summary>
    ///     把一个已下载的基岩版包重打包为「独立实例」。<br/>
    ///     返回新的 .msix 路径；失败返回 null。
    /// </summary>
    /// <param name="sourcePackage">已下载的 .appx / .msix 文件。</param>
    /// <param name="instanceName">实例名的后缀标识（用于生成唯一的包名）。</param>
    /// <param name="progress">进度回调（文字描述）。</param>
    public static async Task<string?> RepackAsInstanceAsync(
        string sourcePackage, string instanceName, Action<string>? progress = null)
    {
        try
        {
            if (!File.Exists(sourcePackage))
            {
                ModBase.Log("[Bedrock] 重打包失败：源包不存在", ModBase.LogLevel.Hint);
                return null;
            }

            // 分支说明：只有 ZIP 格式的包（.appx / .msix）才能被 MakeAppx 解包。
            // GDK 版本下载到的是 .msixvc —— 微软加密容器，MakeAppx 会报
            // "zip archive is missing the end of central directory marker"，无法处理。
            if (!IsZipPackage(sourcePackage))
            {
                ModBase.Log("[Bedrock] 重打包失败：该包是加密容器（.msixvc），无法解包。" +
                            "只有 .appx/.msix（UWP 版）支持重打包。", ModBase.LogLevel.Hint);
                return null;
            }

            var makeappx = FindSdkTool("makeappx.exe");
            var signtool = FindSdkTool("signtool.exe");
            if (makeappx is null || signtool is null)
            {
                ModBase.Log("[Bedrock] 重打包失败：未找到 MakeAppx / signtool（需要 Windows SDK）", ModBase.LogLevel.Hint);
                return null;
            }

            // 清理并准备工作目录
            if (Directory.Exists(WorkDir)) Directory.Delete(WorkDir, true);
            var unpackDir = Path.Combine(WorkDir, "unpacked");
            Directory.CreateDirectory(unpackDir);

            // ① 解包
            progress?.Invoke("解包安装包…");
            if (!await RunToolAsync(makeappx, $"unpack /p \"{sourcePackage}\" /d \"{unpackDir}\" /o").ConfigureAwait(false))
            {
                ModBase.Log("[Bedrock] 重打包失败：解包失败", ModBase.LogLevel.Hint);
                return null;
            }

            // ② 改 Manifest 的 Identity
            progress?.Invoke("改写包身份…");
            var manifestPath = Path.Combine(unpackDir, "AppxManifest.xml");
            if (!File.Exists(manifestPath))
            {
                ModBase.Log("[Bedrock] 重打包失败：解包后找不到 AppxManifest.xml", ModBase.LogLevel.Hint);
                return null;
            }

            var safeSuffix = SanitizeName(instanceName);
            var newPackageName = $"Microsoft.MinecraftUWP.Inst{safeSuffix}";

            if (!RewriteIdentity(manifestPath, newPackageName))
            {
                ModBase.Log("[Bedrock] 重打包失败：改写 Manifest 失败", ModBase.LogLevel.Hint);
                return null;
            }

            // ③ 重打包
            progress?.Invoke("重新打包…");
            var outputPath = Path.Combine(WorkDir, $"bedrock-inst-{safeSuffix}.msix");
            if (!await RunToolAsync(makeappx, $"pack /d \"{unpackDir}\" /p \"{outputPath}\" /o").ConfigureAwait(false))
            {
                ModBase.Log("[Bedrock] 重打包失败：打包失败", ModBase.LogLevel.Hint);
                return null;
            }

            // ④ 签名
            progress?.Invoke("签名…");
            if (!await RunToolAsync(signtool,
                    $"sign /sha1 {SignCertThumbprint} /fd SHA256 \"{outputPath}\"").ConfigureAwait(false))
            {
                ModBase.Log("[Bedrock] 重打包失败：签名失败（证书是否已安装并受信任？）", ModBase.LogLevel.Hint);
                return null;
            }

            progress?.Invoke("完成");
            ModBase.Log($"[Bedrock] 重打包完成：{newPackageName} → {outputPath}");
            return outputPath;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 重打包异常", ModBase.LogLevel.Hint);
            return null;
        }
    }

    /// <summary>
    ///     改写 AppxManifest 的 Identity：包名 + Publisher。<br/>
    ///     分支说明：Publisher 必须与签名证书 Subject 一致，否则签名校验失败。
    /// </summary>
    private static bool RewriteIdentity(string manifestPath, string newPackageName)
    {
        try
        {
            var doc = new XmlDocument { PreserveWhitespace = true };
            doc.Load(manifestPath);

            var ns = new XmlNamespaceManager(doc.NameTable);
            ns.AddNamespace("f", "http://schemas.microsoft.com/appx/manifest/foundation/windows10");

            var identity = doc.SelectSingleNode("//f:Identity", ns) as XmlElement;
            if (identity is null)
            {
                ModBase.Log("[Bedrock] Manifest 里找不到 Identity 节点", ModBase.LogLevel.Debug);
                return false;
            }

            var oldName = identity.GetAttribute("Name");
            var oldPublisher = identity.GetAttribute("Publisher");
            identity.SetAttribute("Name", newPackageName);
            identity.SetAttribute("Publisher", SignCertSubject);

            doc.Save(manifestPath);
            ModBase.Log($"[Bedrock] Manifest 已改写：Name {oldName} → {newPackageName}；Publisher {oldPublisher} → {SignCertSubject}");
            return true;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 改写 Manifest 异常", ModBase.LogLevel.Developer);
            return false;
        }
    }

    /// <summary>
    ///     判断是否为 ZIP 格式的安装包（.appx / .msix）。<br/>
    ///     分支说明：MakeAppx 只能处理 ZIP 格式。GDK 版本下载的 .msixvc 是微软加密容器，
    ///     魔数为 6D 4F 1C A8（不是 50 4B 03 04），无法解包。
    /// </summary>
    private static bool IsZipPackage(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var buf = new byte[4];
            if (fs.Read(buf, 0, 4) < 4) return false;
            return buf[0] == 0x50 && buf[1] == 0x4B && buf[2] == 0x03 && buf[3] == 0x04;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>把实例名清理成可做包名后缀的形式（只保留字母数字）。</summary>
    private static string SanitizeName(string name)
    {
        var chars = name.Where(char.IsLetterOrDigit).ToArray();
        var s = new string(chars);
        return string.IsNullOrEmpty(s) ? DateTime.Now.ToString("HHmmss") : s;
    }

    /// <summary>在 Windows SDK 目录里找指定工具（取版本最高的 x64）。</summary>
    private static string? FindSdkTool(string toolName)
    {
        try
        {
            var roots = new[]
            {
                @"C:\Program Files (x86)\Windows Kits\10\bin",
                @"C:\Program Files\Windows Kits\10\bin"
            };

            foreach (var root in roots)
            {
                if (!Directory.Exists(root)) continue;
                // 按版本号降序找
                foreach (var verDir in Directory.GetDirectories(root)
                             .OrderByDescending(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase))
                {
                    var path = Path.Combine(verDir, "x64", toolName);
                    if (File.Exists(path)) return path;
                }
            }
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, $"[Bedrock] 查找 {toolName} 失败", ModBase.LogLevel.Developer);
        }
        return null;
    }

    /// <summary>运行一个 SDK 工具，返回是否成功（退出码 0）。</summary>
    private static async Task<bool> RunToolAsync(string exePath, string arguments)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8
        };

        using var process = new Process { StartInfo = psi };
        process.Start();
        var stdout = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
        var stderr = await process.StandardError.ReadToEndAsync().ConfigureAwait(false);
        await process.WaitForExitAsync().ConfigureAwait(false);

        if (process.ExitCode != 0)
        {
            ModBase.Log($"[Bedrock] {Path.GetFileName(exePath)} 失败（退出码 {process.ExitCode}）：{stdout.Trim()} {stderr.Trim()}",
                ModBase.LogLevel.Debug);
            return false;
        }

        return true;
    }
}
