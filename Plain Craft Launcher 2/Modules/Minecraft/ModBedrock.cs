using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using PCL.Network;
using PCL.Network.Loaders;

namespace PCL;

/// <summary>
///     一个已安装的基岩版（Windows 版 / UWP 应用）。<br/>
///     分支说明：基岩版和 Java 版在结构上完全不同 —— 它不是「一个文件夹一个版本」，
///     而是**系统级安装的 UWP 包**，同一个包家族同时只能存在一个版本。
///     所以这里没有「实例」的概念，只有「装了哪个版本」。<br/>
///     注意：public 是因为 <see cref="PageBedrockSelect" /> 选择页要跨类型传递它。
/// </summary>
public sealed class BedrockInstallation
{
    /// <summary>包名，例如 Microsoft.MinecraftUWP。</summary>
    public string PackageName { get; init; } = "";

    /// <summary>版本号，例如 1.26.6501.0。</summary>
    public string Version { get; init; } = "";

    /// <summary>包家族名，例如 Microsoft.MinecraftUWP_8wekyb3d8bbwe。</summary>
    public string FamilyName { get; init; } = "";

    /// <summary>应用 ID（包清单里的 Application Id，如 App 或 Game，因包与版本而异，必须从清单读取）。</summary>
    public string AppId { get; init; } = "";

    /// <summary>安装位置。</summary>
    public string InstallLocation { get; init; } = "";

    /// <summary>是否为预览版（Beta）。</summary>
    public bool IsBeta =>
        PackageName.Contains("Beta", StringComparison.OrdinalIgnoreCase) ||
        PackageName.Contains("Preview", StringComparison.OrdinalIgnoreCase);

    /// <summary>是否为松散注册的「多版本实例」（区别于官方商店包）。</summary>
    public bool IsLoose =>
        PackageName.StartsWith(ModBedrock.LooseInstancePrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>供人看的名字。</summary>
    public string DisplayName => IsBeta ? "Minecraft 预览版" : "Minecraft 正式版";

    /// <summary>Application User Model ID，启动时要用。</summary>
    public string Aumid =>
        string.IsNullOrEmpty(FamilyName) || string.IsNullOrEmpty(AppId)
            ? ""
            : $"{FamilyName}!{AppId}";

    public override string ToString() => $"{DisplayName} {Version}";
}

/// <summary>覆盖安装（替换当前官方版）的最终结果，供 UI 给出准确提示。</summary>
internal enum BedrockInstallOutcome
{
    /// <summary>新包安装成功。</summary>
    Success,
    /// <summary>新包没装上，但安装前的版本经核实仍完好（未执行回滚）。</summary>
    FailedOldKept,
    /// <summary>新包没装上，且查询本身失败、无法确认旧版当前状态（未执行回滚，需用户自行核实）。</summary>
    FailedOldStateUnknown,
    /// <summary>新包没装上，旧版已丢失或损坏，且已把旧版重新装回并核实。</summary>
    FailedRolledBack,
    /// <summary>新包没装上，旧版已丢失或损坏，且回滚未成功，需要用户手动重装。</summary>
    FailedRollbackFailed
}

/// <summary>一次覆盖安装的结果：最终状态、安装前记录的旧版、失败原因（来自 Add-AppxPackage 的输出）。</summary>
internal sealed record BedrockInstallResult(BedrockInstallOutcome Outcome, BedrockInstallation? Previous, string Error);

/// <summary>
///     基岩版（Windows 版）的检测与启动。<br/>
///     分支说明：<br/>
///     · 基岩版是 UWP 应用，不能像 Java 版那样直接起 java.exe —— 必须通过
///       shell:appsFolder 协议或 IApplicationActivationManager 激活。<br/>
///     · 枚举已安装版本用 PowerShell 查 Get-AppxPackage（与项目里已有的
///       DependencyCheckService 一致），避免引入 WinRT 依赖。<br/>
///     · **同一包家族同时只能装一个版本**，这是 UWP 的硬限制，
///       所以「切换版本」对基岩版意味着卸载重装，不是切换文件夹。
/// </summary>
internal static class ModBedrock
{
    /// <summary>我们认识的基岩版包名（正式版、预览版、教育版）。</summary>
    private static readonly string[] KnownPackages =
    [
        "Microsoft.MinecraftUWP",
        "Microsoft.MinecraftWindowsBeta",
        "Microsoft.MinecraftPreview",
        "Microsoft.MinecraftEducationEdition"
    ];

    /// <summary>松散注册实例的包名前缀（ModBedrockLoose 生成的独立包）。</summary>
    public const string LooseInstancePrefix = "PCL.Bedrock.Instance";

    /// <summary>
    ///     从安装目录的 AppxManifest.xml 读出真正的 Application Id。<br/>
    ///     分支说明：AppId 因包、因版本而异，不能硬编码 —— 例如官方正式版 1.21.50.7 的清单是 <c>App</c>
    ///     （Minecraft.Windows.exe），预览版与 1.26.7101.0 是 <c>Game</c>（GameLaunchHelper.exe）。
    ///     XPath 用 local-name() 匹配，不依赖清单的默认命名空间前缀。
    /// </summary>
    private static string? ReadManifestAppId(string installLocation)
    {
        try
        {
            if (string.IsNullOrEmpty(installLocation)) return null;
            var path = Path.Combine(installLocation, "AppxManifest.xml");
            if (!File.Exists(path)) return null;

            var doc = new System.Xml.XmlDocument { XmlResolver = null };
            var settings = new System.Xml.XmlReaderSettings
            {
                DtdProcessing = System.Xml.DtdProcessing.Prohibit,
                XmlResolver = null
            };
            using (var reader = System.Xml.XmlReader.Create(path, settings))
                doc.Load(reader);

            var apps = doc.SelectNodes("/*[local-name()='Package']/*[local-name()='Applications']/*[local-name()='Application']");
            if (apps is null) return null;
            foreach (System.Xml.XmlElement app in apps)
            {
                var id = app.GetAttribute("Id").Trim();
                if (!string.IsNullOrEmpty(id)) return id;
            }
            return null;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 读取 manifest AppId 失败", ModBase.LogLevel.Developer);
            return null;
        }
    }

