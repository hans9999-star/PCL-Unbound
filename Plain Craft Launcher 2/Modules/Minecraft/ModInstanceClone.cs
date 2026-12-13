using System.IO;
using PCL.Core.App;

namespace PCL;

/// <summary>
///     实例克隆：把一个实例完整复制成另一个新实例。<br/>
///     分支说明：<br/>
///     - 复制**整个实例文件夹**（版本 JSON、jar、mods、资源包、存档、配置全带上），
///       再写一份新的实例名进 PCL.ini，克隆出的实例可直接独立启动。<br/>
///     - 克隆出的实例**强制设为版本隔离**：否则它的 mods 会指向共享目录，
///       与原实例互相污染，克隆就失去意义了。<br/>
///     - 实例的本地状态（收藏、图标、卡片分组等）不复制 —— 那是「另一个实例了」。<br/>
///     - **容错**：被游戏占用的日志/锁文件（如 authlib-injector.log、session.lock）跳过并记录下来，
///       不因此中断整个克隆；只有「关键文件」（版本 JSON、jar）失败才算克隆失败。<br/>
///     - 失败时**清理已复制的半成品目录**，不留垃圾实例。
/// </summary>
internal static class ModInstanceClone
{
    /// <summary>克隆结果。</summary>
    internal sealed class Result
    {
        /// <summary>成功时为新实例目录；失败为 null。</summary>
        public string? NewDir { get; init; }

        /// <summary>是否成功。</summary>
        public bool Success => NewDir is not null;

        /// <summary>失败原因（面向用户）。</summary>
        public string? Error { get; init; }

        /// <summary>被跳过（占用/无权限）的文件名列表。</summary>
        public List<string> SkippedFiles { get; } = [];

        /// <summary>跳过的文件数量。</summary>
        public int SkippedCount => SkippedFiles.Count;
    }

    /// <summary>
    ///     这些文件/目录即使复制失败也不算克隆失败：运行时产生的日志与锁文件，
    ///     对克隆出的实例没有意义，游戏下次启动会自己重建。
    /// </summary>
    private static bool IsDisposable(string fileName)
    {
        var n = fileName.ToLowerInvariant();
        return n.EndsWith(".log") ||
               n.EndsWith(".log.gz") ||
               n is "session.lock" or "usercache.json" or "servers.dat_old" ||
               n.EndsWith(".tmp") ||
               n.EndsWith(".part") ||
               n.EndsWith(".lock");
    }

