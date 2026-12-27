using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using PCL.Network;

namespace PCL;

/// <summary>
///     基岩版内容包（材质包 / Addon 行为包）的下载与安装。<br/>
///     分支说明（数据源调研结论）：<br/>
///     · CurseForge 有独立的 Minecraft Bedrock 分区，<b>gameId=78022</b>；<br/>
///       - 材质包：<c>Texture Packs</c> 主分类（classId=4987）在 API 侧是空的，
///         实际内容在子分类 <c>classId=6929</c>（约 7285 项）；<br/>
///       - Addon（行为包/模组）：主分类 <c>Addons</c>（classId=4984）。<br/>
///     · 走 <see cref="ModDownload.DlModRequest{T}" /> —— 它自动把请求转发到
///       mcimirror 镜像（已验证镜像对 Bedrock 分区透传可用），官方源失败时兜底。<br/>
///     · 安装方式：<c>.mcpack</c> / <c>.mcaddon</c>（ZIP）复制/解压到基岩版数据目录的
///       <c>resource_packs\</c> 或 <c>behavior_packs\</c>，游戏下次启动时自动导入。<br/>
///     · 基岩版数据目录按包家族名区分：<c>%LOCALAPPDATA%\Packages\&lt;PackageFamilyName&gt;\LocalState\games\com.mojang</c>。
/// </summary>
public static class ModBedrockPack
{
    /// <summary>CurseForge 的 Minecraft Bedrock 游戏 ID。</summary>
    public const int GameId = 78022;

    /// <summary>Bedrock 分区的「Texture Packs」内容子分类。</summary>
    public const int ClassIdTexturePacks = 6929;

    /// <summary>Bedrock 分区的「Addons」（行为包/模组）分类。</summary>
    public const int ClassIdAddons = 4984;

    /// <summary>搜索页大小（与 Java 版资源下载页一致）。</summary>
    public const int PageSize = 40;

    /// <summary>搜索排序方式。</summary>
    public enum PackSort
    {
        /// <summary>下载量（CurseForge sortField=6）。</summary>
        Downloads = 0,

        /// <summary>相关性（CurseForge sortField=4）。</summary>
        Relevance = 1,

        /// <summary>最新发布（CurseForge sortField=11）。</summary>
        Newest = 2,

        /// <summary>最近更新（CurseForge sortField=3）。</summary>
        Updated = 3
    }

    /// <summary>CurseForge 排序字段映射。</summary>
    private static int SortFieldOf(PackSort sort) => sort switch
    {
        PackSort.Relevance => 4,
        PackSort.Newest => 11,
        PackSort.Updated => 3,
        _ => 6
    };

    /// <summary>搜索结果：结果列表 + 总数（用于分页）。</summary>
    public sealed class PackSearchResult
    {
        /// <summary>当前页内容包。</summary>
        public List<PackProject> Projects { get; init; } = [];

        /// <summary>总结果数（0 表示未知）。</summary>
        public int TotalCount { get; init; }
    }

    /// <summary>一个内容包分类（CurseForge 平级/可重叠标签）。</summary>
    public sealed class PackCategory
    {
        /// <summary>分类 ID。</summary>
        public int Id { get; init; }

        /// <summary>英文名称（来自 CurseForge）。</summary>
        public string Name { get; init; } = "";

        /// <summary>父分类 ID（无父级时为自身 classId）。</summary>
        public int ParentId { get; init; }
    }

    /// <summary>一个基岩版内容包工程。</summary>
    public sealed class PackProject
    {
        /// <summary>CurseForge 数字 ID。</summary>
        public string Id { get; init; } = "";

        /// <summary>名称。</summary>
        public string Name { get; init; } = "";

        /// <summary>简介。</summary>
        public string Summary { get; init; } = "";

        /// <summary>Slug（用于拼 CurseForge 网页地址）。</summary>
        public string Slug { get; init; } = "";