    /// <summary>枚举系统里已安装的基岩版。<br/>
    ///     分支说明：除了官方包名，还要枚举 <see cref="LooseInstancePrefix" />
    ///     前缀的松散注册实例（开发模式安装的独立版本）。<br/>
    ///     这是个阻塞调用（要起 PowerShell），所以只在进页面时查一次、或手动刷新时调用。
    /// </summary>
    public static List<BedrockInstallation> GetInstalled()
    {
        var result = new List<BedrockInstallation>();

        try
        {
            // 一次查全部已知包名 + 松散注册实例前缀，减少 PowerShell 启动次数。
            // 分支说明：AppId 不在 Get-AppxPackage 的输出里，且不同包、不同版本并不固定（官方正式版可能是 App 或 Game），
            // 所以在同一次查询里从系统已注册的清单读取真正的 Application Id（Get-AppxPackageManifest 不依赖目录 ACL）。
            var filter = string.Join(" -or ", KnownPackages.Select(n => $"$_.Name -eq '{n}'"));
            var command =
                "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; " +
                "Get-AppxPackage | Where-Object { " + filter + " -or $_.Name -like '" + LooseInstancePrefix + "*' } | ForEach-Object { " +
                "$appId = $null; try { $m = Get-AppxPackageManifest -Package $_.PackageFullName -ErrorAction Stop; " +
                "$appId = @($m.Package.Applications.Application | Where-Object { $_.Id } | Select-Object -First 1).Id } catch { }; " +
                "[pscustomobject]@{ Name = $_.Name; Version = $_.Version; PackageFamilyName = $_.PackageFamilyName; " +
                "InstallLocation = $_.InstallLocation; PackageFullName = $_.PackageFullName; AppId = $appId } } | ConvertTo-Json -Compress";

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -Command \"{command}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8
            };

            using var process = new Process { StartInfo = psi };
            process.Start();
            var json = process.StandardOutput.ReadToEnd();
            process.WaitForExit(8000);

            if (string.IsNullOrWhiteSpace(json)) return result;

            var node = JsonNode.Parse(json);
            if (node is null) return result;

            // 只有一个包时 ConvertTo-Json 返回对象而不是数组
            var items = node is JsonArray array
                ? array.ToList()
                : [node];

            foreach (var item in items)
            {
                if (item is null) continue;

                var name = item["Name"]?.GetValue<string>() ?? "";
                var version = item["Version"]?.GetValue<string>() ?? "";
                var family = item["PackageFamilyName"]?.GetValue<string>() ?? "";
                var location = item["InstallLocation"]?.GetValue<string>() ?? "";

                // 分支说明：AppId 因包、因版本而异，绝不能硬编码。
                // · 官方正式版 1.21.50.7 的清单是 Id=App（Minecraft.Windows.exe）；
                // · 较新的正式版（1.26.7101.0）与预览版是 Id=Game（GameLaunchHelper.exe）；
                // · 松散注册实例（PCL.Bedrock.Instance*）是 Id=App。
                // 硬编码成 Game 会让 1.21.x 正式版的 AUMID 错误 —— explorer 找不到应用就回退打开「文档」文件夹。
                // 优先用 PowerShell 从已注册清单读出的 AppId；没取到时兜底直接读安装目录的 AppxManifest.xml。
                var appId = (item["AppId"]?.GetValue<string>() ?? "").Trim();
                if (string.IsNullOrEmpty(appId))
                    appId = (ReadManifestAppId(location) ?? "").Trim();
                if (string.IsNullOrEmpty(appId))
                {
                    ModBase.Log($"[Bedrock] 无法从清单确定 {name} {version} 的 Application Id，已跳过该包", ModBase.LogLevel.Developer);
                    continue;
                }

                var install = new BedrockInstallation
                {
                    PackageName = name,
                    Version = version,
                    FamilyName = family,
                    AppId = appId,
                    InstallLocation = location
                };

                if (string.IsNullOrEmpty(install.Aumid)) continue;
                result.Add(install);
            }

            // 正式版排前面，预览版次之，松散实例（多版本）排最后
            result = result
                .OrderBy(i => i.IsLoose)
                .ThenBy(i => i.IsBeta)
                .ThenBy(i => i.PackageName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 枚举已安装的基岩版失败", ModBase.LogLevel.Developer);
        }

        return result;
    }

    /// <summary>
    ///     启动一个基岩版。<br/>
    ///     分支说明：用 explorer 走 shell:appsFolder 协议。AUMID 必须正确 ——
    ///     包家族名 + 包清单里真正的 Application Id（由 <see cref="GetInstalled" /> 从清单读取，不硬编码；
    ///     正式版不同版本可能是 App 或 Game，松散注册实例是 App）。
    ///     AUMID 错误时 explorer 会静默失败并打开「文档」文件夹。
    /// </summary>
    /// <returns>启动命令是否成功发出；不代表游戏一定起来了。</returns>
    public static bool Launch(BedrockInstallation installation)
    {
        if (installation is null || string.IsNullOrEmpty(installation.PackageName) || string.IsNullOrEmpty(installation.FamilyName))
        {
            ModBase.Log("[Bedrock] 启动失败：安装信息不完整", ModBase.LogLevel.Hint);
            return false;
        }

        try
        {
            // 分支说明：调用方（启动页缓存、选择页写回、下载页安装后的旧对象）可能持有覆盖安装前的枚举结果，
            // 其中的版本号与 AppId 都已过期。启动前一律按当前系统状态重新解析，绝不拿缓存的旧 AUMID 去启动。
            var target = ResolveLaunchTarget(installation);
            if (target is null || string.IsNullOrEmpty(target.Aumid))
            {
                ModBase.Log($"[Bedrock] 启动失败：当前系统中未找到已注册的 {installation.PackageName}（{installation.Version}），可能已被卸载或仍在安装中", ModBase.LogLevel.Hint);
                return false;
            }

            ModBase.Log($"[Bedrock] 启动 {target.DisplayName} {target.Version}（{target.Aumid}）");

            var psi = new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"shell:appsFolder\\{target.Aumid}",
                UseShellExecute = true
            };

            using var process = Process.Start(psi);
            return true;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 启动基岩版失败", ModBase.LogLevel.Hint);
            return false;
        }
    }

