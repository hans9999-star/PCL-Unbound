using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.VisualBasic.FileIO;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Network.Loaders;
using FileSystem = Microsoft.VisualBasic.FileIO.FileSystem;

namespace PCL;

/// <summary>
///     一键更新：把当前实例的 **Mod** 与 **资源包（材质包）** 一起检查并批量更新。<br/>
///     分支说明：<br/>
///     · 复用 PCL 现有的资源更新链路（<see cref="ModLocalComp.compResourceListLoader" /> 取本地列表、
///       <see cref="ModLocalComp.compUpdateDetailLoader" /> 查最新版本、<c>UpdateFile</c> 标记可更新）。<br/>
///     · Mod 与资源包共用同一套 <see cref="ModLocalComp.LocalCompFile" /> 结构与更新逻辑，
///       区别只在内容目录（mods / resourcepacks）与 <see cref="ModComp.CompType" />。<br/>
///     · 游戏本体没有「原地升级」接口（Minecraft 客户端就是一个完整版本文件夹），
///       所以这里的做法是：查出当前原版版本号对应的**最新正式版**，若落后则提供跳转到下载页
///       新建最新实例的入口 —— 这是能给出的最诚实的实现，不假装能做原地升级。
/// </summary>
internal static class ModBulkUpdate
{
    /// <summary>一次批量检查的结果。</summary>
    public sealed class ScanResult
    {
        /// <summary>可更新的 Mod。</summary>
        public List<ModLocalComp.LocalCompFile> Mods { get; } = [];

        /// <summary>可更新的资源包。</summary>
        public List<ModLocalComp.LocalCompFile> ResourcePacks { get; } = [];

        /// <summary>本次检查失败的内容类型（失败不阻断其它类型）。</summary>
        public List<string> FailedKinds { get; } = [];

        /// <summary>可更新条目总数。</summary>
        public int TotalCount => Mods.Count + ResourcePacks.Count;
    }

    /// <summary>
    ///     扫描当前实例的 Mod 与资源包，找出所有可更新项。<br/>
    ///     会阻塞（要联网查最新版本），调用方应放在后台线程。
    /// </summary>
    /// <param name="instance">目标实例。</param>
    /// <param name="includeMods">是否检查 Mod。</param>
    /// <param name="includePacks">是否检查资源包。</param>
    public static ScanResult Scan(McInstance instance, bool includeMods = true, bool includePacks = true)
    {
        var result = new ScanResult();
        if (instance is null) return result;

        if (includeMods)
            ScanKind(instance, ModComp.CompType.Mod, result.Mods, result.FailedKinds);
        if (includePacks)
            ScanKind(instance, ModComp.CompType.ResourcePack, result.ResourcePacks, result.FailedKinds);

        return result;
    }

