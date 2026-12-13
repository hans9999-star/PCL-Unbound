using System.IO;
using PCL.Core.App;
using System.IO.Compression;

namespace PCL;

/// <summary>
///     世界（存档）自动备份。<br/>
///     分支说明：<br/>
///     - 按用户设定的**间隔分钟数**定时把 <c>saves\</c> 打包成 zip，存到
///       <c>PCL/WorldBackup/&lt;实例名&gt;/&lt;时间戳&gt;.zip</c>。<br/>
///     - 只在该实例**正在运行游戏**时才备份（游戏没跑时存档不会变，备份没有意义且白占空间）。<br/>
///     - 每个实例最多保留 N 份，超出后删最旧的。<br/>
///     - 世界可能很大，打包放到后台线程，不阻塞 UI。
/// </summary>
internal static class ModWorldBackup
{
    /// <summary>备份根目录。</summary>
    public static string BackupRoot => Path.Combine(ModBase.exePath, "PCL", "WorldBackup");

    /// <summary>某实例的备份目录。</summary>
    public static string GetBackupDir(McInstance instance) =>
        Path.Combine(BackupRoot, instance is null ? "Unknown" : Sanitize(instance.Name));

    private static Timer? _timer;
    private static readonly object _lock = new();
    private static bool _running;

    /// <summary>启动定时备份（若已启动则不重复）。</summary>
    public static void Start()
    {
        lock (_lock)
        {
            Stop();
            var minutes = Config.Setting.WorldBackupIntervalMinutes;
            if (minutes <= 0) return; // 0 = 关闭

            _timer = new Timer(_ => Tick(), null, TimeSpan.FromMinutes(minutes), TimeSpan.FromMinutes(minutes));
            ModBase.Log($"[WorldBackup] 已启用自动备份，间隔 {minutes} 分钟",
                ModBase.LogLevel.Debug);
        }
    }

    /// <summary>停止定时备份。</summary>
    public static void Stop()
    {
        lock (_lock)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }

    /// <summary>配置变更后重新装载定时器。</summary>
    public static void Reload() => Start();

    private static void Tick()
    {
        // 上一个备份还没跑完就跳过这一轮，避免堆积
        if (_running) return;

        try
        {
            // 只有游戏在跑时才备份（存档才会变）
            var instance = ModInstanceList.McMcInstanceSelected;
            if (instance is null || !ModLaunch.isLaunching) return;

            var savesDir = Path.Combine(instance.PathIndie, "saves");
            if (!Directory.Exists(savesDir)) return;

            var worlds = Directory.GetDirectories(savesDir);
            if (worlds.Length == 0) return;

            _running = true;
            DoBackup(instance, savesDir);
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[WorldBackup] 自动备份失败", ModBase.LogLevel.Hint);
        }
        finally
        {
            _running = false;
        }
    }

    /// <summary>执行一次备份（也供「立即备份」按钮调用）。</summary>
    /// <returns>生成的备份文件路径；失败返回 null。</returns>
    public static string? BackupNow(McInstance instance)
    {
        if (instance is null) return null;
        var savesDir = Path.Combine(instance.PathIndie, "saves");
        if (!Directory.Exists(savesDir)) return null;
        return DoBackup(instance, savesDir);
    }

    private static string? DoBackup(McInstance instance, string savesDir)
    {
        var dir = GetBackupDir(instance);
        Directory.CreateDirectory(dir);

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var zipPath = Path.Combine(dir, stamp + ".zip");
        var tempZip = zipPath + ".tmp";

        try
        {
            Directory.CreateDirectory(dir);
            ZipFile.CreateFromDirectory(savesDir, tempZip, CompressionLevel.Fastest, includeBaseDirectory: false);
            File.Move(tempZip, zipPath, true);

            CleanupOld(dir);
            ModBase.Log($"[WorldBackup] 已备份存档：{zipPath}");
            return zipPath;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[WorldBackup] 备份存档失败", ModBase.LogLevel.Hint);
            try
            {
                if (File.Exists(tempZip)) File.Delete(tempZip);
            }
            catch
            {
                // 忽略清理失败
            }
            return null;
        }
    }

    /// <summary>删除超出保留数量的旧备份（按文件名时间戳排序，最旧的先删）。</summary>
    private static void CleanupOld(string dir)
    {
        try
        {
            var keep = Math.Max(1, Config.Setting.WorldBackupKeepCount);
            var files = Directory.GetFiles(dir, "*.zip")
                .OrderByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var file in files.Skip(keep))
            {
                try
                {
                    File.Delete(file);
                    ModBase.Log($"[WorldBackup] 已清理旧备份：{Path.GetFileName(file)}", ModBase.LogLevel.Debug);
                }
                catch (Exception ex)
                {
                    ModBase.Log(ex, "[WorldBackup] 清理旧备份失败", ModBase.LogLevel.Debug);
                }
            }
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[WorldBackup] 清理备份目录失败", ModBase.LogLevel.Debug);
        }
    }

    /// <summary>列出某实例已有的备份（新→旧）。</summary>
    public static List<FileInfo> ListBackups(McInstance instance)
    {
        try
        {
            var dir = GetBackupDir(instance);
            if (!Directory.Exists(dir)) return [];
            return Directory.GetFiles(dir, "*.zip")
                .Select(f => new FileInfo(f))
                .OrderByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    private static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Where(c => !invalid.Contains(c)).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? "Instance" : cleaned;
    }
}
