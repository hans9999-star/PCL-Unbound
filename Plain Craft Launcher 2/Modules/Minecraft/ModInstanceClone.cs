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
///     - 实例的本地状态（收藏、图标、卡片分组等）不复制 —— 那是「另一个实例了」。
/// </summary>
internal static class ModInstanceClone
{
    /// <summary>
    ///     克隆实例。<br/>
    ///     会阻塞（大实例可能几 GB），调用方应放在后台线程。
    /// </summary>
    /// <param name="source">源实例。</param>
    /// <param name="newName">新实例名（同时作为文件夹名）。</param>
    /// <returns>克隆成功返回新实例路径；失败返回 null。</returns>
    public static string? Clone(McInstance source, string newName)
    {
        try
        {
            if (source is null || string.IsNullOrWhiteSpace(newName)) return null;

            var sourceDir = source.PathInstance.TrimEnd('\\');
            var newDir = Path.Combine(ModFolder.mcFolderSelected, "versions", newName);

            // 重名检测
            if (Directory.Exists(newDir))
            {
                ModBase.Log($"[Clone] 目标实例已存在：{newDir}", ModBase.LogLevel.Hint);
                return null;
            }

            // 目标名里不能有非法字符
            if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                ModBase.Log("[Clone] 实例名含非法字符", ModBase.LogLevel.Hint);
                return null;
            }

            ModBase.Log($"[Clone] 开始克隆：{sourceDir} → {newDir}");
            ModBase.CopyDirectory(sourceDir, newDir);

            // 重命名版本 JSON 与 jar（PCL 按「与文件夹同名」的 json 识别实例）
            var sourceName = Path.GetFileName(sourceDir);
            RenameInstanceFiles(newDir, sourceName, newName);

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
                ModLoader.LoaderFolderRunType.ForceRun, 1, @"versions\");

            ModBase.Log($"[Clone] 克隆完成：{newDir}");
            return newDir;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Clone] 克隆实例失败", ModBase.LogLevel.Hint);
            return null;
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
}