    /// <summary>检查某一类内容，把可更新的塞进 <paramref name="target" />。</summary>
    private static void ScanKind(McInstance instance, ModComp.CompType type, List<ModLocalComp.LocalCompFile> target,
        List<string> failedKinds)
    {
        try
        {
            var compPath = instance.PathIndie + ModLocalComp.GetPathNameByCompType(type);
            if (!Directory.Exists(compPath))
            {
                ModBase.Log($"[BulkUpdate] {type} 目录不存在，跳过：{compPath}", ModBase.LogLevel.Debug);
                return;
            }

            // 目录里没有任何文件时也没有检查的必要（避免无谓联网）
            var hasAnyFile = Directory.EnumerateFiles(compPath, "*", System.IO.SearchOption.AllDirectories)
                .Any(f => f.EndsWith(".jar") || f.EndsWith(".zip"));
            if (!hasAnyFile) return;

            instance.Load();
            var loaders = new List<ModComp.CompLoaderType>();
            // 分支说明：CompLoaderType 没有 Cleanroom —— 它在 PCL 里归入 Forge 分支处理
            if (instance.Info.HasForge || instance.Info.HasCleanroom) loaders.Add(ModComp.CompLoaderType.Forge);
            if (instance.Info.HasNeoForge) loaders.Add(ModComp.CompLoaderType.NeoForge);
            if (instance.Info.HasFabric || instance.Info.HasLegacyFabric) loaders.Add(ModComp.CompLoaderType.Fabric);
            if (instance.Info.HasQuilt) loaders.Add(ModComp.CompLoaderType.Quilt);
            if (instance.Info.HasLiteLoader) loaders.Add(ModComp.CompLoaderType.LiteLoader);
            if (instance.Info.HasLabyMod) loaders.Add(ModComp.CompLoaderType.LabyMod);

            var data = new ModLocalComp.CompLocalLoaderData
            {
                compPath = compPath,
                compType = type,
                gameVersion = instance,
                loaders = loaders,
                overrideInstancePath = instance.PathInstance,
                overrideVanillaName = instance.Info.VanillaName
            };

            // ① 取本地文件列表（含网络信息与最新可用版本）
            //    waitForExit: true —— 这是同步扫描，必须等加载器跑完再取 output
            ModLoader.LoaderFolderRun(ModLocalComp.compResourceListLoader, compPath,
                ModLoader.LoaderFolderRunType.ForceRun, 1, "\\", waitForExit: true, loaderInput: data);

            var localFiles = ModLocalComp.compResourceListLoader.output;
            if (localFiles is null || localFiles.Count == 0)
            {
                ModBase.Log($"[BulkUpdate] {type} 未扫到本地文件", ModBase.LogLevel.Debug);
                return;
            }

            // ② 交由更新详情加载器查最新版本（会填充 UpdateFile 与 changelogUrls）
            data.detailInfo = new KeyValuePair<List<ModLocalComp.LocalCompFile>, JsonObject>(
                localFiles.ToList(), new JsonObject());
            ModLocalComp.compUpdateDetailLoader.Start(data, true);
            ModLocalComp.compUpdateDetailLoader.WaitForExit();

            // ③ 收集可更新项
            target.AddRange(localFiles.Where(f => f.CanUpdate));
            ModBase.Log($"[BulkUpdate] {type}：{localFiles.Count} 个本地文件，{target.Count} 个可更新");
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, $"[BulkUpdate] 检查 {type} 失败", ModBase.LogLevel.Hint);
            failedKinds.Add(type.ToString());
        }
    }

    /// <summary>
    ///     查询当前实例的原版版本是否是「最新正式版」，返回最新正式版号（查询失败返回 null）。<br/>
    ///     分支说明：走 PCL 已有的版本清单加载器，失败不抛异常，只是不提示游戏本体更新。
    /// </summary>
    public static string? GetLatestReleaseVersion()
    {
        try
        {
            if (ModDownload.dlClientListLoader.State != ModBase.LoadState.Finished)
                ModDownload.dlClientListLoader.WaitForExit(null, isForceRestart: true);

            var json = ModDownload.dlClientListLoader.output.Value;
            return json?["latest"]?["release"]?.ToString();
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[BulkUpdate] 获取最新正式版失败", ModBase.LogLevel.Debug);
            return null;
        }
    }

    /// <summary>
    ///     判断实例的原版版本是否落后于最新正式版。<br/>
    ///     只比较「正式版」序列：快照版（带 -pre / -rc / 周号）不参与，也不提示。
    /// </summary>
    public static bool IsGameOutdated(McInstance instance, string? latestRelease, out string currentVanilla)
    {
        currentVanilla = instance?.Info?.VanillaName ?? "";
        if (string.IsNullOrEmpty(currentVanilla) || string.IsNullOrEmpty(latestRelease))
            return false;
        if (currentVanilla == latestRelease) return false;

        // 快照版不提示（VanillaName 形如 25w14a / 1.21-pre1）
        if (!IsReleaseName(currentVanilla) || !IsReleaseName(latestRelease)) return false;

        try
        {
            return McInstanceInfo.VersionToDrop(currentVanilla) < McInstanceInfo.VersionToDrop(latestRelease);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>判断一个版本号是否为正式版（而非快照/预发布）。</summary>
    private static bool IsReleaseName(string name) =>
        name.Length > 0 &&
        char.IsDigit(name[0]) &&
        !name.Contains("pre", StringComparison.OrdinalIgnoreCase) &&
        !name.Contains("rc", StringComparison.OrdinalIgnoreCase) &&
        !name.Contains('w');

    /// <summary>
    ///     一个在目标游戏版本下不兼容的 Mod。<br/>
    ///     分支说明：兼容判断只看 Mod 元数据里**明确声明的 MC 版本约束**；
    ///     没有约束或约束无法解析的一律不算不兼容，避免误报。
    /// </summary>
    internal sealed class IncompatMod
    {
        /// <summary>Mod 的显示名（优先取元数据名，退回文件名）。</summary>
        public required string DisplayName { get; init; }

        /// <summary>Mod 的文件名（含扩展名，不含 .disabled / .old）。</summary>
        public required string FileName { get; init; }

        /// <summary>相对 mods 目录的路径，用于在新实例中定位同名文件。</summary>
        public required string RelativePath { get; init; }

        /// <summary>声明的 MC 版本约束（原始文本），可能为空。</summary>
        public string? Constraint { get; init; }
    }

    /// <summary>
    ///     扫描实例 mods 目录，找出**元数据声明了 MC 版本约束、但该约束不覆盖目标版本**的 Mod。<br/>
    ///     分支说明：<br/>
    ///     · 只检查当前启用（非 <c>.disabled</c> / <c>.old</c>）的 <c>.jar</c>。<br/>
    ///     · 约束来源复用 <see cref="ModLocalComp.LocalCompFile" /> 的解析结果（fabric.mod.json /
    ///       mods.toml / quilt.mod.json 等），再对 mcmod.info 的 <c>mcversion</c> 做兜底。<br/>
    ///     · 约束为「裸版本」时按精确版本处理（避免把裸版本误当作下限而漏判/误判）。<br/>
    ///     · 全程本地解析，不联网、不触发 Jar-in-Jar 联网加载。
    /// </summary>
    /// <param name="instance">要检查的实例。</param>
    /// <param name="targetMcVersion">目标（新）游戏版本号。</param>
    public static List<IncompatMod> FindIncompatMods(McInstance instance, string targetMcVersion)
    {
        var result = new List<IncompatMod>();
        if (instance is null || string.IsNullOrWhiteSpace(targetMcVersion)) return result;

        try
        {
            var modsDir = Path.Combine(instance.PathIndie, "mods");
            if (!Directory.Exists(modsDir)) return result;

            var loaderType = ModLocalComp.GetPreferredLoader(instance);

            var files = Directory.EnumerateFiles(modsDir, "*.jar", System.IO.SearchOption.AllDirectories)
                .Where(f => !f.EndsWithF(".disabled", true) && !f.EndsWithF(".old", true))
                .ToList();

            foreach (var file in files)
            {
                try
                {
                    var constraint = ReadMinecraftConstraint(file);
                    if (string.IsNullOrWhiteSpace(constraint)) continue;
                    if (!McConstraintMatcher.HasComparableBound(constraint)) continue;

                    bool compatible;
                    if (IsBareVersion(constraint))
                    {
                        // 裸版本按精确匹配处理
                        compatible = string.Equals(McConstraintMatcher.StripV(constraint),
                            McConstraintMatcher.StripV(targetMcVersion), StringComparison.OrdinalIgnoreCase);
                    }
                    else
                    {
                        compatible = McConstraintMatcher.Satisfies(constraint, loaderType, targetMcVersion);
                    }

                    if (compatible) continue;

                    result.Add(new IncompatMod
                    {
                        DisplayName = ModBase.GetFileNameWithoutExtentionFromPath(file),
                        FileName = ModBase.GetFileNameFromPath(file),
                        RelativePath = Path.GetRelativePath(modsDir, file),
                        Constraint = constraint
                    });
                }
                catch (Exception ex)
                {
                    ModBase.Log(ex, $"[BulkUpdate] 检查 Mod 兼容性失败：{file}", ModBase.LogLevel.Debug);
                }
            }

            ModBase.Log($"[BulkUpdate] 兼容性检查：共 {files.Count} 个启用 Mod，{result.Count} 个不兼容目标版本 {targetMcVersion}");
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[BulkUpdate] 扫描不兼容 Mod 失败", ModBase.LogLevel.Hint);
        }

        return result;
    }

    /// <summary>
    ///     读取一个 Mod jar 声明的 MC 版本约束。<br/>
    ///     优先取 <see cref="ModLocalComp.LocalCompFile" /> 解析出的 <c>minecraft</c> 依赖；
    ///     没有时回退直接读 <c>mcmod.info</c> 的 <c>mcversion</c>。
    /// </summary>
    private static string? ReadMinecraftConstraint(string jarPath)
    {
        try
        {
            var compFile = new ModLocalComp.LocalCompFile(jarPath);
            // DependencyRaw / Name 的 getter 会触发本地解析（不联网）
            if (compFile.DependencyRaw.TryGetValue("minecraft", out var constraint) &&
                !string.IsNullOrWhiteSpace(constraint))
                return constraint;

            return ReadMcmodInfoMcVersion(jarPath);
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, $"[BulkUpdate] 读取 Mod 元数据失败：{jarPath}", ModBase.LogLevel.Debug);
            return null;
        }
    }

    /// <summary>直接从 mcmod.info 读取 <c>mcversion</c> 字段（兼容数组/modList 两种写法）。</summary>
    private static string? ReadMcmodInfoMcVersion(string jarPath)
    {
        try
        {
            using var zip = new ZipArchive(
                new FileStream(jarPath, FileMode.Open, FileAccess.Read,
                    FileShare.Read | FileShare.Write | FileShare.Delete));
            var entry = zip.GetEntry("mcmod.info");
            if (entry is null) return null;

            string text;
            using (var reader = new StreamReader(entry.Open(), Encoding.UTF8, true))
                text = reader.ReadToEnd();

            var node = ModBase.GetJson(text) as JsonNode;
            JsonObject modObject = null;
            if (node is JsonArray arr && arr.Count > 0 && arr[0] is JsonObject o)
                modObject = o;
            else if (node is JsonObject root && root["modList"] is JsonArray list && list.Count > 0 &&
                     list[0] is JsonObject o2)
                modObject = o2;

            return modObject?["mcversion"]?.ToString();
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, $"[BulkUpdate] 读取 mcmod.info 失败：{jarPath}", ModBase.LogLevel.Debug);
            return null;
        }
    }

    /// <summary>约束是否是一个裸版本（无运算符、无区间括号、无通配），需按精确版本判断。</summary>
    private static bool IsBareVersion(string constraint)
    {
        var t = constraint.Trim();
        if (t.Length == 0) return false;
        if (t.Contains("||")) return false;
        if (t.StartsWith("[") || t.StartsWith("(")) return false;
        if (t.IndexOfAny(new[] { '>', '<', '~', '^', '*' }) >= 0) return false;
        return McConstraintMatcher.HasComparableBound(t);
    }

    /// <summary>
    ///     在实例的 mods 目录里，把指定 Mod 的文件改名为 <c>.disabled</c>（仅改新实例，不动源实例）。
    /// </summary>
    private static int DisableModsInInstance(McInstance instance, List<IncompatMod> mods)
    {
        var modsDir = Path.Combine(instance.PathIndie, "mods");
        if (!Directory.Exists(modsDir)) return 0;

        var disabled = 0;
        foreach (var mod in mods)
        {
            try
            {
                var target = Path.Combine(modsDir, mod.RelativePath);
                if (!File.Exists(target)) continue;
                if (target.EndsWithF(".disabled", true) || target.EndsWithF(".old", true)) continue;

                var candDisabled = target + ".disabled";
                var candOld = target + ".old";
                var dest = File.Exists(candOld) ? candOld : candDisabled;
                if (File.Exists(dest))
                    dest = File.Exists(candDisabled) ? candOld : candDisabled;
                if (File.Exists(dest)) continue;

                File.Move(target, dest);
                disabled++;
                ModBase.Log($"[BulkUpdate] 已在新实例禁用不兼容 Mod：{mod.DisplayName}");
            }
            catch (Exception ex)
            {
                ModBase.Log(ex, $"[BulkUpdate] 禁用 Mod 失败：{mod.DisplayName}", ModBase.LogLevel.Debug);
            }
        }

        if (disabled > 0)
            ModBase.Log($"[BulkUpdate] 已在新实例共禁用 {disabled} 个不兼容 Mod");
        return disabled;
    }

    /// <summary>
    ///     为升级构造安装请求，并自动为旧实例的每个加载器挑选**支持目标 MC 版本的最新版本**。<br/>
    ///     分支说明：<br/>
    ///     · 这样新实例自带 mod 端（Forge/Fabric/…），迁移过去的 mod 可以直接使用 ——
    ///       而不是只装原版再搬 mod（那样 mod 根本用不了）。<br/>
    ///     · 加载器版本与游戏版本强绑定，所以不是照搬旧版本号，而是重新查列表挑最新。<br/>
    ///     · 任何单个加载器选版本失败都不阻断其它加载器；失败的记入 <paramref name="skipped" />。
    /// </summary>
    private static ModDownloadLib.McInstallRequest BuildUpgradeRequest(McInstance oldInstance, string latestVersion,
        out List<string> skipped)
    {
        skipped = new List<string>();
        var info = oldInstance.Info;

        var request = new ModDownloadLib.McInstallRequest
        {
            targetInstanceName = latestVersion,
            targetInstanceFolder = $"{ModFolder.mcFolderSelected}versions\\{latestVersion}\\",
            minecraftName = latestVersion,
            minecraftJson = GetVersionJsonUrl(latestVersion)
        };

        // ── Forge（含 Cleanroom 走独立入口）──
        if (info.HasForge)
        {
            var v = PickForgeVersion(latestVersion);
            if (v is not null) request.forgeVersion = v;
            else skipped.Add("Forge");
        }

        if (info.HasNeoForge)
        {
            var entry = PickNeoForgeVersion(latestVersion);
            if (entry is not null) request.neoForgeEntry = entry;
            else skipped.Add("NeoForge");
        }

        if (info.HasCleanroom)
        {
            var entry = PickCleanroomVersion(latestVersion);
            if (entry is not null) request.cleanroomEntry = entry;
            else skipped.Add("Cleanroom");
        }

        if (info.HasLiteLoader)
        {
            var entry = PickLiteLoaderVersion(latestVersion);
            if (entry is not null) request.liteLoaderEntry = entry;
            else skipped.Add("LiteLoader");
        }

        if (info.HasFabric)
        {
            var v = PickFabricVersion(latestVersion);
            if (v is not null) request.fabricVersion = v;
            else skipped.Add("Fabric");
        }

        if (info.HasLegacyFabric)
        {
            var v = PickLegacyFabricVersion(latestVersion);
            if (v is not null) request.legacyFabricVersion = v;
            else skipped.Add("Legacy Fabric");
        }

        // LabyMod 需要 channel + commit ref，自动挑选成本高，这里跳过并明确告知
        if (info.HasLabyMod)
            skipped.Add("LabyMod");

        return request;
    }

    /// <summary>从官方 Forge maven 取指定 MC 版本的最新 Forge 版本号。</summary>
    private static string? PickForgeVersion(string mcVersion)
    {
        try
        {
            var url = $"https://files.minecraftforge.net/maven/net/minecraftforge/forge/index_{mcVersion}.html";
            var html = PCL.Network.Requester.FetchString(url, new PCL.Network.RequestParam
            {
                UseBrowserUserAgent = true, Encoding = System.Text.Encoding.Default
            });
            if (string.IsNullOrEmpty(html)) return null;

            // 文件名形如 forge-1.21.1-52.0.123-1.21.1.jar，取中间的版本段
            var regex = new System.Text.RegularExpressions.Regex(
                $@"forge-{System.Text.RegularExpressions.Regex.Escape(mcVersion)}-([0-9][0-9.]*)-{System.Text.RegularExpressions.Regex.Escape(mcVersion)}\.jar",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            string? best = null;
            var bestVersion = new System.Version(0, 0);
            foreach (System.Text.RegularExpressions.Match m in regex.Matches(html))
            {
                if (!System.Version.TryParse(m.Groups[1].Value, out var v)) continue;
                if (v > bestVersion)
                {
                    bestVersion = v;
                    best = m.Groups[1].Value;
                }
            }
            return best;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[BulkUpdate] 获取 Forge 版本失败", ModBase.LogLevel.Debug);
            return null;
        }
    }

    /// <summary>从 NeoForge 列表取支持指定 MC 版本的最新条目。</summary>
    private static ModDownload.DlNeoForgeListEntry? PickNeoForgeVersion(string mcVersion)
    {
        try
        {
            if (ModDownload.dlNeoForgeListLoader.State != ModBase.LoadState.Finished)
                ModDownload.dlNeoForgeListLoader.WaitForExit(null, isForceRestart: true);

            var list = ModDownload.dlNeoForgeListLoader.output.Value;
            if (list is null) return null;

            var candidates = list.Where(e => string.Equals(e.Inherit, mcVersion, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(e => e.version)
                .ToList();
            return candidates.FirstOrDefault();
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[BulkUpdate] 获取 NeoForge 版本失败", ModBase.LogLevel.Debug);
            return null;
        }
    }

    /// <summary>从 Cleanroom 列表取支持指定 MC 版本的最新条目。</summary>
    private static ModDownload.DlCleanroomListEntry? PickCleanroomVersion(string mcVersion)
    {
        try
        {
            if (ModDownload.dlCleanroomListLoader.State != ModBase.LoadState.Finished)
                ModDownload.dlCleanroomListLoader.WaitForExit(null, isForceRestart: true);

            var list = ModDownload.dlCleanroomListLoader.output.Value;
            if (list is null) return null;

            return list
                .Where(e => string.Equals(e.Inherit, mcVersion, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(e => e.version)
                .FirstOrDefault();
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[BulkUpdate] 获取 Cleanroom 版本失败", ModBase.LogLevel.Debug);
            return null;
        }
    }

    /// <summary>从 LiteLoader 列表取支持指定 MC 版本的最新条目。</summary>
    private static ModDownload.DlLiteLoaderListEntry? PickLiteLoaderVersion(string mcVersion)
    {
        try
        {
            if (ModDownload.dlLiteLoaderListLoader.State != ModBase.LoadState.Finished)
                ModDownload.dlLiteLoaderListLoader.WaitForExit(null, isForceRestart: true);

            var list = ModDownload.dlLiteLoaderListLoader.output.Value;
            if (list is null) return null;

            // 按发布时间倒序，取第一个匹配 MC 版本的
            return list
                .Where(e => string.Equals(e.Inherit, mcVersion, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(e => e.ReleaseTime, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[BulkUpdate] 获取 LiteLoader 版本失败", ModBase.LogLevel.Debug);
            return null;
        }
    }

    /// <summary>
    ///     从 Fabric 取支持指定 MC 版本的最新稳定 loader 版本号。<br/>
    ///     分支说明：<c>/v2/versions</c> 返回的 <c>loader</c> 项**不含 game 字段**，
    ///     无法判断它支持哪个 MC 版本（旧实现因此永远选不出版本，导致 Fabric 被跳过）。<br/>
    ///     必须改用按版本接口 <c>/v2/versions/loader/{mcVersion}</c>：它返回裸数组，
    ///     每项的 <c>loader.version</c> / <c>loader.stable</c> 即对应该 MC 版本的 loader。
    /// </summary>
    private static string? PickFabricVersion(string mcVersion)
    {
        try
        {
            var json = FetchFabricLoaderVersions(mcVersion);
            if (json is not JsonArray loaders || loaders.Count == 0) return null;

            // 数组按新版本在前排序，取第一个稳定 loader
            foreach (var node in loaders)
            {
                if (node is not JsonObject item) continue;
                if (item["loader"] is not JsonObject loaderObj) continue;
                if (loaderObj["stable"] is not JsonValue sv || !sv.TryGetValue<bool>(out var isStable) || !isStable)
                    continue;

                var ver = loaderObj["version"]?.ToString();
                if (!string.IsNullOrEmpty(ver)) return ver;
            }

            // 没有稳定版时退回第一项
            return loaders[0]?["loader"]?["version"]?.ToString();
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[BulkUpdate] 获取 Fabric 版本失败", ModBase.LogLevel.Debug);
            return null;
        }
    }

    /// <summary>
    ///     取指定 MC 版本的 Fabric loader 列表（裸数组）。<br/>
    ///     按「版本列表源」优先尝试官方或 BMCLAPI 镜像，失败则回退另一个。
    /// </summary>
    private static JsonNode? FetchFabricLoaderVersions(string mcVersion)
    {
        var official = $"https://meta.fabricmc.net/v2/versions/loader/{mcVersion}";
        var mirror = $"https://bmclapi2.bangbang93.com/fabric-meta/v2/versions/loader/{mcVersion}";
        var primary = Config.Download.VersionListSource == 1 ? mirror : official;
        var secondary = primary == official ? mirror : official;

        try
        {
            return PCL.Network.Requester.FetchJson(primary);
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[BulkUpdate] Fabric 首选源获取失败，尝试另一源", ModBase.LogLevel.Debug);
        }

        try
        {
            return PCL.Network.Requester.FetchJson(secondary);
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[BulkUpdate] Fabric 备用源获取失败", ModBase.LogLevel.Debug);
        }

        return null;
    }

    /// <summary>
    ///     从 Legacy Fabric 列表取支持指定 MC 版本的最新稳定 loader 版本号。<br/>
    ///     分支说明：Legacy Fabric 的 <c>loader</c> 项同样**不含 game 字段**，
    ///     且没有按版本接口，因此改用顶层 <c>game</c> 数组判断该 MC 版本是否被支持，
    ///     支持则取最新稳定 loader（数组按新版本在前排序）。
    /// </summary>
    private static string? PickLegacyFabricVersion(string mcVersion)
    {
        try
        {
            if (ModDownload.dlLegacyFabricListLoader.State != ModBase.LoadState.Finished)
                ModDownload.dlLegacyFabricListLoader.WaitForExit(null, isForceRestart: true);

            var json = ModDownload.dlLegacyFabricListLoader.output.Value;
            if (json?["loader"] is not JsonArray loaders) return null;

            // 先确认该 MC 版本被 Legacy Fabric 支持
            if (json?["game"] is not JsonArray games) return null;
            var supported = games.Any(g => g is JsonObject gv &&
                string.Equals(gv["version"]?.ToString(), mcVersion, StringComparison.OrdinalIgnoreCase));
            if (!supported) return null;

            foreach (var node in loaders)
            {
                if (node is not JsonObject item) continue;
                if (item["stable"] is not JsonValue sv || !sv.TryGetValue<bool>(out var isStable) || !isStable)
                    continue;

                var ver = item["version"]?.ToString();
                if (!string.IsNullOrEmpty(ver)) return ver;
            }

            return loaders[0]?["version"]?.ToString();
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[BulkUpdate] 获取 Legacy Fabric 版本失败", ModBase.LogLevel.Debug);
            return null;
        }
    }

    /// <summary>
    ///     执行批量更新：下载所有可更新文件，然后替换旧文件（旧文件进回收站）。<br/>
    ///     分支说明：逻辑取自 <c>PageInstanceCompResource.UpdateResource</c>，但去掉页面依赖，
    ///     以便 Mod 与资源包**合并成一次任务**执行，而不是开两个互不相干的任务。
    /// </summary>
    /// <param name="allUpdates">要更新的全部条目（Mod + 资源包）。</param>
    public static void Apply(IEnumerable<ModLocalComp.LocalCompFile> allUpdates)
    {
        var list = allUpdates.Where(f => f.UpdateFile is { Available: true }).ToList();
        if (list.Count == 0) return;

        var fileList = new List<PCL.Network.DownloadFile>();
        var fileCopyList = new Dictionary<string, string>();
        foreach (var entry in list)
        {
            var currentName = entry.compFile?.FileName ?? "";
            var newestName = entry.UpdateFile.FileName;
            var (currentReplace, newestReplace) = ShortenReplacedPart(currentName, newestName);

            var tempAddress = ModBase.pathTemp + @"DownloadedComp\" +
                              entry.FileName.Replace(currentReplace, newestReplace);
            var realAddress = ModBase.GetPathFromFullPath(entry.path) +
                              entry.FileName.Replace(currentReplace, newestReplace);
            fileList.Add(entry.UpdateFile.ToNetFile(tempAddress, ModComp.DownloadReason.Update));
            fileCopyList[tempAddress] = realAddress;
        }

        var finishedFileNames = new List<string>();
        var loaders = new List<ModLoader.LoaderBase>
        {
            new LoaderDownload(Lang.Text("Instance.Resource.Update.Task.DownloadFiles"), fileList)
                { ProgressWeight = list.Count * 1.5d },
            new ModLoader.LoaderTask<int, int>(Lang.Text("Instance.Resource.Update.Task.ReplaceFiles"), _ =>
            {
                try
                {
                    foreach (var entry in list)
                        if (File.Exists(entry.path))
                            FileSystem.DeleteFile(entry.path, UIOption.AllDialogs,
                                RecycleOption.SendToRecycleBin);

                    foreach (var pair in fileCopyList)
                    {
                        if (!File.Exists(pair.Key)) continue;
                        if (File.Exists(pair.Value))
                            FileSystem.DeleteFile(pair.Value, UIOption.AllDialogs,
                                RecycleOption.SendToRecycleBin);
                        if (Directory.Exists(ModBase.GetPathFromFullPath(pair.Value)))
                        {
                            File.Move(pair.Key, pair.Value);
                            finishedFileNames.Add(ModBase.GetFileNameFromPath(pair.Value));
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    ModBase.Log("[BulkUpdate] 替换旧版资源文件时被主动取消");
                }
            })
        };

        var loader = new ModLoader.LoaderCombo<int>(
            Lang.Text("Instance.Overall.BulkUpdate.Task"), loaders);
        loader.OnStateChanged = _ =>
        {
            switch (loader.State)
            {
                case ModBase.LoadState.Finished:
                    HintService.Hint(
                        Lang.Text("Instance.Resource.Update.SuccessMultiple", finishedFileNames.Count),
                        HintType.Success);
                    break;
                case ModBase.LoadState.Failed:
                    HintService.Hint(Lang.Text("Instance.Resource.Update.Failed", loader.Error.Message),
                        HintType.Error);
                    break;
                case ModBase.LoadState.Aborted:
                    HintService.Hint(Lang.Text("Instance.Resource.Update.Aborted"));
                    break;
                default:
                    return;
            }

            ModBase.RunInNewThread(() =>
            {
                foreach (var temp in fileCopyList.Keys)
                    if (File.Exists(temp))
                        File.Delete(temp);
            }, "Clean Bulk Update Cache", ThreadPriority.BelowNormal);
        };

        ModBase.Log($"[BulkUpdate] 开始更新 {list.Count} 个内容");
        loader.Start();
        ModLoader.LoaderTaskbarAdd(loader);
        ModMain.frmMain?.BtnExtraDownload.ShowRefresh();
        ModMain.frmMain?.BtnExtraDownload.Ribble();
    }

    /// <summary>
    ///     去掉新旧文件名中相同的前导/后导片段，只保留版本号差异部分，用于把旧名映射成新名。<br/>
    ///     逻辑与 <c>PageInstanceCompResource.UpdateResource</c> 保持一致。
    /// </summary>
    private static (string Current, string Newest) ShortenReplacedPart(string currentName, string newestName)
    {
        var current = currentName.Replace(".jar", "").Replace(".old", "").Replace(".disabled", "");
        var newest = newestName.Replace(".jar", "").Replace(".old", "").Replace(".disabled", "");
        var currentSegs = current.Split('-').ToList();
        var newestSegs = newest.Split('-').ToList();
        var shortened = false;

        while (currentSegs.Any() && newestSegs.Any() && currentSegs[0] == newestSegs[0])
        {
            currentSegs.RemoveAt(0);
            newestSegs.RemoveAt(0);
            shortened = true;
        }

        while (currentSegs.Any() && newestSegs.Any() && currentSegs[^1] == newestSegs[^1])
        {
            currentSegs.RemoveAt(currentSegs.Count - 1);
            newestSegs.RemoveAt(newestSegs.Count - 1);
            shortened = true;
        }

        return shortened && currentSegs.Any() && newestSegs.Any()
            ? (string.Join("-", currentSegs), string.Join("-", newestSegs))
            : (current, newest);
    }

    /// <summary>
    ///     从版本清单中找出指定版本的 <c>version.json</c> 下载地址。<br/>
    ///     分支说明：<c>mcInstall</c> 需要这个 URL 来拉取该版本的元数据；拿不到就返回 null，
    ///     让安装流程自己走官方索引（结果一样，只是多一次请求）。
    /// </summary>
    private static string? GetVersionJsonUrl(string versionName)
    {
        try
        {
            if (ModDownload.dlClientListLoader.State != ModBase.LoadState.Finished)
                ModDownload.dlClientListLoader.WaitForExit(null, isForceRestart: true);

            var json = ModDownload.dlClientListLoader.output.Value;
            if (json?["versions"] is not JsonArray versions) return null;

            foreach (var node in versions)
            {
                if (node is JsonObject entry && entry["id"]?.ToString() == versionName)
                    return entry["url"]?.ToString();
            }
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[BulkUpdate] 获取版本清单失败", ModBase.LogLevel.Debug);
        }
        return null;
    }

    /// <summary>
    ///     判断该实例是否开启了版本隔离。<br/>
    ///     分支说明：PCL 的 <see cref="McInstance.PathIndie" /> 在未隔离时就等于 Minecraft 根目录，
    ///     此时 mods / resourcepacks 是**所有实例共享**的 —— 升级会改写这些共享文件，
    ///     旧实例下次启动时内容就变了，所以这种情况下禁止升级。
    /// </summary>
    public static bool IsInstanceIsolated(McInstance instance)
    {
        try
        {
            if (instance is null) return false;
            return !string.Equals(
                Path.GetFullPath(instance.PathIndie).TrimEnd('\\'),
                Path.GetFullPath(ModFolder.mcFolderSelected).TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    ///     一键升级游戏本体：<br/>
    ///     ① 在最新版本下安装新实例，**并自动带上旧实例所用的加载器**（Compat 版）；
    ///     ② 把旧实例的 mods / 资源包复制到新实例的内容目录；<br/>
    ///     ③ 对新实例执行一键更新，把每个内容升到各自的最新版。<br/>
    ///     分支说明：<br/>
    ///     · Minecraft 没有「原地升级」，PCL 也没有该接口 —— 新建实例是唯一正路。<br/>
    ///     · **未开启版本隔离时直接拒绝**：此时 mods / resourcepacks 由所有实例共享，
    ///       升级过程中的「更新到最新版」会改写共享文件，导致旧实例内容也被改掉。<br/>
    ///     · 加载器不照搬旧版本号，而是重新查列表挑**支持目标版本的最新版**（Forge/NeoForge/
    ///       Cleanroom/LiteLoader/Fabric/Legacy Fabric），这样迁移过去的 mod 才能直接用。<br/>
    ///     · LabyMod 需要 channel + commit ref，自动挑选成本高，会明确告知已跳过。<br/>
    ///     · 存档不迁移（跨版本不兼容）。
    /// </summary>
    /// <param name="oldInstance">当前（要升级的）实例。</param>
    /// <param name="latestVersion">要安装的最新正式版版本号。</param>
    public static void UpgradeGame(McInstance oldInstance, string latestVersion)
    {
        try
        {
            // 前置拦截：未开启版本隔离时禁止升级
            if (!IsInstanceIsolated(oldInstance))
            {
                HintService.Hint(Lang.Text("Instance.Overall.BulkUpdate.Upgrade.NeedIsolation"), HintType.Error);
                ModBase.Log("[BulkUpdate] 该实例未开启版本隔离，已拒绝升级", ModBase.LogLevel.Hint);
                return;
            }

            var targetFolder = $"{ModFolder.mcFolderSelected}versions\\{latestVersion}\\";
            if (Directory.Exists(targetFolder))
            {
                if (ModMain.MyMsgBox(
                        Lang.Text("Instance.Overall.BulkUpdate.Upgrade.AlreadyExists"),
                        Lang.Text("Instance.Overall.BulkUpdate.Upgrade.Title"),
                        Lang.Text("Instance.Overall.BulkUpdate.Upgrade.Continue"),
                        Lang.Text("Common.Action.Cancel")) != 1)
                    return;
            }

            var request = BuildUpgradeRequest(oldInstance, latestVersion, out var skippedLoaders);
            if (skippedLoaders.Count > 0)
            {
                ModBase.Log($"[BulkUpdate] 以下加载器无法自动选版本，已跳过：{string.Join("、", skippedLoaders)}",
                    ModBase.LogLevel.Hint);
                if (ModMain.MyMsgBox(
                        Lang.Text("Instance.Overall.BulkUpdate.Upgrade.LoaderSkipped",
                            string.Join("、", skippedLoaders), latestVersion),
                        Lang.Text("Instance.Overall.BulkUpdate.Upgrade.Title"),
                        Lang.Text("Instance.Overall.BulkUpdate.Upgrade.Continue"),
                        Lang.Text("Common.Action.Cancel"), isWarn: true) != 1)
                    return;
            }

            // 分支说明：升级前检查旧实例的 Mod 是否兼容目标版本，把不兼容的列出，
            // 让用户在对话框里勾选要禁用的（默认全选）。只改新实例，旧实例保持原样。
            List<IncompatMod>? toDisable = null;
            try
            {
                // 本地解析 jar 元数据，放后台线程避免卡界面
                var incompat = Task.Run(() => FindIncompatMods(oldInstance, latestVersion))
                    .GetAwaiter().GetResult();

                if (incompat.Count > 0)
                {
                    var options = incompat
                        .Select(m => new MyListItem
                        {
                            Title = m.DisplayName,
                            Info = string.IsNullOrEmpty(m.Constraint)
                                ? m.FileName
                                : Lang.Text("Instance.Overall.BulkUpdate.Upgrade.IncompatInfo",
                                    m.FileName, m.Constraint)
                        })
                        .ToList();

                    // 默认全部勾选（勾选 = 要禁用）
                    foreach (var option in options) option.Checked = true;

                    var selected = ModMain.MyMsgBoxMultiSelect(
                        options,
                        Lang.Text("Instance.Overall.BulkUpdate.Upgrade.IncompatTitle", incompat.Count, latestVersion),
                        button1: Lang.Text("Instance.Overall.BulkUpdate.Upgrade.Continue"),
                        button2: Lang.Text("Common.Action.Cancel"),
                        isWarn: true);

                    if (selected is null) return;

                    toDisable = selected.Select(i => incompat[i]).ToList();
                }
            }
            catch (Exception ex)
            {
                ModBase.Log(ex, "[BulkUpdate] 兼容性检查失败，跳过该步骤继续升级", ModBase.LogLevel.Hint);
            }

            var subLoaders = ModDownloadLib.McInstallLoader(request, ignoreDump: true);
            if (subLoaders is null) return;

            var loader = new ModLoader.LoaderCombo<string>(
                Lang.Text("Instance.Overall.BulkUpdate.UpgradeTask", latestVersion), subLoaders);
            loader.OnStateChanged = obj =>
            {
                // 安装完成/失败/取消的统一收尾（清缓存、刷新实例列表、回滚等）
                ModDownloadLib.McInstallState(obj);

                if (loader.State != ModBase.LoadState.Finished) return;

                ModBase.RunInNewThread(() =>
                {
                    try
                    {
                        MigrateAndUpdate(oldInstance, latestVersion, toDisable);
                    }
                    catch (Exception ex)
                    {
                        ModBase.Log(ex, "[BulkUpdate] 迁移并更新失败", ModBase.LogLevel.Hint);
                        HintService.Hint(Lang.Text("Instance.Overall.BulkUpdate.Upgrade.Failed"),
                            HintType.Error);
                    }
                }, "Bulk Update Migration", ThreadPriority.BelowNormal);
            };

            loader.Start(targetFolder);
            ModLoader.LoaderTaskbarAdd(loader);
            ModMain.frmMain?.BtnExtraDownload.ShowRefresh();
            ModMain.frmMain?.BtnExtraDownload.Ribble();
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[BulkUpdate] 开始升级游戏本体失败", ModBase.LogLevel.Hint);
            HintService.Hint(Lang.Text("Instance.Overall.BulkUpdate.Upgrade.Failed"), HintType.Error);
        }
    }

    /// <summary>把旧实例的内容迁移到新实例，然后对新实例执行一键更新。</summary>
    /// <param name="oldInstance">旧实例（内容来源）。</param>
    /// <param name="latestVersion">新实例版本号。</param>
    /// <param name="toDisable">要在新实例中禁用的不兼容 Mod（仅改新实例，旧实例保持原样）。</param>
    private static void MigrateAndUpdate(McInstance oldInstance, string latestVersion,
        List<IncompatMod>? toDisable = null)
    {
        var newInstance = new McInstance(latestVersion);
        var oldRoot = oldInstance.PathIndie;
        var newRoot = newInstance.PathIndie;

        var copied = 0;
        if (!string.Equals(oldRoot, newRoot, StringComparison.OrdinalIgnoreCase))
        {
            // 分支说明：只迁移 mods 与资源包。
            // 存档跨版本不兼容（新 MC 不一定能打开旧存档，且可能写坏），故不自动复制；
            // 用户如需保留，可手动把旧实例 saves 文件夹复制过去。
            foreach (var folder in new[] { "mods", "resourcepacks" })
            {
                var src = Path.Combine(oldRoot, folder);
                if (!Directory.Exists(src)) continue;

                var dst = Path.Combine(newRoot, folder);
                if (Directory.Exists(dst) && folder != "PCL")
                {
                    // 目标已存在则只补缺失文件，避免覆盖用户已有内容
                    foreach (var file in Directory.EnumerateFiles(src, "*",
                                 System.IO.SearchOption.AllDirectories))
                    {
                        var rel = Path.GetRelativePath(src, file);
                        var target = Path.Combine(dst, rel);
                        if (!File.Exists(target))
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                            File.Copy(file, target);
                            copied++;
                        }
                    }
                    continue;
                }

                ModBase.CopyDirectory(src, dst);
                copied++;
            }
        }

        ModBase.Log($"[BulkUpdate] 内容迁移完成，共复制 {copied} 项");

        // 分支说明：在加载新实例前禁用用户勾选的不兼容 Mod（仅改新实例，旧实例不动）。
        if (toDisable is { Count: > 0 })
            DisableModsInInstance(newInstance, toDisable);

        newInstance.Load();
        var result = Scan(newInstance);
        if (result.TotalCount > 0)
            Apply(result.Mods.Concat(result.ResourcePacks));
        else
            HintService.Hint(Lang.Text("Instance.Overall.BulkUpdate.Upgrade.UpToDate"), HintType.Success);
    }
}
