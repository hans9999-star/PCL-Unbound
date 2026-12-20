using System.Diagnostics;
using System.IO;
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

    /// <summary>应用 ID，通常是 Game。</summary>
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

    /// <summary>从实例目录的 AppxManifest.xml 读出第一个 Application 的 Id。</summary>
    private static string? ReadManifestAppId(string installLocation)
    {
        try
        {
            var path = Path.Combine(installLocation, "AppxManifest.xml");
            if (!File.Exists(path)) return null;

            var doc = new System.Xml.XmlDocument();
            doc.Load(path);
            var ns = new System.Xml.XmlNamespaceManager(doc.NameTable);
            ns.AddNamespace("f", "http://schemas.microsoft.com/appx/manifest/foundation/windows10");

            var app = doc.SelectSingleNode("//f:Application", ns) as System.Xml.XmlElement;
            return app?.GetAttribute("Id");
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
            // 一次查全部已知包名 + 松散注册实例前缀，减少 PowerShell 启动次数
            var filter = string.Join(" -or ", KnownPackages.Select(n => $"$_.Name -eq '{n}'"));
            var command =
                $"Get-AppxPackage | Where-Object {{ {filter} -or $_.Name -like '{LooseInstancePrefix}*' }} | " +
                "Select-Object Name,Version,PackageFamilyName,InstallLocation,PackageFullName | ConvertTo-Json -Compress";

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
                var family = item["PackageFamilyName"]?.GetValue<string>() ?? "";
                var location = item["InstallLocation"]?.GetValue<string>() ?? "";

                // 分支说明：AppId 不在 Get-AppxPackage 的输出里。
                // · 官方基岩版的 AppId 固定是 Game；
                // · 松散注册实例（PCL.Bedrock.Instance*）的 AppId 是 App（我们改写 manifest 时保留的），
                //   硬编码 Game 会导致 AUMID 错误 —— explorer 找不到应用就回退打开「文档」文件夹。
                //   所以松散实例要从 manifest 里读出真实 AppId。
                var appId = "Game";
                if (name.StartsWith(LooseInstancePrefix, StringComparison.OrdinalIgnoreCase))
                    appId = ReadManifestAppId(location) ?? "App";

                var install = new BedrockInstallation
                {
                    PackageName = name,
                    Version = item["Version"]?.GetValue<string>() ?? "",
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
    ///     官方包 AppId 是 Game，松散注册实例的 AppId 是 App（枚举时已从 manifest 读取）。
    ///     AUMID 错误时 explorer 会静默失败并打开「文档」文件夹。
    /// </summary>
    /// <returns>启动命令是否成功发出；不代表游戏一定起来了。</returns>
    public static bool Launch(BedrockInstallation installation)
    {
        if (installation is null || string.IsNullOrEmpty(installation.Aumid))
        {
            ModBase.Log("[Bedrock] 启动失败：AUMID 为空", ModBase.LogLevel.Hint);
            return false;
        }

        try
        {
            ModBase.Log($"[Bedrock] 启动 {installation.DisplayName} {installation.Version}（{installation.Aumid}）");

            var psi = new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"shell:appsFolder\\{installation.Aumid}",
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

                        list.Add(new BedrockVersionInfo
                        {
                            Version = ver,
                            Kind = "UWP",
                            SubKind = "Store",
                            Date = "",
                            UpdateId = uid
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
    ///     安装一个已下载的包，并带**回滚保护**。<br/>
    ///     分支说明：<br/>
    ///     · 基岩版是覆盖式安装 —— 装新版本会替换掉当前已装的版本。<br/>
    ///     · 回滚策略：安装前先记下当前已装版本；若新包安装失败，
    ///       尝试把**上一版本**重新装回去，避免把玩家的基岩版搞坏。<br/>
    ///     · 用 PowerShell 的 <c>Add-AppxPackage</c>，与项目里已有的依赖检查服务一致。
    /// </summary>
    /// <param name="packagePath">已下载的 .msixvc / .appx 文件路径。</param>
    /// <param name="targetVersion">目标版本（用于日志与回滚判断）。</param>
    /// <returns>安装是否成功。</returns>
    public static async Task<bool> InstallPackageAsync(string packagePath, string targetVersion)
    {
        if (!File.Exists(packagePath))
        {
            ModBase.Log("[Bedrock] 安装失败：包文件不存在", ModBase.LogLevel.Hint);
            return false;
        }

        // 记录安装前的版本，用于回滚
        // 分支说明：GetInstalled() 返回列表，取第一个（基岩版同时只会装一个）
        var previousList = GetInstalled();
        var previous = previousList.FirstOrDefault();
        var previousDesc = previous is null ? "（未安装）" : $"{previous.DisplayName} {previous.Version}";
        ModBase.Log($"[Bedrock] 安装前当前版本：{previousDesc}；目标版本：{targetVersion}");

        try
        {
            var ok = await RunAddAppxPackageAsync(packagePath).ConfigureAwait(false);
            if (ok)
            {
                ModBase.Log($"[Bedrock] 安装成功：{targetVersion}");
                return true;
            }

            ModBase.Log($"[Bedrock] 新包安装失败，尝试回滚到 {previousDesc}", ModBase.LogLevel.Hint);
            return await RollbackAsync(previous).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, $"[Bedrock] 安装 {targetVersion} 时异常，尝试回滚", ModBase.LogLevel.Hint);
            return await RollbackAsync(previous).ConfigureAwait(false);
        }
    }

    /// <summary>回滚：把指定的历史版本重新安装回去。</summary>
    private static async Task<bool> RollbackAsync(BedrockInstallation? previous)
    {
        if (previous is null)
        {
            ModBase.Log("[Bedrock] 回滚：之前未安装任何版本，无需回滚", ModBase.LogLevel.Debug);
            return false;
        }

        try
        {
            // 回滚需要该版本的包文件。若缓存里有就复用，否则提示用户。
            var rollbackPath = FindCachedPackageForRollback(previous);
            if (rollbackPath is null)
            {
                ModBase.Log($"[Bedrock] 回滚失败：找不到 {previous.Version} 的包文件，请手动重装", ModBase.LogLevel.Hint);
                return false;
            }

            ModBase.Log($"[Bedrock] 回滚中：重装 {previous.DisplayName} {previous.Version}");
            var ok = await RunAddAppxPackageAsync(rollbackPath).ConfigureAwait(false);
            ModBase.Log(ok ? "[Bedrock] 回滚成功" : "[Bedrock] 回滚失败，请手动处理", ModBase.LogLevel.Hint);
            return ok;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 回滚异常", ModBase.LogLevel.Hint);
            return false;
        }
    }

    /// <summary>在缓存目录里找可用于回滚的包文件。</summary>
    private static string? FindCachedPackageForRollback(BedrockInstallation previous)
    {
        try
        {
            if (!Directory.Exists(PackageCacheDir)) return null;
            // 匹配缓存文件名里含该版本号的文件
            foreach (var f in Directory.GetFiles(PackageCacheDir))
            {
                if (f.Contains(previous.Version, StringComparison.OrdinalIgnoreCase))
                    return f;
            }
        }
        catch
        {
        }
        return null;
    }

    /// <summary>调用 PowerShell 执行 Add-AppxPackage。</summary>
    private static async Task<bool> RunAddAppxPackageAsync(string packagePath)
    {
        var escaped = packagePath.Replace("'", "''");
        var cmd = $"Add-AppxPackage -Path '{escaped}' -Force";

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -NonInteractive -Command \"{cmd}\"",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8
        };

        using var process = new Process { StartInfo = psi };
        process.Start();
        var stdout = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
        var stderr = await process.StandardError.ReadToEndAsync().ConfigureAwait(false);
        await process.WaitForExitAsync().ConfigureAwait(false);

        if (process.ExitCode != 0)
        {
            ModBase.Log($"[Bedrock] Add-AppxPackage 退出码 {process.ExitCode}：{stderr.Trim()}", ModBase.LogLevel.Debug);
            return false;
        }

        ModBase.Log($"[Bedrock] Add-AppxPackage 成功：{stdout.Trim()}");
        return true;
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