    /// <summary>
    ///     按当前系统状态重新解析要启动的基岩版。<br/>
    ///     分支说明：用包名 + 包家族名匹配当前真正已注册的包 —— 覆盖安装后版本号会变（如 1.26.7101.0 → 1.21.5007.0），
    ///     AppId 也可能跟着变（Game → App）。匹配到就使用实时读到的版本号与 AUMID；匹配不到返回 null，不拿过期 AUMID 去碰运气。
    /// </summary>
    private static BedrockInstallation? ResolveLaunchTarget(BedrockInstallation installation)
    {
        var installed = GetInstalled();
        var match = installed.FirstOrDefault(v =>
            string.Equals(v.PackageName, installation.PackageName, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(v.FamilyName, installation.FamilyName, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            ModBase.Log($"[Bedrock] 实时枚举中未找到 {installation.PackageName}（{installation.FamilyName}），已枚举到 {installed.Count} 个包", ModBase.LogLevel.Developer);
            return null;
        }
        if (!string.Equals(match.Aumid, installation.Aumid, StringComparison.Ordinal))
            ModBase.Log($"[Bedrock] 启动目标已刷新：{installation.DisplayName} {installation.Version}（{installation.Aumid}）→ {match.DisplayName} {match.Version}（{match.Aumid}）");
        return match;
    }

    /// <summary>打开微软商店里基岩版的页面（没装时用来引导安装）。</summary>
    public static void OpenStorePage()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "ms-windows-store://pdp?launch=true&productid=9NBLGGH2JHXJ&mode=full",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 打开商店失败", ModBase.LogLevel.Developer);
        }
    }

    /// <summary>
    ///     基岩版的游戏进程名。用来判断「游戏是否在运行」。<br/>
    ///     分支说明：UWP 游戏的实际进程名是 Minecraft.Windows.exe，
    ///     不是包名 —— 包名是应用标识，进程名是 exe 名。
    /// </summary>
    public const string ProcessName = "Minecraft.Windows";

    /// <summary>当前是否有基岩版在运行。</summary>
    public static bool IsRunning()
    {
        try
        {
            return Process.GetProcessesByName(ProcessName).Length > 0;
        }
        catch
        {
            return false;
        }
    }

    // ════════════════════════════════════════════════════════════════════
    // 版本下载 / 安装（本次新增）
    // ════════════════════════════════════════════════════════════════════

    /// <summary>mcappx 版本索引数据源。</summary>
    private const string McappxJsonUrl = "https://data.mcappx.com/v2/bedrock.json";

    /// <summary>rg-adguard 直链解析端点（用于拿商店当前 UWP 版的 CDN 链接）。</summary>
    private const string RgAdguardUrl = "https://store.rg-adguard.net/api/GetFiles";

    /// <summary>基岩版商店 ProductId。</summary>
    private const string StoreProductId = "9NBLGGH2JHXJ";

    /// <summary>下载缓存目录（放在启动器的临时目录下，随启动器清理）。</summary>
    public static string PackageCacheDir =>
        Path.Combine(ModBase.pathTemp, "BedrockPackages");

    /// <summary>
    ///     一个可下载的基岩版版本。<br/>
    ///     分支说明：分两种来源 ——
    ///     · <c>Gdk</c>：来自 mcappx 的直接下载 URL，可下载**任意历史版本**；
    ///     · <c>Uwp</c>：来自 rg-adguard 解析的商店当前版本，只能下**当前这一个**。
    /// </summary>
    internal sealed class BedrockVersionInfo
    {
        /// <summary>版本号，例如 1.21.120。</summary>
        public string Version { get; init; } = "";

        /// <summary>类型标签：GDK 或 UWP。</summary>
        public string Kind { get; init; } = "";

        /// <summary>类型细分：Release / Preview（仅 GDK 有）。</summary>
        public string SubKind { get; init; } = "";

        /// <summary>发布日期。</summary>
        public string Date { get; init; } = "";

        /// <summary>下载直链（已解码 &amp;amp;）。UWP 版本下载前为空，需要先用 UpdateId 解析。</summary>
        public string DownloadUrl { get; init; } = "";

        /// <summary>
        ///     UWP 版本的 Update ID（ReleaseId）。<br/>
        ///     非空时表示这是一个 UWP 版本，下载前要先用
        ///     <see cref="ModBedrockUwpResolve" /> 把它换成带签名的真实下载链。
        /// </summary>
        public string UpdateId { get; init; } = "";

        /// <summary>
        ///     UWP 包类型（来自内置版本数据的第三字段）：<br/>
        ///     0 = Release（正式版），1 = Beta（预览测试版，需微软账户令牌才能解析），2 = Preview（预览版）。
        /// </summary>
        public int UwpPackageType { get; init; }

        /// <summary>是否为 UWP Beta 包（类型 1，匿名解析会失败，需要微软账户）。</summary>
        public bool IsUwpBeta => Kind == "UWP" && UwpPackageType == 1;

        /// <summary>文件大小（字节），未知时为 -1。</summary>
        public long SizeBytes { get; init; } = -1;

        /// <summary>是否为商店当前 UWP 版（会被当前安装覆盖）。</summary>
        public bool IsUwpCurrent => Kind == "UWP";

        /// <summary>缓存文件名（按版本号命名，避免重复下载）。UWP 是 .appx，GDK 是 .msixvc。</summary>
        public string CacheFileName =>
            $"bedrock-{Kind}-{Version}.{(Kind == "UWP" ? "appx" : "msixvc")}";

        public string CachePath => Path.Combine(PackageCacheDir, CacheFileName);

        public override string ToString() => $"{Version} ({Kind}{(string.IsNullOrEmpty(SubKind) ? "" : "/" + SubKind)})";
    }

