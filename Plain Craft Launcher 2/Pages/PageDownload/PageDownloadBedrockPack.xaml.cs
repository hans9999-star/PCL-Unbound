using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PCL.Core.App.Localization;
using PCL.Core.UI;
using PCL.Network;
using PCL.Network.Loaders;

namespace PCL;

/// <summary>
///     基岩版内容包下载页（下载页的子分类）—— 材质包 / 模组（Addon）共用。<br/>
///     分支说明：<br/>
///     · UI 与 Java 版资源下载页（<see cref="PageComp" />）对齐：顶部搜索框 + 筛选卡片
///       （分类 / 排序 / 重置）+ 卡片列表（<see cref="MyBedrockCompItem" />，高 64）+ 分页。<br/>
///     · 数据源：CurseForge Bedrock 分区（gameId=78022）——
///       材质包 classId=6929，模组（Addons）classId=4984。<br/>
///     · 下载走 PCL 任务管理器；完成后按 .mcpack/.mcaddon 内容自动分发到
///       <c>resource_packs</c> / <c>behavior_packs</c>。
/// </summary>
public partial class PageDownloadBedrockPack
{
    /// <summary>内容类型（左栏项 Tag 决定）。</summary>
    public enum PackKind
    {
        /// <summary>材质包（Texture Packs）。</summary>
        Texture = 0,

        /// <summary>模组（Addons / 行为包）。</summary>
        Addon = 1
    }

    private readonly PackKind _kind;
    private List<ModBedrockPack.PackProject> _results = [];
    private int _totalCount;
    private int _page;
    private int _totalPages;

    // 请求版本号：丢弃过期响应，避免快速切换筛选/翻页时旧结果覆盖新结果
    private int _requestVersion;
    private bool _initialized;
    private bool _hasLoadedOnce;
    private bool _suppressReload;

    public PageDownloadBedrockPack() : this(PackKind.Texture)
    {
    }

    public PageDownloadBedrockPack(PackKind kind)
    {
        _kind = kind;
        InitializeComponent();
        PanSearchBox.HintText = Lang.Text(kind == PackKind.Addon
            ? "Bedrock.Addon.SearchHint"
            : "Bedrock.Pack.SearchHint");
        PanSearchBox.Search += (_, _) => StartNewSearch();
        PanSearchBox.TextChanged += (_, _) =>
        {
            // 清空输入时即时回到第一页热门；非空输入等回车/搜索按钮，避免每敲一个字都请求
            if (!_suppressReload && string.IsNullOrWhiteSpace(PanSearchBox.Text))
                _ = LoadPageAsync(0);
        };
        ComboSearchSort.SelectionChanged += (_, _) =>
        {
            if (_initialized && !_suppressReload)
                _ = LoadPageAsync(0);
        };
        ComboSearchCategory.SelectionChanged += (_, _) =>
        {
            if (_initialized && !_suppressReload)
                _ = LoadPageAsync(0);
        };
        BtnSearchReset.Click += (_, _) => ResetFilters();
        BtnPageFirst.Click += (_, _) => ChangePage(0);
        BtnPageLeft.Click += (_, _) => ChangePage(_page - 1);
        BtnPageRight.Click += (_, _) => ChangePage(_page + 1);
        Loaded += (_, _) =>
        {
            if (_hasLoadedOnce) return;
            _hasLoadedOnce = true;
            InitFilters();
            _ = LoadPageAsync(0);
        };
    }

    private int ClassId => _kind == PackKind.Addon
        ? ModBedrockPack.ClassIdAddons
        : ModBedrockPack.ClassIdTexturePacks;

    #region 筛选项初始化

    /// <summary>初始化排序 / 分类下拉框（使用与 CurseForge API 一致的内置分类表）。</summary>
    private void InitFilters()
    {
        InitSortItems();
        InitCategoryItems();
        _initialized = true;
    }

    private void InitSortItems()
    {
        ComboSearchSort.Items.Clear();
        AddSortItem("Download.Comp.Sort.Downloads", ModBedrockPack.PackSort.Downloads);
        AddSortItem("Download.Comp.Sort.Relevance", ModBedrockPack.PackSort.Relevance);
        AddSortItem("Download.Comp.Sort.Latest", ModBedrockPack.PackSort.Newest);
        AddSortItem("Download.Comp.Sort.Updated", ModBedrockPack.PackSort.Updated);
        ComboSearchSort.SelectedIndex = 0;
    }

    private void AddSortItem(string langKey, ModBedrockPack.PackSort sort)
    {
        ComboSearchSort.Items.Add(new MyComboBoxItem
        {
            Content = Lang.Text(langKey),
            Tag = ((int)sort).ToString()
        });
    }