        /// <summary>项目官网地址。</summary>
        public string WebsiteUrl { get; init; } = "";

        /// <summary>缩略图（media.forgecdn.net，MyImage 支持 http Logo）。</summary>
        public string LogoUrl { get; init; } = "";

        /// <summary>下载量。</summary>
        public long DownloadCount { get; init; }

        /// <summary>首次发布时间（UTC）。</summary>
        public DateTime ReleasedAt { get; init; }

        /// <summary>最后更新时间（UTC，优先于首次发布时间展示）。</summary>
        public DateTime LastUpdate { get; init; }

        /// <summary>内容包携带的分类标签。</summary>
        public List<PackCategory> Categories { get; init; } = [];

        /// <summary>主文件（最新可用文件）。</summary>
        public PackFile? MainFile { get; init; }
    }

    /// <summary>一个可下载的内容包文件。</summary>
    public sealed class PackFile
    {
        public int FileId { get; init; }
        public string FileName { get; init; } = "";
        public string DownloadUrl { get; init; } = "";
        public long SizeBytes { get; init; }
    }

    /// <summary>
    ///     搜索 Bedrock 内容包。<br/>
    ///     关键词为空时返回按当前排序的列表（下载量默认）。
    /// </summary>
    /// <param name="keyword">搜索关键词；空为热门。中文关键词无效（CurseForge 只接受英文）。</param>
    /// <param name="sort">排序方式。</param>
    /// <param name="categoryId">分类 ID；null 表示全部分类。</param>
    /// <param name="classId">分类 ID：材质包 6929 / Addon 4984。</param>
    /// <param name="page">页码（0 起）。</param>
    /// <param name="pageSize">每页数量。</param>
    public static PackSearchResult Search(string keyword, PackSort sort = PackSort.Downloads,
        int? categoryId = null, int classId = ClassIdTexturePacks, int page = 0, int pageSize = PageSize)
    {
        var url =
            $"https://api.curseforge.com/v1/mods/search?gameId={GameId}&classId={classId}" +
            $"&sortField={SortFieldOf(sort)}&sortOrder=desc&pageSize={Math.Max(1, pageSize)}";
        if (!string.IsNullOrWhiteSpace(keyword))
            url += "&searchFilter=" + Uri.EscapeDataString(keyword.Trim());
        if (categoryId is > 0)
            url += "&categoryId=" + categoryId.Value;
        if (page > 0)
            url += "&index=" + page * pageSize;

        var json = RequestWithRetry(url);
        var data = json["data"] as JsonArray ?? [];

        var result = new List<PackProject>();
        foreach (var item in data)
        {
            if (item is not JsonObject obj) continue;

            var mainFile = PickMainFile(obj["latestFiles"] as JsonArray);
            result.Add(new PackProject
            {
                Id = obj["id"]?.ToString() ?? "",
                Name = obj["name"]?.ToString() ?? "",
                Summary = obj["summary"]?.ToString() ?? "",
                Slug = obj["slug"]?.ToString() ?? "",
                WebsiteUrl = (obj["links"] as JsonObject)?["websiteUrl"]?.ToString() ?? "",
                LogoUrl = GetLogoUrl(obj["logo"] as JsonObject),
                DownloadCount = obj["downloadCount"] is JsonValue dv && dv.TryGetValue<long>(out var count) ? count : 0,
                ReleasedAt = ReadDate(obj, "dateReleased"),
                LastUpdate = ReadDate(obj, "dateModified"),
                Categories = ReadCategories(obj["categories"] as JsonArray),
                MainFile = mainFile
            });
        }

        var total = json["pagination"]?["totalCount"] is JsonValue pv && pv.TryGetValue<int>(out var totalCount)
            ? Math.Max(0, totalCount)
            : result.Count;

        return new PackSearchResult { Projects = result, TotalCount = total };
    }

