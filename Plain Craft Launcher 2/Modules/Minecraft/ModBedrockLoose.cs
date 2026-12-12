using System.Diagnostics;
using System.IO;
using System.IO.Compression;

namespace PCL;

/// <summary>
///     基岩版「松散文件注册」安装（多实例共存）。<br/>
///     分支说明（技术来源：LeviLauncher 的实现思路）：<br/>
///     · Windows 支持把**解包的文件夹**直接注册成已安装应用 —— 即 loose package registration，
///       不需要打包、不需要自签名证书，只要开发者模式。<br/>
///     · 注册：<c>Add-AppxPackage -Register "&lt;目录&gt;\AppxManifest.xml" -ForceUpdateFromAnyVersion</c><br/>
///       其中 <c>-ForceUpdateFromAnyVersion</c> 允许降级，并保留现有应用数据。<br/>
///     · 卸载：<c>Remove-AppxPackage -Package "&lt;全名&gt;" -PreserveApplicationData</c>，
///       保留存档等应用数据。<br/>
///     · 每个版本解包到**独立文件夹**，切换实例 = 卸载旧的注册 + 注册新文件夹，数据互不影响。<br/>
///     · 同一包家族同一时间只能注册一个实例，这是 Windows 的规则，不是本模块的限制。
/// </summary>
internal static class ModBedrockLoose
{
    /// <summary>实例文件夹根目录。</summary>
    public static string InstancesRoot => Path.Combine(ModBase.exePath, "BedrockInstances");

    /// <summary>某个版本的实例目录。</summary>
    public static string GetInstanceDir(string versionTag) =>
        Path.Combine(InstancesRoot, Sanitize(versionTag));

