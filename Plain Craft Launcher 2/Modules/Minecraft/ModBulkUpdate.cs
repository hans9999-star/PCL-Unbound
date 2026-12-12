using System.IO;
using System.Text.Json.Nodes;
using Microsoft.VisualBasic.FileIO;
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
    ///     一键升级游戏本体：<br/>
    ///     ① 在最新版本下安装一个**原版**新实例；<br/>
    ///     ② 把旧实例的 mods / 资源包复制到新实例的内容目录；<br/>
    ///     ③ 对新实例执行一键更新，把每个内容升到各自的最新版。<br/>
    ///     分支说明：<br/>
    ///     · Minecraft 没有「原地升级」，PCL 也没有该接口 —— 新建实例是唯一正路，所以这里是「重装 + 迁移 + 更新」。<br/>
    ///     · **加载器（Forge/Fabric/…）不自动复制**：加载器版本与游戏版本强绑定，照搬旧版本会直接损坏新实例。
    ///       如果旧实例带加载器，升级后需要在新实例上重新装对应加载器，届时 mod 才能用。<br/>
    ///     · 如果新旧实例共享同一个内容目录（PCL 默认把 mods/资源包放在 .minecraft 根目录），
    ///       则无需复制，直接在该目录更新即可。
    /// </summary>
    /// <param name="oldInstance">当前（要升级的）实例。</param>
    /// <param name="latestVersion">要安装的最新正式版版本号。</param>
    public static void UpgradeGame(McInstance oldInstance, string latestVersion)
    {
        try
        {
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

            var request = new ModDownloadLib.McInstallRequest
            {
                targetInstanceName = latestVersion,
                targetInstanceFolder = targetFolder,
                minecraftName = latestVersion,
                minecraftJson = GetVersionJsonUrl(latestVersion)
            };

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
                        MigrateAndUpdate(oldInstance, latestVersion);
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
    private static void MigrateAndUpdate(McInstance oldInstance, string latestVersion)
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

        newInstance.Load();
        var result = Scan(newInstance);
        if (result.TotalCount > 0)
            Apply(result.Mods.Concat(result.ResourcePacks));
        else
            HintService.Hint(Lang.Text("Instance.Overall.BulkUpdate.Upgrade.UpToDate"), HintType.Success);
    }
}