    /// <summary>拉取指定 classId 下的分类列表（动态；失败返回空列表，不抛异常）。</summary>
    public static List<PackCategory> CategoriesGet(int classId)
    {
        var url = $"https://api.curseforge.com/v1/categories?gameId={GameId}&classId={classId}";
        try
        {
            var json = RequestWithRetry(url);
            var data = json["data"] as JsonArray;
            if (data is null || data.Count == 0) return [];
            var result = new List<PackCategory>(data.Count);
            foreach (var item in data)
            {
                if (item is not JsonObject obj) continue;
                result.Add(new PackCategory
                {
                    Id = obj["id"]?.GetValue<int>() ?? 0,
                    Name = obj["name"]?.ToString() ?? "",
                    ParentId = obj["parentCategoryId"]?.GetValue<int>() ?? classId
                });
            }
            return result;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 拉取分类列表失败", ModBase.LogLevel.Developer);
            return [];
        }
    }

    private static DateTime ReadDate(JsonObject obj, string key)
        => obj[key] is JsonValue v && v.TryGetValue<DateTime>(out var dt) ? dt : DateTime.MinValue;

    private static List<PackCategory> ReadCategories(JsonArray? categories)
    {
        var result = new List<PackCategory>();
        if (categories is null) return result;
        foreach (var item in categories)
        {
            if (item is not JsonObject obj) continue;
            var id = obj["id"]?.GetValue<int>() ?? 0;
            if (id <= 0) continue;
            result.Add(new PackCategory
            {
                Id = id,
                Name = obj["name"]?.ToString() ?? "",
                ParentId = obj["parentCategoryId"]?.GetValue<int>() ?? 0
            });
        }
        return result;
    }

    /// <summary>内置兜底分类表：材质包 classId=6929（与 CurseForge API 返回一致）。</summary>
    public static List<PackCategory> GetDefaultTextureCategories()
    {
        return
        [
            new() { Id = 6937, Name = "x64", ParentId = 6929 },
            new() { Id = 6938, Name = "x128", ParentId = 6929 },
            new() { Id = 6930, Name = "Miscellaneous", ParentId = 6929 },
            new() { Id = 6935, Name = "x16", ParentId = 6929 },
            new() { Id = 6931, Name = "PvP", ParentId = 6929 },
            new() { Id = 6933, Name = "Simplistic", ParentId = 6929 },
            new() { Id = 6936, Name = "x32", ParentId = 6929 },
            new() { Id = 6934, Name = "Themed", ParentId = 6929 },
            new() { Id = 6932, Name = "Realistic", ParentId = 6929 },
            new() { Id = 6939, Name = "Shaders", ParentId = 6929 },
            new() { Id = 8952, Name = "ModJam 2025", ParentId = 6929 },
            new() { Id = 10747, Name = "GUI", ParentId = 6929 },
            new() { Id = 11330, Name = "3D Packs", ParentId = 6929 },
            new() { Id = 11332, Name = "Enhanced Visuals", ParentId = 6929 },
            new() { Id = 11333, Name = "Performance", ParentId = 6929 },
            new() { Id = 11331, Name = "Utility", ParentId = 6929 }
        ];
    }