    /// <summary>
    ///     拉取所有可下载版本。<br/>
    ///     分支说明：<br/>
    ///     · GDK 版本：从 mcappx JSON 解析，只取 <c>MetaData</c> 是直接 URL 的条目（Release + Preview，x64），
    ///       这些**不需要 SOAP**，直接 HTTP 下载 —— 这是「下载不同版本」的主力。<br/>
    ///     · UWP 版本：从 rg-adguard 解析商店**当前**版本，解码 HTML 实体后得到 CDN 直链。
    ///       历史 UWP 版的 MetaData 是 Update ID，需 SOAP 换链（被 WS-Security 挡住），故不提供。
    /// </summary>
    public static async Task<List<BedrockVersionInfo>> FetchAvailableVersionsAsync()
    {
        var list = new List<BedrockVersionInfo>();

        // ── GDK 版本（mcappx 直接 URL）──
        try
        {
            var json = await DownloadTextAsync(McappxJsonUrl).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(json))
            {
                var node = JsonNode.Parse(json);
                var root = node?["From_mcappx.com"];
                if (root is not null)
                {
                    foreach (var prop in root.AsObject())
                    {
                        var ver = prop.Value;
                        if (ver is null) continue;
                        var type = ver["Type"]?.GetValue<string>() ?? "";
                        var build = ver["BuildType"]?.GetValue<string>() ?? "";
                        // 只取 GDK 构建（UWP 历史版没有直链，跳过）
                        if (build != "GDK") continue;

                        var date = ver["Date"]?.GetValue<string>() ?? "";
                        foreach (var variation in ver["Variations"]?.AsArray() ?? [])
                        {
                            var arch = variation["Arch"]?.GetValue<string>() ?? "";
                            if (arch != "x64") continue;

                            // 分支说明：mcappx 的 MetaData 是**数组**（["url"] / ["guid"] / []），
                            // 不是字符串。之前用 GetValue<string>() 会抛异常，导致整个 GDK 列表解析失败。
                            // 现在取数组第一个元素，只有它是 http 直链才用，其余（GUID / 空）跳过。
                            var md = "";
                            var mdNode = variation["MetaData"];
                            if (mdNode is JsonArray arr && arr.Count > 0 &&
                                arr[0] is JsonValue av && av.TryGetValue<string>(out var s))
                                md = s;
                            if (!md.StartsWith("http")) continue;

                            list.Add(new BedrockVersionInfo
                            {
                                Version = prop.Key,
                                Kind = "GDK",
                                SubKind = type,
                                Date = date,
                                DownloadUrl = DecodeHtmlEntities(md)
                            });
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 拉取 GDK 版本列表失败", ModBase.LogLevel.Developer);
        }

        // GDK 按版本号降序（新版本在前）
        list.Sort((a, b) => CompareVersionDesc(a.Version, b.Version));

        // ── UWP 历史版本（内置 versions.json + Update ID）──
        // 分支说明：内置数据来自 LeviLauncher 的 versions.json，
        // 含 439 个 UWP 版本的「版本号 + Update ID」。下载前用 Update ID
        // 调 GetExtendedUpdateInfo2 换取带签名的真实下载链。
        try
        {
            var versionsJson = ReadUwpVersionsResource();
            if (!string.IsNullOrWhiteSpace(versionsJson))
            {
                var arr = JsonNode.Parse(versionsJson)?.AsArray();
                if (arr is not null)
                {
                    foreach (var item in arr)
                    {
                        if (item is not JsonArray entry || entry.Count < 2) continue;

                        var ver = entry[0]?.GetValue<string>() ?? "";
                        var uid = entry[1]?.GetValue<string>() ?? "";
                        if (string.IsNullOrEmpty(ver) || string.IsNullOrEmpty(uid)) continue;

                        // 第三字段是包类型：0=Release、1=Beta、2=Preview。
                        // Beta（1）需要微软账户令牌，匿名的 FE3 解析会失败，这里记录下来供界面提示。
                        var pkgType = 0;
                        if (entry.Count > 2 && entry[2] is not null)
                            int.TryParse(entry[2]?.ToString(), out pkgType);

                        list.Add(new BedrockVersionInfo
                        {
                            Version = ver,
                            Kind = "UWP",
                            SubKind = "Store",
                            Date = "",
                            UpdateId = uid,
                            UwpPackageType = pkgType
                        });
                    }
                }
            }
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 加载 UWP 版本列表失败", ModBase.LogLevel.Developer);
        }

        // UWP 版本按版本号降序（新版本在前）
        var uwpVersions = list.Where(v => v.Kind == "UWP")
            .OrderByDescending(v => v.Version, Comparer<string>.Create(CompareVersionDesc))
            .ToList();
        list.RemoveAll(v => v.Kind == "UWP");
        list.AddRange(uwpVersions);

        return list;
    }

    /// <summary>读取内置的 UWP 版本数据（Resources\BedrockUwpVersions.json）。</summary>
    private static string ReadUwpVersionsResource()
    {
        try
        {
            using var stream = PCL.Core.App.Basics.GetResourceStream("Resources/BedrockUwpVersions.json");
            if (stream is null) return "";
            using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 读取内置 UWP 版本数据失败", ModBase.LogLevel.Developer);
            return "";
        }
    }

    /// <summary>从 rg-adguard 解析商店当前 UWP 版的 CDN 直链。</summary>
    private static async Task<BedrockVersionInfo?> ResolveUwpCurrentVersionAsync()
    {
        var form = $"type=ProductId&url={StoreProductId}&ring=RP&lang=zh-CN";
        var body = await HttpPostAsync(RgAdguardUrl, form).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(body)) return null;

        // 提取 appx 的下载链接，并解码 HTML 实体（&amp; -> &）
        var match = System.Text.RegularExpressions.Regex.Match(
            body, @"href=""([^""]+\.appx)""[^>]*>([^<]+)\.appx<");
        if (!match.Success) return null;

        var link = DecodeHtmlEntities(match.Groups[1].Value);
        // 从文件名里提取版本号
        var fname = match.Groups[2].Value;
        var verMatch = System.Text.RegularExpressions.Regex.Match(fname, @"(\d+\.\d+\.\d+)");

        return new BedrockVersionInfo
        {
            Version = verMatch.Success ? verMatch.Groups[1].Value : "current",
            Kind = "UWP",
            SubKind = "Store",
            Date = "",
            DownloadUrl = link
        };
    }

    /// <summary>解码常见 HTML 实体（&amp;amp; / &amp;lt; / &amp;gt; / &amp;quot; / &amp;#39;）。</summary>
    private static string DecodeHtmlEntities(string s) =>
        s.Replace("&amp;amp;", "&")
         .Replace("&amp;lt;", "<")
         .Replace("&amp;gt;", ">")
         .Replace("&amp;quot;", "\"")
         .Replace("&amp;#39;", "'")
         .Replace("&amp;", "&");

    /// <summary>简单的版本号降序比较（按数字段比较，支持 1.21.120.21 这种多段）。</summary>
    private static int CompareVersionDesc(string a, string b)
    {
        var pa = SplitVersion(a);
        var pb = SplitVersion(b);
        for (var i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            var va = i < pa.Length ? pa[i] : 0;
            var vb = i < pb.Length ? pb[i] : 0;
            if (va != vb) return vb - va;
        }
        return 0;
    }

    private static int[] SplitVersion(string s)
    {
        var parts = s.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var nums = new List<int>();
        foreach (var p in parts)
            if (int.TryParse(p, out var n)) nums.Add(n);
        return [.. nums];
    }

    // ── 下载 ──

    /// <summary>
    ///     下载一个版本到缓存目录。<br/>
    ///     分支说明：<br/>
    ///     · 若缓存里已有完整文件（大小匹配）则直接复用，避免重复下载几百 MB；<br/>
    ///     · 用 <see cref="HttpWebRequest" /> 带进度回调，方便页面显示百分比；<br/>
    ///     · 下载失败会抛异常，由调用方处理。
    /// </summary>
    /// <param name="version">目标版本。</param>
    /// <param name="progress">进度回调，参数为 0~100。</param>
    /// <summary>
    ///     用 PCL 内置下载器下载版本。<br/>
    ///     分支说明：相比自己用 HttpWebRequest，这样能复用 PCL 的**任务管理界面**、
    ///     进度/速度显示、分块并行下载、重试等能力，与 Java 版下载的体验一致。<br/>
    ///     UWP 版本的 Update ID 需要在调用前先用 <see cref="ModBedrockUwpResolve" />
    ///     解析成真实下载链，通过 <paramref name="downloadUrl" /> 传入。
    /// </summary>
    /// <param name="version">目标版本。</param>
    /// <param name="downloadUrl">下载直链；为空时取 <paramref name="version" /> 的直链。</param>
    /// <param name="onFinished">下载成功完成时触发，用于「下载后自动安装」等后续动作。</param>
    public static void StartDownloadWithLoader(BedrockVersionInfo version, string downloadUrl = "",
        Action? onFinished = null)
    {
        try
        {
            Directory.CreateDirectory(PackageCacheDir);

            var url = string.IsNullOrEmpty(downloadUrl) ? version.DownloadUrl : downloadUrl;
            if (string.IsNullOrEmpty(url))
            {
                ModBase.Log("[Bedrock] 下载失败：没有可用的下载地址", ModBase.LogLevel.Hint);
                HintService.Hint($"基岩版 {version.Version} 没有可用的下载地址");
                return;
            }

            var downloadFile = new DownloadFile(
                new[] { url },
                version.CachePath);

            var loaders = new List<ModLoader.LoaderBase>
            {
                new LoaderDownload($"下载基岩版 {version.Version}",
                    new List<DownloadFile> { downloadFile })
                {
                    ProgressWeight = 1d
                }
            };

            var loader = new ModLoader.LoaderCombo<int>(
                $"基岩版 {version.Version}",
                loaders)
            {
                OnStateChanged = loaderBase =>
                {
                    if (loaderBase.State == ModBase.LoadState.Finished)
                    {
                        HintService.Hint($"基岩版 {version.Version} 下载完成");
                        onFinished?.Invoke();
                    }
                    else if (loaderBase.State == ModBase.LoadState.Failed)
                    {
                        HintService.Hint($"基岩版 {version.Version} 下载失败");
                    }
                }
            };

            loader.Start(1);
            ModLoader.LoaderTaskbarAdd(loader);

            // 让顶部「下载」图标转起来，提示有任务在跑
            ModMain.frmMain?.BtnExtraDownload.ShowRefresh();
            ModMain.frmMain?.BtnExtraDownload.Ribble();
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 启动内置下载器失败", ModBase.LogLevel.Hint);
        }
    }

    public static async Task<string> DownloadVersionAsync(
        BedrockVersionInfo version, Action<int> progress)
    {
        try
        {
            Directory.CreateDirectory(PackageCacheDir);

            // 已有缓存且大小匹配则复用
            if (File.Exists(version.CachePath))
            {
                var cached = new FileInfo(version.CachePath).Length;
                if (version.SizeBytes < 0 || cached == version.SizeBytes)
                {
                    ModBase.Log($"[Bedrock] 复用已缓存的 {version}（{cached / 1024 / 1024:N1} MB）");
                    progress(100);
                    return version.CachePath;
                }
            }

            ModBase.Log($"[Bedrock] 开始下载 {version}：{version.DownloadUrl.Substring(0, Math.Min(80, version.DownloadUrl.Length))}...");

            var tmpPath = version.CachePath + ".tmp";
            var total = version.SizeBytes;

            // 分支说明：HttpWebRequest 在 .NET 5+ 不实现 IDisposable，不能 using。
            // 请求对象本身无需显式释放，响应流用完即弃即可。
            var request = (HttpWebRequest)WebRequest.Create(version.DownloadUrl);

            // 【坑】assets1.xboxlive.cn（GDK 直链）的防盗链会**拒绝任何带 User-Agent 的请求（403）**，
            // 实测只有不设 UA 才能 200；而 UWP 的 delivery CDN 带常规 UA 也能下。
            // 所以按域名区分：xboxlive.cn 不设 UA，其它用浏览器 UA。
            if (!version.DownloadUrl.Contains("xboxlive.cn", StringComparison.OrdinalIgnoreCase))
                request.UserAgent =
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

            // 大文件（1.7 GB 级别）给足超时
            request.Timeout = 120000;
            request.ReadWriteTimeout = 120000;

            using var response = (HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false);
            if (total < 0)
                total = response.ContentLength;

            using var input = response.GetResponseStream();
            using var output = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None);

            var buffer = new byte[1024 * 256];
            var downloaded = 0L;
            int lastProgress = -1;

            int read;
            while ((read = await input.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
            {
                await output.WriteAsync(buffer, 0, read).ConfigureAwait(false);
                downloaded += read;

                if (total > 0)
                {
                    var pct = (int)(downloaded * 100L / total);
                    if (pct != lastProgress)
                    {
                        lastProgress = pct;
                        progress(pct);
                    }
                }
            }

            await output.FlushAsync().ConfigureAwait(false);
            File.Move(tmpPath, version.CachePath, overwrite: true);

            ModBase.Log($"[Bedrock] 下载完成 {version}：{downloaded / 1024 / 1024:N1} MB");
            progress(100);
            return version.CachePath;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, $"[Bedrock] 下载 {version} 失败", ModBase.LogLevel.Hint);
            throw;
        }
    }

    // ── 安装（含回滚保护）──

    /// <summary>
    ///     覆盖安装一个已下载的包（替换当前官方版），并如实回报结果。<br/>
    ///     分支说明：<br/>
    ///     · 基岩版是覆盖式安装 —— 装新版本会替换掉当前已装的版本。<br/>
    ///     · 安装前先记下商店正式版包（<c>Microsoft.MinecraftUWP</c>）当前版本；松散实例、预览版不是被替换对象。<br/>
    ///     · 新包安装失败后**先重新查询核实旧版是否还在原位**：还在 → 没有动到它，
    ///       不执行回滚，也不报「回滚失败」；只有确认旧版已不在原位时才回滚。<br/>
    ///     · 回滚包按 AppxManifest 的 Identity（包名 + 版本）精确匹配，找不到或重装后未恢复则如实回报失败。<br/>
    ///     · 用 PowerShell 的 <c>Add-AppxPackage</c>，与项目里已有的依赖检查服务一致。<br/>
    ///     · 本方法只写日志、不弹 toast；由调用方按 <see cref="BedrockInstallResult.Outcome" /> 给出一条准确提示。
    /// </summary>
    /// <param name="packagePath">已下载的 UWP 安装包（.appx）路径。</param>
    /// <param name="targetVersion">目标版本（用于日志）。</param>
    public static async Task<BedrockInstallResult> InstallPackageAsync(string packagePath, string targetVersion)
    {
        if (!File.Exists(packagePath))
        {
            const string missing = "包文件不存在";
            ModBase.Log($"[Bedrock] 安装失败：{missing}（{packagePath}）", ModBase.LogLevel.Normal);
            return new BedrockInstallResult(BedrockInstallOutcome.FailedOldKept, null, missing);
        }

        // 记录安装前将被替换的官方包（商店正式版）
        var (previousKnown, previous) = QueryOfficialPackage("Microsoft.MinecraftUWP");
        if (!previousKnown)
            ModBase.Log("[Bedrock] 安装前未能查询到当前正式版，将按未安装处理", ModBase.LogLevel.Developer);
        var previousDesc = previous is null ? "（未安装）" : $"{previous.DisplayName} {previous.Version}";
        ModBase.Log($"[Bedrock] 安装前当前版本：{previousDesc}；目标版本：{targetVersion}");

        var attempt = await RunAddAppxPackageAsync(packagePath).ConfigureAwait(false);
        if (attempt.Ok)
        {
            ModBase.Log($"[Bedrock] 安装成功：{targetVersion}");
            return new BedrockInstallResult(BedrockInstallOutcome.Success, previous, "");
        }

        var reason = string.IsNullOrWhiteSpace(attempt.Error) ? $"退出码 {attempt.ExitCode}" : attempt.Error;
        ModBase.Log($"[Bedrock] 新包安装失败（{reason}），正在核实旧版状态", ModBase.LogLevel.Normal);
        return await RecoverAfterFailureAsync(previous, previousDesc, reason).ConfigureAwait(false);
    }

    /// <summary>
    ///     新包安装失败后的收尾：先核实旧版是否还在原位，确认被移除了才回滚。
    /// </summary>
    private static async Task<BedrockInstallResult> RecoverAfterFailureAsync(
        BedrockInstallation? previous, string previousDesc, string reason)
    {
        if (previous is null)
        {
            ModBase.Log("[Bedrock] 安装前没有已安装的正式版，无需回滚", ModBase.LogLevel.Normal);
            return new BedrockInstallResult(BedrockInstallOutcome.FailedOldKept, null, reason);
        }

        try
        {
            var stillInstalled = IsStillInstalled(previous);
            if (stillInstalled == true)
            {
                ModBase.Log($"[Bedrock] 已核实旧版 {previousDesc} 仍完好，未执行回滚", ModBase.LogLevel.Normal);
                return new BedrockInstallResult(BedrockInstallOutcome.FailedOldKept, previous, reason);
            }

            if (stillInstalled is null)
            {
                // 查询本身失败时不能断言旧版丢了，更不能贸然再执行一次安装
                ModBase.Log($"[Bedrock] 无法确认旧版 {previousDesc} 的当前状态，未执行回滚；请重新打开启动器查看已安装版本", ModBase.LogLevel.Normal);
                return new BedrockInstallResult(BedrockInstallOutcome.FailedOldStateUnknown, previous, reason);
            }

            ModBase.Log($"[Bedrock] 已确认旧版 {previousDesc} 不在原位，尝试回滚", ModBase.LogLevel.Normal);
            var rolledBack = await RollbackAsync(previous).ConfigureAwait(false);
            return new BedrockInstallResult(
                rolledBack ? BedrockInstallOutcome.FailedRolledBack : BedrockInstallOutcome.FailedRollbackFailed,
                previous, reason);
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, $"[Bedrock] 核实旧版状态时异常，尝试回滚到 {previousDesc}", ModBase.LogLevel.Normal);
            var rolledBack = await RollbackAsync(previous).ConfigureAwait(false);
            return new BedrockInstallResult(
                rolledBack ? BedrockInstallOutcome.FailedRolledBack : BedrockInstallOutcome.FailedRollbackFailed,
                previous, reason);
        }
    }

    /// <summary>核实某个官方包当前是否仍是指定版本；查询本身失败时返回 null（状态未知）。</summary>
    private static bool? IsStillInstalled(BedrockInstallation expected)
    {
        var (ok, current) = QueryOfficialPackage(expected.PackageName);
        if (!ok) return null;
        return current is not null &&
               string.Equals(current.Version, expected.Version, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     精确查询某个官方包当前安装的版本。<br/>
    ///     分支说明：<c>Ok = false</c> 表示这次查询本身没成功，与「确认未安装（Ok = true, Package = null）」
    ///     区分开，避免把一次失败的枚举误当成旧版丢失而触发无谓的回滚。
    /// </summary>
    private static (bool Ok, BedrockInstallation? Package) QueryOfficialPackage(string packageName)
    {
        try
        {
            var safeName = packageName.Replace("'", "''");
            // 同时从已注册清单读取真正的 Application Id（不同版本可能是 App 或 Game），不硬编码
            var command =
                "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; " +
                $"$p = Get-AppxPackage -Name '{safeName}' | Select-Object -First 1; " +
                "if ($null -eq $p) { 'null' } else { " +
                "$appId = $null; try { $m = Get-AppxPackageManifest -Package $p.PackageFullName -ErrorAction Stop; " +
                "$appId = @($m.Package.Applications.Application | Where-Object { $_.Id } | Select-Object -First 1).Id } catch { }; " +
                "[pscustomobject]@{ Name = $p.Name; Version = $p.Version; PackageFamilyName = $p.PackageFamilyName; " +
                "InstallLocation = $p.InstallLocation; PackageFullName = $p.PackageFullName; AppId = $appId } | ConvertTo-Json -Compress }";

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -Command \"{command}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8
            };

            using var process = new Process { StartInfo = psi };
            process.Start();
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(8000))
            {
                try { process.Kill(true); } catch { /* 已退出 */ }
                ModBase.Log("[Bedrock] 查询已安装版本超时", ModBase.LogLevel.Developer);
                return (false, null);
            }

            var json = stdoutTask.GetAwaiter().GetResult().Trim();
            var err = stderrTask.GetAwaiter().GetResult().Trim();
            if (process.ExitCode != 0 || string.IsNullOrEmpty(json))
            {
                ModBase.Log($"[Bedrock] 查询已安装版本失败（退出码 {process.ExitCode}）：{err}", ModBase.LogLevel.Developer);
                return (false, null);
            }

            if (json == "null") return (true, null);

            var item = JsonNode.Parse(json);
            var name = item?["Name"]?.GetValue<string>() ?? "";
            if (string.IsNullOrEmpty(name)) return (false, null);
            var location = item?["InstallLocation"]?.GetValue<string>() ?? "";
            var appId = item?["AppId"]?.GetValue<string>() ?? "";
            if (string.IsNullOrEmpty(appId))
                appId = ReadManifestAppId(location) ?? "";
            return (true, new BedrockInstallation
            {
                PackageName = name,
                Version = item?["Version"]?.GetValue<string>() ?? "",
                FamilyName = item?["PackageFamilyName"]?.GetValue<string>() ?? "",
                AppId = appId,
                InstallLocation = location
            });
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 查询已安装版本失败", ModBase.LogLevel.Developer);
            return (false, null);
        }
    }

    /// <summary>回滚：把旧版本从本地缓存重新安装回去，并在重装后再次核实版本确实恢复。</summary>
    private static async Task<bool> RollbackAsync(BedrockInstallation previous)
    {
        try
        {
            // 回滚需要该版本**同包名、同版本**的安装包。缓存里有就复用，否则如实告知需要手动重装。
            var rollbackPath = FindCachedPackageForRollback(previous);
            if (rollbackPath is null)
            {
                ModBase.Log($"[Bedrock] 回滚失败：缓存中没有 {previous.PackageName} {previous.Version} 的安装包，请手动重装", ModBase.LogLevel.Normal);
                return false;
            }

            ModBase.Log($"[Bedrock] 回滚中：从 {rollbackPath} 重装 {previous.DisplayName} {previous.Version}");
            var attempt = await RunAddAppxPackageAsync(rollbackPath).ConfigureAwait(false);
            if (!attempt.Ok)
            {
                ModBase.Log($"[Bedrock] 回滚失败：{attempt.Error}，请手动重装", ModBase.LogLevel.Normal);
                return false;
            }

            var verified = IsStillInstalled(previous);
            if (verified == true)
            {
                ModBase.Log($"[Bedrock] 回滚成功：已重新安装并核实 {previous.DisplayName} {previous.Version}", ModBase.LogLevel.Normal);
                return true;
            }

            ModBase.Log("[Bedrock] 回滚命令已执行，但未能核实旧版已恢复，请手动检查", ModBase.LogLevel.Normal);
            return false;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 回滚异常，请手动重装", ModBase.LogLevel.Normal);
            return false;
        }
    }

    /// <summary>
    ///     在缓存目录里找可用于回滚的包文件。<br/>
    ///     分支说明：不能按文件名匹配 —— 缓存文件名是展示用的三段式版本号（如 <c>1.21.50.7</c>），
    ///     而系统安装后的版本是四段式（<c>1.21.5007.0</c>），且目录里还混有 <c>.tmp</c> 半成品与 GDK 容器。
    ///     这里只认 <c>bedrock-UWP-*.appx</c>，并读取包内 AppxManifest.xml 的 Identity，
    ///     与旧版的包名和版本号做精确比对。
    /// </summary>
    private static string? FindCachedPackageForRollback(BedrockInstallation previous)
    {
        try
        {
            if (!Directory.Exists(PackageCacheDir)) return null;
            foreach (var f in Directory.GetFiles(PackageCacheDir, "bedrock-UWP-*.appx"))
            {
                if (!f.EndsWith(".appx", StringComparison.OrdinalIgnoreCase)) continue;
                if (!TryReadPackageIdentity(f, out var name, out var version)) continue;
                if (string.Equals(name, previous.PackageName, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(version, previous.Version, StringComparison.OrdinalIgnoreCase))
                    return f;
            }
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 查找回滚缓存包失败", ModBase.LogLevel.Developer);
        }
        return null;
    }

    /// <summary>读取 .appx 内 AppxManifest.xml 的 Identity/@Name 与 @Version；不是有效包时返回 false。</summary>
    private static bool TryReadPackageIdentity(string appxPath, out string name, out string version)
    {
        name = "";
        version = "";
        try
        {
            using var zip = ZipFile.OpenRead(appxPath);
            var entry = zip.GetEntry("AppxManifest.xml");
            if (entry is null) return false;
            using var stream = entry.Open();
            var doc = new System.Xml.XmlDocument { XmlResolver = null };
            var settings = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null };
            using (var reader = System.Xml.XmlReader.Create(stream, settings))
                doc.Load(reader);
            // AppxManifest 的根元素带默认命名空间，XPath 用 local-name() 匹配，避免命名空间前缀问题
            var identity = doc.SelectSingleNode("/*[local-name()='Package']/*[local-name()='Identity']") as System.Xml.XmlElement;
            name = identity?.GetAttribute("Name") ?? "";
            version = identity?.GetAttribute("Version") ?? "";
            return !string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(version);
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, $"[Bedrock] 读取安装包标识失败：{Path.GetFileName(appxPath)}", ModBase.LogLevel.Developer);
            return false;
        }
    }

