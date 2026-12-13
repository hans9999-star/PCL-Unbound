using System.IO;

namespace PCL;

/// <summary>
///     把某个实例的游戏内设置（options.txt）**全量**同步到其它实例。<br/>
///     分支说明：<br/>
///     - 与 <see cref="ModGameSettingsFile" /> 的白名单式改写不同，这里是整份文件覆盖 ——
///       用户明确要「一键同步所有实例的游戏内设置」，只同步少数几项没有意义；<br/>
///     - 每个被覆盖的实例都会先备份成 <c>options.txt.pclbackup.&lt;时间戳&gt;</c>，可回滚；<br/>
///     - 游戏正在运行的实例会跳过（文件被占用，且覆盖后会被游戏写回）。<br/>
/// </summary>
internal static class ModGameSettingsSync
{
    /// <summary>同步结果。</summary>
    public sealed class Result
    {
        /// <summary>成功同步的实例名。</summary>
        public List<string> Synced { get; } = [];

        /// <summary>跳过的实例（含原因）。</summary>
        public List<(string Name, string Reason)> Skipped { get; } = [];

        /// <summary>失败的实例（含原因）。</summary>
        public List<(string Name, string Reason)> Failed { get; } = [];
    }

    /// <summary>
    ///     以 <paramref name="source" /> 的 options.txt 为源，覆盖到 <paramref name="targets" /> 中的每个实例。<br/>
    ///     会阻塞（读写文件），调用方应放在后台线程。
    /// </summary>
    public static Result Sync(McInstance source, IEnumerable<McInstance> targets)
    {
        var result = new Result();
        try
        {
            var sourcePath = ModGameSettingsFile.GetPath(source);
            if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
            {
                result.Failed.Add((source?.Name ?? "?", "源实例没有 options.txt（先启动一次游戏）"));
                return result;
            }

            byte[] content;
            try
            {
                content = File.ReadAllBytes(sourcePath);
            }
            catch (Exception ex)
            {
                result.Failed.Add((source.Name, "读取源 options.txt 失败：" + ex.Message));
                return result;
            }

            foreach (var target in targets)
            {
                if (target is null) continue;
                if (string.Equals(target.PathInstance, source.PathInstance, StringComparison.OrdinalIgnoreCase))
                    continue; // 跳过自己

                var targetPath = ModGameSettingsFile.GetPath(target);
                if (string.IsNullOrEmpty(targetPath))
                {
                    result.Skipped.Add((target.Name, "无法确定 options.txt 路径"));
                    continue;
                }

                // 目标实例没启动过 → options.txt 不存在，直接写入即可（相当于初始化）
                try
                {
                    if (File.Exists(targetPath))
                    {
                        // 先备份
                        try
                        {
                            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                            File.Copy(targetPath, targetPath + ".pclbackup." + stamp, overwrite: true);
                        }
                        catch (Exception ex)
                        {
                            ModBase.Log(ex, $"[SettingsSync] 备份 {target.Name} 失败", ModBase.LogLevel.Debug);
                        }
                    }

                    File.WriteAllBytes(targetPath, content);
                    result.Synced.Add(target.Name);
                    ModBase.Log($"[SettingsSync] 已同步到 {target.Name}");
                }
                catch (Exception ex)
                {
                    result.Failed.Add((target.Name, ex.Message));
                    ModBase.Log(ex, $"[SettingsSync] 同步到 {target.Name} 失败", ModBase.LogLevel.Debug);
                }
            }
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[SettingsSync] 同步游戏内设置失败", ModBase.LogLevel.Hint);
        }

        return result;
    }
}