    /// <summary>内置兜底分类表：Addon classId=4984（顶层标签优先，子标签紧随其后）。</summary>
    public static List<PackCategory> GetDefaultAddonCategories()
    {
        return
        [
            new() { Id = 8834, Name = "Armor, Tools, and Weapons", ParentId = 4984 },
            new() { Id = 8833, Name = "Horror", ParentId = 4984 },
            new() { Id = 8829, Name = "Magic", ParentId = 4984 },
            new() { Id = 4987, Name = "Texture Packs", ParentId = 4984 },
            new() { Id = 4993, Name = "PvP", ParentId = 4987 },
            new() { Id = 4986, Name = "Maps", ParentId = 4984 },
            new() { Id = 8837, Name = "Performance", ParentId = 4984 },
            new() { Id = 8831, Name = "Survival", ParentId = 4984 },
            new() { Id = 4991, Name = "Mobs", ParentId = 4989 },
            new() { Id = 4995, Name = "Simplistic", ParentId = 4987 },
            new() { Id = 8826, Name = "Technology", ParentId = 4984 },
            new() { Id = 4994, Name = "Realistic", ParentId = 4987 },
            new() { Id = 4997, Name = "Themed", ParentId = 4987 },
            new() { Id = 8827, Name = "Roleplay", ParentId = 4984 },
            new() { Id = 8835, Name = "Multiplayer", ParentId = 4984 },
            new() { Id = 8828, Name = "Fantasy", ParentId = 4984 },
            new() { Id = 8830, Name = "Vanilla+", ParentId = 4984 },
            new() { Id = 8836, Name = "Food", ParentId = 4984 },
            new() { Id = 4992, Name = "Data Packs", ParentId = 4984 },
            new() { Id = 8832, Name = "Utility", ParentId = 4984 },
            new() { Id = 4989, Name = "Skins", ParentId = 4984 },
            new() { Id = 4996, Name = "Miscellaneous", ParentId = 4987 },
            new() { Id = 8825, Name = "Cosmetics", ParentId = 4984 },
            new() { Id = 8940, Name = "ModJam 2025", ParentId = 4984 },
            new() { Id = 9257, Name = "Minecraft Addon Maker", ParentId = 4984 },
            new() { Id = 4990, Name = "Players", ParentId = 4989 }
        ];
    }