    private void InitCategoryItems()
    {
        // 使用内置分类表（与 CurseForge API 返回一致）；不在 UI 线程同步拉取远程分类，避免卡顿
        var categories = _kind == PackKind.Addon
            ? ModBedrockPack.GetDefaultAddonCategories()
            : ModBedrockPack.GetDefaultTextureCategories();
        BuildCategoryItems(categories);
    }

    private void BuildCategoryItems(List<ModBedrockPack.PackCategory> categories)
    {
        var selectedId = GetSelectedCategoryId();
        ComboSearchCategory.Items.Clear();
        ComboSearchCategory.Items.Add(new MyComboBoxItem
        {
            Content = Lang.Text("Bedrock.Pack.Filter.All"),
            Tag = "0"
        });
        foreach (var category in categories)
        {
            var name = GetCategoryDisplayName(category);
            if (string.IsNullOrWhiteSpace(name) || name == Lang.Text("Bedrock.Pack.Filter.All")) continue;
            ComboSearchCategory.Items.Add(new MyComboBoxItem
            {
                Content = name,
                Tag = category.Id.ToString()
            });
        }

        var target = selectedId is > 0 ? selectedId.ToString() : "0";
        foreach (MyComboBoxItem item in ComboSearchCategory.Items)
        {
            if ((item.Tag?.ToString() ?? "") == target)
            {
                ComboSearchCategory.SelectedItem = item;
                break;
            }
        }
    }