    /// <summary>调用 PowerShell 执行 Add-AppxPackage，返回是否成功、退出码与错误摘要。</summary>
    private static async Task<(bool Ok, int ExitCode, string Error)> RunAddAppxPackageAsync(string packagePath)
    {
        var escaped = packagePath.Replace("'", "''");
        // 分支说明：Add-AppxPackage 没有通用的 -Force 开关，写 -Force 会因参数名二义而必然绑定失败。
        // · -ForceUpdateFromAnyVersion：允许安装版本号低于当前的包（降级 / 回滚必需）；
        // · -ForceApplicationShutdown：安装前关闭正在运行的基岩版，否则文件被占用会部署失败。
        // 仅保留这两个语义明确的开关，不盲目加 -ForceTargetApplicationShutdown 之外的其它参数。
        // 开头统一控制台编码为 UTF-8，与下面的 StandardOutputEncoding / StandardErrorEncoding 对应，避免错误文本乱码
        var cmd =
            "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; $ErrorActionPreference = 'Stop'; " +
            $"try {{ Add-AppxPackage -Path '{escaped}' -ForceUpdateFromAnyVersion -ForceApplicationShutdown }} " +
            "catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }";

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -NonInteractive -Command \"{cmd}\"",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8
        };

        try
        {
            using var process = new Process { StartInfo = psi };
            process.Start();
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync().ConfigureAwait(false);
            var stdout = (await stdoutTask.ConfigureAwait(false)).Trim();
            var stderr = (await stderrTask.ConfigureAwait(false)).Trim();

            if (process.ExitCode != 0)
            {
                var error = SummarizeDeploymentError(stderr, stdout);
                ModBase.Log($"[Bedrock] Add-AppxPackage 失败（退出码 {process.ExitCode}）：{(error.Length > 0 ? error : stderr)}", ModBase.LogLevel.Normal);
                return (false, process.ExitCode, error);
            }

            ModBase.Log($"[Bedrock] Add-AppxPackage 成功{(stdout.Length > 0 ? "：" + stdout : "")}");
            return (true, 0, "");
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 启动 Add-AppxPackage 时异常", ModBase.LogLevel.Normal);
            return (false, -1, ex.Message);
        }
    }

    /// <summary>把 PowerShell 的错误输出压成一行可读摘要（去掉 CLIXML 等噪声，保留关键错误信息）。</summary>
    private static string SummarizeDeploymentError(string stderr, string stdout)
    {
        var raw = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
        if (string.IsNullOrWhiteSpace(raw)) return "";
        // 去掉 CLIXML 进度/错误流包装：优先取 <S S="Error"> 里的文本，否则去掉所有标签
        string text;
        if (raw.Contains("<Objs", StringComparison.OrdinalIgnoreCase))
        {
            var matches = System.Text.RegularExpressions.Regex.Matches(raw, "<S S=\"Error\">(.*?)</S>", System.Text.RegularExpressions.RegexOptions.Singleline);
            text = matches.Count > 0
                ? string.Join(" ", matches.Cast<System.Text.RegularExpressions.Match>().Select(m => System.Net.WebUtility.HtmlDecode(m.Groups[1].Value)))
                : System.Text.RegularExpressions.Regex.Replace(raw, "<[^>]+>", " ");
        }
        else
        {
            text = raw;
        }

        text = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();
        // PowerShell 常把错误写成多行（错误信息 + 位置 + 类别），取第一行有意义的错误信息即可
        const int maxLength = 240;
        return text.Length <= maxLength ? text : text[..maxLength] + "…";
    }

    // ── 底层 HTTP 工具 ──

    private static async Task<string> DownloadTextAsync(string url)
    {
        var request = (HttpWebRequest)WebRequest.Create(url);
        // 用常规浏览器 UA，避免被 CDN 当成异常客户端
        request.UserAgent =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
        request.Timeout = 60000;
        using var response = (HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false);
        using var stream = response.GetResponseStream();
        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
        return await reader.ReadToEndAsync().ConfigureAwait(false);
    }

    private static async Task<string> HttpPostAsync(string url, string formBody)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(formBody);
        var request = (HttpWebRequest)WebRequest.Create(url);
        request.Method = "POST";
        request.ContentType = "application/x-www-form-urlencoded";
        request.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
        request.Referer = "https://store.rg-adguard.net/";
        request.ContentLength = bytes.Length;
        request.Timeout = 60000;

        // 分支说明：HttpWebRequest.GetRequestStream() 是同步方法，返回 Stream，不能 await。
        // 写入请求体是小数据（表单），同步获取流即可。
        var requestStream = request.GetRequestStream();
        using (requestStream)
            await requestStream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);

        using var response = (HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false);
        using var reader = new StreamReader(response.GetResponseStream(), System.Text.Encoding.UTF8);
        return await reader.ReadToEndAsync().ConfigureAwait(false);
    }
}