    /// <summary>
    ///     带重试的 CurseForge 请求：镜像源偶发 502，快速重试几次以提升成功率。
    /// </summary>
    private static JsonObject RequestWithRetry(string url)
    {
        Exception? last = null;
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                return ModDownload.DlModRequest<JsonObject>(url) ?? new JsonObject();
            }
            catch (Exception ex)
            {
                last = ex;
                if (attempt < 3) System.Threading.Thread.Sleep(300 + attempt * 300);
            }
        }

        throw last ?? new Exception("[Bedrock] CurseForge 请求失败：" + url);
    }

    /// <summary>取一个工程的完整文件列表（包含历史版本），供版本选择使用。</summary>
    public static List<PackFile> FilesGet(string projectId)
    {
        var json = ModDownload.DlModRequest<JsonObject>(
            $"https://api.curseforge.com/v1/mods/{projectId}/files?pageSize=100");
        var data = json["data"] as JsonArray ?? [];

        var result = new List<PackFile>();
        foreach (var item in data)
        {
            if (item is not JsonObject obj) continue;
            var url = obj["downloadUrl"]?.ToString() ?? "";
            if (string.IsNullOrEmpty(url)) continue;

            result.Add(new PackFile
            {
                FileId = obj["id"]?.GetValue<int>() ?? 0,
                FileName = obj["fileName"]?.ToString() ?? "",
                DownloadUrl = url,
                SizeBytes = obj["fileLength"]?.GetValue<long>() ?? 0
            });
        }

        return result;
    }

    /// <summary>一个已安装在基岩版数据目录里的内容包。</summary>
    public sealed class InstalledPack
    {
        /// <summary>目录名（resource_packs / behavior_packs 下的子目录）。</summary>
        public string FolderName { get; init; } = "";

        /// <summary>完整路径。</summary>
        public string Path { get; init; } = "";

        /// <summary>包名（manifest header.name）。</summary>
        public string Name { get; init; } = "";

        /// <summary>描述（manifest header.description）。</summary>
        public string Description { get; init; } = "";

        /// <summary>UUID（manifest header.uuid）。</summary>
        public string Uuid { get; init; } = "";

        /// <summary>版本号文本，例如 1.3.0。</summary>
        public string Version { get; init; } = "";

        /// <summary>占用字节数。</summary>
        public long SizeBytes { get; init; }

        /// <summary>是否为行为包。</summary>
        public bool IsBehavior { get; init; }
    }

    /// <summary>
    ///     获取某个已安装基岩版的内容包目录（resource_packs / behavior_packs）。<br/>
    ///     分支说明：基岩版数据目录按包家族名区分（正式版 / 预览版 / 松散实例各一个）。
    ///     返回 null 表示该版本还没有数据目录（从没启动过，或版本不匹配）。
    /// </summary>
    public static string? GetPacksDir(BedrockInstallation install, string packType)
    {
        try
        {
            var comMojang = GetComMojangDir(install);
            if (comMojang is null) return null;

            var baseDir = Path.Combine(comMojang, packType);
            if (!Directory.Exists(baseDir)) return null;
            return baseDir;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 获取内容包目录失败", ModBase.LogLevel.Developer);
            return null;
        }
    }

    /// <summary>获取某基岩版的 com.mojang 数据目录（不存在则返回可能的路径，供创建）。</summary>
    public static string? GetComMojangDir(BedrockInstallation install)
    {
        try
        {
            if (install is null || string.IsNullOrEmpty(install.FamilyName)) return null;
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Packages", install.FamilyName,
                "LocalState", "games", "com.mojang");
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 获取数据目录失败", ModBase.LogLevel.Developer);
            return null;
        }
    }

    /// <summary>
    ///     枚举某基岩版数据目录里已安装的内容包（<paramref name="packType" /> 为
    ///     resource_packs 或 behavior_packs）。<br/>
    ///     分支说明：以「子目录里是否有 manifest.json」为准 —— 没有的就是坏包/残留，不列出。
    /// </summary>
    public static List<InstalledPack> ListInstalled(BedrockInstallation install, string packType)
    {
        var result = new List<InstalledPack>();
        try
        {
            var dir = GetPacksDir(install, packType);
            if (dir is null) return result;

            var isBehavior = string.Equals(packType, "behavior_packs", StringComparison.OrdinalIgnoreCase);
            foreach (var sub in Directory.GetDirectories(dir))
            {
                var manifest = Path.Combine(sub, "manifest.json");
                if (!File.Exists(manifest)) continue;

                var (name, desc, uuid, version) = ReadManifestHeader(manifest);
                long size = 0;
                try
                {
                    size = Directory.EnumerateFiles(sub, "*", SearchOption.AllDirectories)
                        .Sum(f => new FileInfo(f).Length);
                }
                catch
                {
                    // 大小统计失败不影响列表展示
                }

                result.Add(new InstalledPack
                {
                    FolderName = Path.GetFileName(sub),
                    Path = sub,
                    Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileName(sub) : name,
                    Description = desc,
                    Uuid = uuid,
                    Version = version,
                    SizeBytes = size,
                    IsBehavior = isBehavior
                });
            }

            return result.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 枚举已装内容包失败", ModBase.LogLevel.Developer);
            return result;
        }
    }

    /// <summary>删除一个已安装的内容包（整个目录）。</summary>
    public static bool DeletePack(BedrockInstallation install, string packType, string folderName)
    {
        try
        {
            var dir = GetPacksDir(install, packType);
            if (dir is null) return false;

            var target = Path.Combine(dir, folderName);
            if (!Directory.Exists(target)) return false;

            Directory.Delete(target, true);
            ModBase.Log($"[Bedrock] 已删除内容包：{target}");
            return true;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 删除内容包失败", ModBase.LogLevel.Hint);
            return false;
        }
    }

    /// <summary>读 manifest.json 的 header（name/description/uuid/version）。</summary>
    private static (string Name, string Description, string Uuid, string Version) ReadManifestHeader(string manifestPath)
    {
        try
        {
            var json = JsonNode.Parse(File.ReadAllText(manifestPath)) as JsonObject;
            var header = json?["header"] as JsonObject;
            if (header is null) return ("", "", "", "");

            var name = header["name"]?.ToString() ?? "";
            var desc = header["description"]?.ToString() ?? "";
            var uuid = header["uuid"]?.ToString() ?? "";
            var version = "";
            if (header["version"] is JsonArray ver && ver.Count >= 3)
                version = string.Join(".", ver.Select(v => v?.ToString() ?? "0"));

            return (name, desc, uuid, version);
        }
        catch
        {
            return ("", "", "", "");
        }
    }

    /// <summary>
    ///     安装一个 .mcpack / .mcaddon 到指定基岩版。<br/>
    ///     分支说明：<br/>
    ///     · ZIP 格式（.mcpack/.mcaddon 实际都是 zip）：解压后逐个子包读
    ///       <c>manifest.json</c> 的 <c>modules[].type</c> —— 含 <c>data</c> 的进
    ///       <c>behavior_packs</c>，其余进 <c>resource_packs</c>；<br/>
    ///     · 非 ZIP 单文件：保守起见复制进 <c>resource_packs</c>。<br/>
    ///     同名目录已存在时直接复用（幂等）。
    /// </summary>
    /// <returns>安装成功返回 true。</returns>
    public static bool InstallToInstance(string packPath, BedrockInstallation install)
    {
        try
        {
            if (!File.Exists(packPath) || install is null || string.IsNullOrEmpty(install.FamilyName))
                return false;

            var comMojangDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Packages", install.FamilyName,
                "LocalState", "games", "com.mojang");
            Directory.CreateDirectory(comMojangDir);

            var resourceDir = Path.Combine(comMojangDir, "resource_packs");
            var behaviorDir = Path.Combine(comMojangDir, "behavior_packs");
            Directory.CreateDirectory(resourceDir);
            Directory.CreateDirectory(behaviorDir);

            if (IsZip(packPath))
            {
                // ZIP：解压临时目录，再按包结构分发
                var tempDir = Path.Combine(Path.GetTempPath(), "PCL-BedrockPack-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tempDir);
                try
                {
                    ZipFile.ExtractToDirectory(packPath, tempDir, overwriteFiles: true);
                    var packName = SanitizePackName(Path.GetFileNameWithoutExtension(packPath));

                    // 分支说明：绝大多数 .mcpack / 单包 .mcaddon 的 manifest.json 就在 ZIP 根目录 ——
                    // 这时整个解压结果就是**一个包**，必须整体放进 <类型>\<包名>，
                    // 绝不能把根下的 textures / assets 等子目录当成多个包分别拷贝（那样游戏识别不到）。
                    var rootManifest = Path.Combine(tempDir, "manifest.json");
                    if (File.Exists(rootManifest))
                    {
                        var isBehavior = ManifestIsBehavior(rootManifest);
                        var targetRoot = isBehavior ? behaviorDir : resourceDir;
                        var ok = CopyDirectoryTo(tempDir, Path.Combine(targetRoot, packName));
                        ModBase.Log(ok
                            ? $"[Bedrock] 内容包已安装（单包）：{Path.Combine(targetRoot, packName)}"
                            : "[Bedrock] 内容包安装失败", ok ? ModBase.LogLevel.Debug : ModBase.LogLevel.Hint);
                        return ok;
                    }

                    // 否则按 .mcaddon 的多包结构处理：每个含 manifest.json 的子目录各是一个包
                    var installedAny = false;
                    foreach (var sub in Directory.GetDirectories(tempDir))
                    {
                        var subName = Path.GetFileName(sub);
                        if (subName.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase)) continue;

                        var manifest = Path.Combine(sub, "manifest.json");
                        if (!File.Exists(manifest)) continue;

                        var isBehavior = ManifestIsBehavior(manifest);
                        var targetRoot = isBehavior ? behaviorDir : resourceDir;
                        if (CopyDirectoryTo(sub, Path.Combine(targetRoot, SanitizePackName(subName))))
                            installedAny = true;
                    }

                    if (!installedAny)
                    {
                        // 兜底：没有可识别的 manifest 时整体按资源包安装
                        CopyDirectoryTo(tempDir, Path.Combine(resourceDir, packName));
                    }

                    return true;
                }
                finally
                {
                    try
                    {
                        Directory.Delete(tempDir, true);
                    }
                    catch
                    {
                        // 忽略临时目录清理失败
                    }
                }
            }

            // 非 ZIP：直接复制进 resource_packs
            var targetFile = Path.Combine(resourceDir, Path.GetFileName(packPath));
            if (!File.Exists(targetFile))
                File.Copy(packPath, targetFile);
            ModBase.Log($"[Bedrock] 内容包已安装：{targetFile}");
            return true;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 安装内容包失败", ModBase.LogLevel.Hint);
            return false;
        }
    }

    /// <summary>读 manifest.json 判断是否为行为包（modules[].type 含 data）。</summary>
    private static bool ManifestIsBehavior(string manifestPath)
    {
        try
        {
            var json = JsonNode.Parse(File.ReadAllText(manifestPath)) as JsonObject;
            if (json is null) return false;
            if (json["modules"] is not JsonArray modules) return false;

            foreach (var module in modules)
            {
                var type = module?["type"]?.ToString() ?? "";
                if (type.Contains("data", StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    ///     递归复制目录。<br/>
    ///     分支说明：目标已存在时先删除再复制 —— 这样重复下载同一材质包的新版本能正确覆盖，
    ///     而不是因为「目录已存在」被静默跳过。
    /// </summary>
    private static bool CopyDirectoryTo(string source, string target)
    {
        try
        {
            if (Directory.Exists(target))
                Directory.Delete(target, true);

            Directory.CreateDirectory(target);
            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(source, file);
                var dest = Path.Combine(target, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(file, dest);
            }

            ModBase.Log($"[Bedrock] 内容包已安装：{target}");
            return true;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, $"[Bedrock] 复制内容包失败：{target}", ModBase.LogLevel.Hint);
            return false;
        }
    }

    /// <summary>把包名清洗成合法目录名（去掉非法字符，空则回退）。</summary>
    private static string SanitizePackName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Where(c => !invalid.Contains(c)).ToArray()).Trim().TrimEnd('.');
        return string.IsNullOrWhiteSpace(cleaned) ? "BedrockPack" : cleaned;
    }

    /// <summary>从 latestFiles 挑主文件：优先 .mcpack / .mcaddon，其次 zip。</summary>
    private static PackFile? PickMainFile(JsonArray? latestFiles)
    {
        if (latestFiles is null || latestFiles.Count == 0) return null;

        foreach (var item in latestFiles)
        {
            if (item is not JsonObject obj) continue;
            var name = obj["fileName"]?.ToString() ?? "";
            if (!name.EndsWith(".mcpack", StringComparison.OrdinalIgnoreCase) &&
                !name.EndsWith(".mcaddon", StringComparison.OrdinalIgnoreCase) &&
                !name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                continue;

            var url = obj["downloadUrl"]?.ToString() ?? "";
            if (string.IsNullOrEmpty(url)) continue;

            // latestFiles 新文件在前，第一个符合的就是最新
            return new PackFile
            {
                FileId = obj["id"]?.GetValue<int>() ?? 0,
                FileName = name,
                DownloadUrl = url,
                SizeBytes = obj["fileLength"]?.GetValue<long>() ?? 0
            };
        }

        return null;
    }

    private static string GetLogoUrl(JsonObject? logo)
    {
        if (logo is null || logo.Count == 0) return "";
        return !string.IsNullOrEmpty(logo["thumbnailUrl"]?.ToString())
            ? logo["thumbnailUrl"]!.ToString()
            : logo["url"]?.ToString() ?? "";
    }

    /// <summary>判断是否为 ZIP（.mcpack/.mcaddon 实际都是 zip 容器）。</summary>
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
}