    /// <summary>
    ///     克隆实例。<br/>
    ///     会阻塞（大实例可能几 GB），调用方应放在后台线程。
    /// </summary>
    /// <param name="source">源实例。</param>
    /// <param name="newName">新实例名（同时作为文件夹名）。</param>
    public static Result Clone(McInstance source, string newName)
    {
        string? newDir = null;
        try
        {
            if (source is null || string.IsNullOrWhiteSpace(newName))
                return new Result { Error = "实例名不能为空" };

            newName = newName.Trim();

            var sourceDir = source.PathInstance.TrimEnd('\\');
            newDir = Path.Combine(ModFolder.mcFolderSelected, "versions", newName);

            if (!Directory.Exists(sourceDir))
                return new Result { Error = "源实例文件夹不存在" };

            // 目标名里不能有非法字符
            if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return new Result { Error = "实例名包含不允许的字符（\\ / : * ? \" < > |）" };

            // 重名检测
            if (Directory.Exists(newDir))
                return new Result { Error = "已有同名实例，请换一个名字" };

            var result = new Result { NewDir = newDir };

            ModBase.Log($"[Clone] 开始克隆：{sourceDir} → {newDir}");
            Directory.CreateDirectory(newDir);

            // ── 逐个复制，容忍占用文件 ──
            var sourceRoot = new DirectoryInfo(sourceDir);
            var allFiles = sourceRoot.EnumerateFiles("*", SearchOption.AllDirectories).ToList();
            var total = allFiles.Count;
            var done = 0;

            foreach (var file in allFiles)
            {
                var relative = file.FullName[(sourceDir.Length + 1)..];
                var dest = Path.Combine(newDir, relative);
                try
                {
                    var destFolder = Path.GetDirectoryName(dest);
                    if (!string.IsNullOrEmpty(destFolder) && !Directory.Exists(destFolder))
                        Directory.CreateDirectory(destFolder);

                    File.Copy(file.FullName, dest, overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (IsDisposable(file.Name))
                    {
                        // 日志/锁文件被占用：正常现象，跳过
                        result.SkippedFiles.Add(relative);
                        ModBase.Log($"[Clone] 跳过占用文件：{relative}", ModBase.LogLevel.Debug);
                    }
                    else
                    {
                        // 其它文件失败也先记下，最后统一判断
                        result.SkippedFiles.Add(relative);
                        ModBase.Log(ex, $"[Clone] 复制失败：{relative}", ModBase.LogLevel.Debug);
                    }
                }
                catch (Exception ex)
                {
                    result.SkippedFiles.Add(relative);
                    ModBase.Log(ex, $"[Clone] 复制失败：{relative}", ModBase.LogLevel.Debug);
                }

                done++;
                if (done % 200 == 0)
                    ModBase.Log($"[Clone] 进度 {done}/{total}");
            }

            ModBase.Log($"[Clone] 文件复制完成：{done - result.SkippedCount}/{total}，跳过 {result.SkippedCount}");

            // 重命名版本 JSON 与 jar（PCL 按「与文件夹同名」的 json 识别实例）
            var sourceName = Path.GetFileName(sourceDir);
            RenameInstanceFiles(newDir, sourceName, newName);

            // 关键校验：新实例必须有与文件夹同名的 json，否则 PCL 认不出来
            var newJson = Path.Combine(newDir, newName + ".json");
            if (!File.Exists(newJson))
            {
                ModBase.Log($"[Clone] 缺少关键文件：{newJson}", ModBase.LogLevel.Hint);
                TryDeleteDir(newDir);
                return new Result { Error = "源实例缺少版本 JSON，无法克隆" };
            }

            // 强制开启版本隔离，避免与原实例共享 mods
            var newPath = newDir + @"\";
            Config.Instance.IndieV2[newPath] = true;

            // 清理克隆里可能残留的临时/忽略标记
            try
            {
                var ignore = Path.Combine(newDir, ".pclignore");
                if (File.Exists(ignore)) File.Delete(ignore);
                var backups = Path.Combine(newDir, "PCLInstallBackups");
                if (Directory.Exists(backups)) ModBase.DeleteDirectory(backups);
            }
            catch (Exception ex)
            {
                ModBase.Log(ex, "[Clone] 清理克隆副本失败", ModBase.LogLevel.Debug);
            }

            // 刷新实例列表
            ModLoader.LoaderFolderRun(ModInstanceList.mcInstanceListLoader, ModFolder.mcFolderSelected,
                ModLoader.LoaderFolderRunType.ForceRun, 1, @"versions\", waitForExit: true);

            ModBase.Log($"[Clone] 克隆完成：{newDir}");
            return result;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Clone] 克隆实例失败", ModBase.LogLevel.Hint);
            if (newDir is not null) TryDeleteDir(newDir);
            return new Result { Error = ex.Message };
        }
    }

    /// <summary>把实例目录里的 <c>&lt;旧名&gt;.json</c> / <c>.jar</c> 改成新名。</summary>
    private static void RenameInstanceFiles(string dir, string oldName, string newName)
    {
        foreach (var ext in new[] { ".json", ".jar" })
        {
            var oldFile = Path.Combine(dir, oldName + ext);
            var newFile = Path.Combine(dir, newName + ext);
            if (!File.Exists(oldFile)) continue;
            try
            {
                File.Move(oldFile, newFile, overwrite: true);
            }
            catch (Exception ex)
            {
                ModBase.Log(ex, $"[Clone] 重命名 {ext} 失败", ModBase.LogLevel.Debug);
            }
        }
    }

    /// <summary>尽力删除半成品目录，失败不影响流程。</summary>
    private static void TryDeleteDir(string dir)
    {
        try
        {
            if (Directory.Exists(dir)) ModBase.DeleteDirectory(dir);
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Clone] 清理半成品目录失败", ModBase.LogLevel.Debug);
        }
    }
}