    /// <summary>分类显示名：优先本地化键，否则用清洗后的 API 英文。</summary>
    private static string GetCategoryDisplayName(ModBedrockPack.PackCategory category)
    {
        var key = "Bedrock.Category." + category.Id;
        var localized = Lang.Text(key);
        if (!string.Equals(localized, key, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(localized))
            return localized;
        return CleanCategoryName(category.Name);
    }

    private static string CleanCategoryName(string name)
    {
        var text = (name ?? "").Trim();
        if (text.StartsWith("l ", StringComparison.Ordinal))
            text = text[2..].Trim();
        return text;
    }

    /// <summary>当前分类选择（null 表示全部，>0 为具体分类 ID）。</summary>
    private int? GetSelectedCategoryId()
    {
        var tag = (ComboSearchCategory.SelectedItem as FrameworkElement)?.Tag?.ToString();
        if (int.TryParse(tag, out var id) && id > 0)
            return id;
        return null;
    }

    private ModBedrockPack.PackSort GetSelectedSort()
    {
        var tag = (ComboSearchSort.SelectedItem as FrameworkElement)?.Tag?.ToString();
        if (int.TryParse(tag, out var value) && Enum.IsDefined(typeof(ModBedrockPack.PackSort), value))
            return (ModBedrockPack.PackSort)value;
        return ModBedrockPack.PackSort.Downloads;
    }

    private void ResetFilters()
    {
        // 合并重置引发的多个事件，只发一次请求
        _suppressReload = true;
        try
        {
            PanSearchBox.Text = "";
            ComboSearchCategory.SelectedIndex = 0;
            ComboSearchSort.SelectedIndex = 0;
        }
        finally
        {
            _suppressReload = false;
        }
        _page = 0;
        _ = LoadPageAsync(0);
    }

    #endregion

    #region 加载与渲染

    /// <summary>拉取指定页并渲染（内部用版本号丢弃过期响应）。</summary>
    private async Task LoadPageAsync(int requestedPage)
    {
        var version = ++_requestVersion;
        var keyword = (PanSearchBox.Text ?? "").Trim();
        var sort = GetSelectedSort();
        var categoryId = GetSelectedCategoryId();

        ShowLoading(true);
        HintError.Visibility = Visibility.Collapsed;
        CardPages.IsEnabled = false;
        CardPages.Visibility = Visibility.Collapsed;
        PanProjects.Children.Clear();

        try
        {
            var result = await Task.Run(() =>
                ModBedrockPack.Search(keyword, sort, categoryId, ClassId, requestedPage, ModBedrockPack.PageSize));

            // 过期响应直接丢弃
            if (version != _requestVersion)
                return;

            var total = Math.Max(0, result.TotalCount);
            var totalPages = total == 0 ? 0 : (total + ModBedrockPack.PageSize - 1) / ModBedrockPack.PageSize;

            // 页码越界：跳回最后一页并重新拉取
            if (totalPages > 0 && requestedPage >= totalPages)
            {
                _page = totalPages - 1;
                _ = LoadPageAsync(_page);
                return;
            }

            _results = result.Projects;
            _totalCount = total;
            _totalPages = totalPages;
            _page = requestedPage;

            BuildCards();
            UpdatePaging();
            ShowLoading(false);
            PanBack.ScrollToVerticalOffset(0d);
        }
        catch (Exception ex)
        {
            if (version != _requestVersion)
                return;
            ModBase.Log(ex, "[Bedrock] 拉取内容包列表失败", ModBase.LogLevel.Developer);
            PanProjects.Children.Clear();
            _results = [];
            _totalCount = 0;
            _totalPages = 0;
            CardPages.Visibility = Visibility.Collapsed;
            HintError.Text = Lang.Text(_kind == PackKind.Addon
                ? "Bedrock.Addon.LoadFailed"
                : "Bedrock.Pack.LoadFailed");
            HintError.Visibility = Visibility.Visible;
            ShowLoading(false);
            CardProjects.Visibility = Visibility.Collapsed;
        }
        finally
        {
            if (version == _requestVersion)
                CardPages.IsEnabled = true;
        }
    }

    /// <summary>开始一次新搜索：回到第 1 页。</summary>
    private void StartNewSearch()
    {
        _page = 0;
        _ = LoadPageAsync(0);
    }

    private void ShowLoading(bool loading)
    {
        PanLoad.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        // 加载中隐藏空列表卡片，避免在加载环上方闪出一个空白卡片
        CardProjects.Visibility = loading ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>渲染内容包列表（卡片堆叠，与 Java 版资源列表观感一致）。</summary>
    private void BuildCards()
    {
        if (_results.Count == 0)
        {
            PanProjects.Children.Add(new TextBlock
            {
                Text = Lang.Text("Bedrock.Pack.Empty.Filtered"),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 14,
                Opacity = 0.7,
                Margin = new Thickness(5, 10, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            return;
        }

        foreach (var project in _results)
            PanProjects.Children.Add(BuildPackItem(project));
    }

    /// <summary>造一个内容包卡片（高 64，对齐 Java 版 <see cref="MyCompItem" />）。</summary>
    private MyBedrockCompItem BuildPackItem(ModBedrockPack.PackProject project)
    {
        var item = new MyBedrockCompItem
        {
            SnapsToDevicePixels = true,
            Project = project,
            Title = project.Name,
            Logo = project.LogoUrl,
            Description = (project.Summary ?? "").Replace("\r", "").Replace("\n", ""),
            Category = GetPrimaryCategoryName(project),
            DownloadCountText = project.DownloadCount > 0
                ? Lang.CompactNumber(project.DownloadCount)
                : "",
            TimeText = GetTimeText(project),
            SourceText = "CurseForge"
        };

        // 点整卡 / 下载按钮 = 下载主文件
        item.DownloadRequested += _ => StartPackDownload(project);
        // 打开网页
        item.OpenRequested += _ => OpenProjectWeb(project);

        return item;
    }

    /// <summary>卡片底部主分类：取第一个本地化分类，否则显示资源类型名。</summary>
    private string GetPrimaryCategoryName(ModBedrockPack.PackProject project)
    {
        foreach (var category in project.Categories)
        {
            var name = GetCategoryDisplayName(category);
            if (!string.IsNullOrWhiteSpace(name))
                return name;
        }
        return _kind == PackKind.Addon
            ? Lang.Text("Bedrock.Addon.CardTitle")
            : Lang.Text("Bedrock.Pack.CardTitle");
    }

    private static string GetTimeText(ModBedrockPack.PackProject project)
    {
        var updated = project.LastUpdate != DateTime.MinValue ? project.LastUpdate : project.ReleasedAt;
        if (updated == DateTime.MinValue)
            return "";
        // API 返回 UTC 时间；避免与本地时间直接相减产生时区偏差
        var now = updated.Kind == DateTimeKind.Local ? DateTime.Now : DateTime.UtcNow;
        return Lang.TimeSpan(updated - now, 1);
    }

    /// <summary>打开内容包在 CurseForge 的网页。</summary>
    private void OpenProjectWeb(ModBedrockPack.PackProject project)
    {
        var url = !string.IsNullOrWhiteSpace(project.WebsiteUrl)
            ? project.WebsiteUrl
            : $"https://www.curseforge.com/minecraft-bedrock/{(_kind == PackKind.Addon ? "addons" : "texture-packs")}/{project.Id}";
        try
        {
            ModBase.OpenWebsite(url);
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 打开项目网页失败", ModBase.LogLevel.Hint);
        }
    }

    /// <summary>更新分页控件。</summary>
    private void UpdatePaging()
    {
        var hasPages = _results.Count > 0 && _totalPages > 1;
        CardPages.Visibility = hasPages ? Visibility.Visible : Visibility.Collapsed;
        LabPage.Text = Lang.Number(_page + 1, "N0");

        BtnPageFirst.IsEnabled = _page > 1;
        BtnPageFirst.Opacity = _page > 1 ? 1d : 0.2d;
        BtnPageLeft.IsEnabled = _page > 0;
        BtnPageLeft.Opacity = _page > 0 ? 1d : 0.2d;
        var canRight = _page + 1 < _totalPages;
        BtnPageRight.IsEnabled = canRight;
        BtnPageRight.Opacity = canRight ? 1d : 0.2d;
    }

    /// <summary>切换页码。</summary>
    private void ChangePage(int target)
    {
        if (target < 0 || target >= _totalPages || target == _page) return;
        _page = target;
        PanBack.ScrollToVerticalOffset(0d);
        _ = LoadPageAsync(target);
    }

    #endregion

    /// <summary>
    ///     下载内容包主文件到基岩版。<br/>
    ///     分支说明：目标版本优先选启动页选中的基岩版；拿不到时弹窗让用户选版本；
    ///     都失败则手动保存文件。
    /// </summary>
    private void StartPackDownload(ModBedrockPack.PackProject project)
    {
        var file = project.MainFile;
        if (file is null)
        {
            HintService.Hint(Lang.Text("Bedrock.Pack.NoFile"));
            return;
        }

        try
        {
            // 目标版本：启动页选中 → 手动选择已安装版本 → 纯下载（用户自己导入）
            var install = ResolveTargetInstall();
            if (install is null && ModBedrock.GetInstalled().Count > 0)
            {
                var installed = ModBedrock.GetInstalled();
                var options = installed
                    .Select(v => (IMyRadio)new MyRadioBox { Text = $"{v.DisplayName} v{v.Version}" })
                    .ToList();
                int? selected = null;
                ModBase.RunInUiWait(() => selected = ModMain.MyMsgBoxSelect(
                    options,
                    Lang.Text("Bedrock.Pack.SelectVersion"),
                    Lang.Text("Common.Action.Confirm"),
                    Lang.Text("Common.Action.Cancel")));
                if (selected is null) return;
                install = installed[selected.Value];
            }

            // 构造下载任务（下载到缓存目录）
            var tempDir = Path.Combine(ModBase.exePath, "BedrockPackCache");
            Directory.CreateDirectory(tempDir);
            var tempPath = Path.Combine(tempDir, file.FileName);

            var urls = new List<string> { file.DownloadUrl };
            // 镜像源兜底（与 Java 版资源下载一致）
            var mirror = file.DownloadUrl
                .Replace("https://edge.forgecdn.net", "https://mod.mcimirror.top")
                .Replace("https://mediafilez.forgecdn.net", "https://mod.mcimirror.top");
            if (mirror != file.DownloadUrl) urls.Add(mirror);

            var downloadFile = new DownloadFile(urls, tempPath, useBrowserUserAgent: true);
            var loaders = new List<ModLoader.LoaderBase>
            {
                new LoaderDownload(Lang.Text("Bedrock.Pack.TaskDownload"), new List<DownloadFile> { downloadFile })
                {
                    ProgressWeight = 6,
                    block = true
                }
            };

            var loaderName = Lang.Text("Bedrock.Pack.TaskName", file.FileName);
            var loader = new ModLoader.LoaderCombo<int>(loaderName, loaders);
            loader.OnStateChanged = obj =>
            {
                ModDownloadLib.LoaderStateChangedHintOnly(obj);
                var l = (ModLoader.LoaderBase)obj;
                if (l.State != ModBase.LoadState.Finished) return;

                // 下载完成后安装到目标版本
                if (install is not null && File.Exists(tempPath))
                {
                    var ok = ModBedrockPack.InstallToInstance(tempPath, install);
                    if (ok)
                        HintService.Hint(Lang.Text("Bedrock.Pack.InstallOk", install.DisplayName),
                            HintType.Success);
                    else
                        HintService.Hint(Lang.Text("Bedrock.Pack.InstallFailed"), HintType.Error);
                }
            };
            loader.Start(1);
            ModLoader.LoaderTaskbarAdd(loader);

            ModMain.frmMain.BtnExtraDownload.ShowRefresh();
            ModMain.frmMain.BtnExtraDownload.Ribble();
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 内容包下载失败", ModBase.LogLevel.Hint);
            HintService.Hint(Lang.Text("Bedrock.Pack.DownloadFailed"));
        }
    }

    /// <summary>解析目标版本：启动页选中的基岩版（优先）。</summary>
    private static BedrockInstallation? ResolveTargetInstall()
    {
        return ModMain.frmLaunchLeft?.SelectedBedrockVersion;
    }
}