    /// <summary>
    ///     把已下载的安装包解包成实例文件夹，并改造成「可松散注册」的形式。<br/>
    ///     只支持 ZIP 格式（.appx / .msix）；.msixvc 是加密容器，无法解包。<br/>
    ///     改造内容（实测必需，缺一个都会注册失败）：<br/>
    ///     ① 删除 <c>AppxSignature.p7x</c> 与 <c>AppxBlockMap.xml</c> —— 这两个是商店包的签名/块映射，
    ///        留着会让 Windows 判定为「Windows Store 源」，从而拒绝开发模式注册（0x80073CFF）。<br/>
    ///     ② 包名与 Publisher 改成非 Microsoft 值 —— 否则与已装正式版冲突，且仍被视作商店包。<br/>
    ///     ③ EntryPoint 改为 <c>Windows.FullTrustApplication</c>，并补 <c>rescap:runFullTrust</c> 能力。<br/>
    ///     这样每个版本都能作为独立包与正式版**共存**。
    /// </summary>
    /// <returns>处理好的实例目录；失败返回 null。</returns>
    public static async Task<string?> ExtractInstanceAsync(string packagePath, string versionTag)
    {
        try
        {
            if (!File.Exists(packagePath))
            {
                ModBase.Log("[Bedrock] 解包失败：安装包不存在", ModBase.LogLevel.Hint);
                return null;
            }

            if (!IsZip(packagePath))
            {
                ModBase.Log("[Bedrock] 解包失败：不是 ZIP 格式（.msixvc 加密容器无法解包）", ModBase.LogLevel.Hint);
                return null;
            }

            var dir = GetInstanceDir(versionTag);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);

            // .appx 是 ZIP，直接解压
            await Task.Run(() => ZipFile.ExtractToDirectory(packagePath, dir, overwriteFiles: true))
                .ConfigureAwait(false);

            var manifest = Path.Combine(dir, "AppxManifest.xml");
            if (!File.Exists(manifest))
            {
                ModBase.Log("[Bedrock] 解包后找不到 AppxManifest.xml", ModBase.LogLevel.Hint);
                return null;
            }

            // ① 删除商店签名文件（否则会被判定为 Store 源，拒绝松散注册）
            foreach (var name in new[] { "AppxSignature.p7x", "AppxBlockMap.xml" })
            {
                var p = Path.Combine(dir, name);
                if (File.Exists(p))
                {
                    File.Delete(p);
                    ModBase.Log($"[Bedrock] 已移除商店签名文件：{name}");
                }
            }

            // ②③ 改写 manifest
            if (!RewriteManifestForLoose(manifest, versionTag))
            {
                ModBase.Log("[Bedrock] 改写 manifest 失败", ModBase.LogLevel.Hint);
                return null;
            }

            ModBase.Log($"[Bedrock] 已解包并改造实例：{dir}");
            return dir;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 解包实例失败", ModBase.LogLevel.Hint);
            return null;
        }
    }

    /// <summary>
    ///     把 manifest 改写成「可松散注册的独立包」。<br/>
    ///     **只改包名和 Publisher** —— 这两处就足以让它与官方正式版共存。<br/>
    ///     ⚠ 千万不要改 <c>EntryPoint</c>：基岩版是 UWP 应用，入口是 <c>Minecraft_Win10.App</c>，
    ///     必须由 UWP 激活模型拉起。改成 <c>Windows.FullTrustApplication</c> 后注册仍然成功，
    ///     但游戏会丢失包身份与 AppContainer 上下文，表现为「点启动后只打开文档文件夹」。
    /// </summary>
    private static bool RewriteManifestForLoose(string manifestPath, string versionTag)
    {
        try
        {
            const string appxNs = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
            const string loosePublisher = "CN=hans";

            var doc = new System.Xml.XmlDocument { PreserveWhitespace = false };
            doc.Load(manifestPath);
            var ns = new System.Xml.XmlNamespaceManager(doc.NameTable);
            ns.AddNamespace("f", appxNs);

            // 包名：非 Microsoft，且按版本唯一；Publisher 同样改成非 Microsoft。
            // 只有这两项是松散注册绕过「Windows Store 源」判定所必需的（配合删除签名文件）。
            var identity = doc.SelectSingleNode("//f:Identity", ns) as System.Xml.XmlElement;
            if (identity is null) return false;
            var newName = "PCL.Bedrock.Instance" + Sanitize(versionTag).Replace(".", "");
            identity.SetAttribute("Name", newName);
            identity.SetAttribute("Publisher", loosePublisher);

            doc.Save(manifestPath);
            ModBase.Log($"[Bedrock] manifest 已改写：包名={newName}，Publisher={loosePublisher}（EntryPoint 保持不变）");
            return true;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 改写 manifest 异常", ModBase.LogLevel.Developer);
            return false;
        }
    }

    /// <summary>
    ///     注册实例文件夹（松散文件注册）。<br/>
    ///     分支说明：包名在 <see cref="RewriteManifestForLoose" /> 里已改成
    ///     <c>PCL.Bedrock.Instance&lt;版本&gt;</c>，与官方包名不同，因此**不会**与
    ///     Store 正式版冲突，可以直接共存。<br/>
    ///     注册失败时的兜底：多半是同一版本已经注册过，卸载旧注册（保留数据）后重试。
    /// </summary>
    public static async Task<bool> RegisterAsync(string instanceDir)
    {
        try
        {
            var manifest = Path.Combine(instanceDir, "AppxManifest.xml");
            if (!File.Exists(manifest))
            {
                ModBase.Log("[Bedrock] 注册失败：实例目录缺少 AppxManifest.xml", ModBase.LogLevel.Hint);
                return false;
            }

            var registerCmd =
                $"Add-AppxPackage -Register '{manifest.Replace("'", "''")}' -ForceUpdateFromAnyVersion";

            // ① 直接注册（实例的包名是唯一的 PCL.Bedrock.Instance<版本>，
            //    与官方包名不同，不会与 Store 正式版冲突）
            if (await RunPowerShellAsync(registerCmd).ConfigureAwait(false))
            {
                ModBase.Log($"[Bedrock] 实例注册成功：{instanceDir}");
                return true;
            }

            // ② 失败 → 兜底处理：可能是之前已注册过同版本
            var packageName = ReadPackageName(manifest);
            if (!string.IsNullOrEmpty(packageName) &&
                await UnregisterCurrentAsync(packageName, preserveData: true).ConfigureAwait(false))
            {
                var ok = await RunPowerShellAsync(registerCmd).ConfigureAwait(false);
                ModBase.Log(ok
                    ? $"[Bedrock] 实例注册成功（清理旧注册后）：{instanceDir}"
                    : "[Bedrock] 实例注册失败", ok ? ModBase.LogLevel.Debug : ModBase.LogLevel.Hint);
                return ok;
            }

            ModBase.Log("[Bedrock] 实例注册失败", ModBase.LogLevel.Hint);
            return false;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 注册实例异常", ModBase.LogLevel.Hint);
            return false;
        }
    }

    /// <summary>从 AppxManifest.xml 里读出包名（Identity Name）。</summary>
    private static string ReadPackageName(string manifestPath)
    {
        try
        {
            var doc = new System.Xml.XmlDocument();
            doc.Load(manifestPath);
            var ns = new System.Xml.XmlNamespaceManager(doc.NameTable);
            ns.AddNamespace("f", "http://schemas.microsoft.com/appx/manifest/foundation/windows10");

            var identity = doc.SelectSingleNode("//f:Identity", ns) as System.Xml.XmlElement
                           ?? doc.SelectSingleNode("//Identity") as System.Xml.XmlElement;
            return identity?.GetAttribute("Name") ?? "";
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 读取 manifest 包名失败", ModBase.LogLevel.Developer);
            return "";
        }
    }

    /// <summary>
    ///     卸载当前注册的包，但保留应用数据。<br/>
    ///     用于切换实例前释放注册。
    /// </summary>
    public static async Task<bool> UnregisterCurrentAsync(string packageName, bool preserveData = true)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(packageName)) return false;

            var preserve = preserveData ? " -PreserveApplicationData" : "";
            // 按包名找到全名再卸载（PackageFullName 才是指定版本）
            var cmd =
                "$p = Get-AppxPackage -Name '" + packageName.Replace("'", "''") + "'; " +
                "if ($p) { Remove-AppxPackage -Package $p.PackageFullName" + preserve + " }";

            var ok = await RunPowerShellAsync(cmd).ConfigureAwait(false);
            ModBase.Log(ok
                ? $"[Bedrock] 已卸载注册（保留数据）：{packageName}"
                : $"[Bedrock] 卸载注册失败：{packageName}", ModBase.LogLevel.Debug);
            return ok;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 卸载实例异常", ModBase.LogLevel.Hint);
            return false;
        }
    }

    /// <summary>判断是否为 ZIP（.appx / .msix）。</summary>
    private static bool IsZip(string path)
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

    private static string Sanitize(string name)
    {
        var chars = name.Where(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_').ToArray();
        var s = new string(chars);
        return string.IsNullOrEmpty(s) ? "instance" : s;
    }

    private static async Task<bool> RunPowerShellAsync(string command)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -NonInteractive -Command \"{command}\"",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8
        };

        using var p = new Process { StartInfo = psi };
        p.Start();
        var stdout = await p.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
        var stderr = await p.StandardError.ReadToEndAsync().ConfigureAwait(false);
        await p.WaitForExitAsync().ConfigureAwait(false);

        if (p.ExitCode != 0)
        {
            ModBase.Log($"[Bedrock] PowerShell 失败（{p.ExitCode}）：{stdout.Trim()} {stderr.Trim()}", ModBase.LogLevel.Debug);
            return false;
        }
        return true;
    }
}