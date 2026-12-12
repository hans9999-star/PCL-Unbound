using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PCL.Core.App.Localization;
using PCL.Core.UI;
using PCL.Network;
using PCL.Network.Loaders;

namespace PCL;

/// <summary>
///     基岩版内容包下载页（下载页的子分类）—— 材质包 / 模组（Addon）共用。<br/>
///     分支说明：<br/>
///     · UI 与 Java 版资源下载页一致：顶部搜索框 + 卡片 + 高 42 的 <see cref="MyListItem" />。<br/>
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
    private bool _isLoading;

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
        PanSearchBox.Search += (_, _) => PackSearch(PanSearchBox.Text);
        PanSearchBox.TextChanged += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(PanSearchBox.Text))
                _ = RefreshAsync();
        };
        Loaded += (_, _) => _ = RefreshAsync();
    }

    private int ClassId => _kind == PackKind.Addon
        ? ModBedrockPack.ClassIdAddons
        : ModBedrockPack.ClassIdTexturePacks;

    /// <summary>拉热门列表（下载量排序）。</summary>
    private async Task RefreshAsync()
    {
        if (_isLoading) return;
        _isLoading = true;

        try
        {
            PanMain.Children.Clear();
            PanLoad.Visibility = Visibility.Visible;

            _results = await Task.Run(() => ModBedrockPack.Search("", ClassId));
            BuildCards(_results);
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 拉取内容包列表失败", ModBase.LogLevel.Developer);
            PanMain.Children.Add(new TextBlock
            {
                Text = Lang.Text("Bedrock.Pack.LoadFailed"),
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.7,
                Margin = new Thickness(5, 10, 0, 0)
            });
        }
        finally
        {
            PanLoad.Visibility = Visibility.Collapsed;
            _isLoading = false;
        }
    }

    /// <summary>搜索内容包（回车/搜索按钮触发）。</summary>
    private async void PackSearch(string keyword)
    {
        if (_isLoading) return;
        _isLoading = true;

        try
        {
            PanMain.Children.Clear();
            PanLoad.Visibility = Visibility.Visible;

            _results = await Task.Run(() => ModBedrockPack.Search(keyword, ClassId));
            BuildCards(_results);
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 搜索内容包失败", ModBase.LogLevel.Developer);
            PanMain.Children.Add(new TextBlock
            {
                Text = Lang.Text("Bedrock.Pack.LoadFailed"),
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.7,
                Margin = new Thickness(5, 10, 0, 0)
            });
        }
        finally
        {
            PanLoad.Visibility = Visibility.Collapsed;
            _isLoading = false;
        }
    }

    /// <summary>渲染内容包列表（一张卡片，与 Java 版资源列表观感一致）。</summary>
    private void BuildCards(List<ModBedrockPack.PackProject> results)
    {
        if (results.Count == 0)
        {
            PanMain.Children.Add(new TextBlock
            {
                Text = Lang.Text("Bedrock.Pack.Empty"),
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.7,
                Margin = new Thickness(5, 10, 0, 0)
            });
            return;
        }

        var cardTitleKey = _kind == PackKind.Addon ? "Bedrock.Addon.CardTitle" : "Bedrock.Pack.CardTitle";
        var card = new MyCard
        {
            Title = Lang.Text(cardTitleKey) + " (" + results.Count + ")",
            Margin = new Thickness(0d, 0d, 0d, 15d)
        };
        var stack = new StackPanel
        {
            Margin = new Thickness(20d, MyCard.SwapedHeight, 18d, 0d),
            VerticalAlignment = VerticalAlignment.Top,
            RenderTransform = new TranslateTransform(0d, 0d),
            Tag = results
        };
        card.Children.Add(stack);
        card.SwapControl = stack;
        PanMain.Children.Add(card);

        // 分支说明：构造时直接 StackInstall 填充，避免「要点两下才展开」的问题
        MyCard.StackInstall(ref stack, target =>
        {
            foreach (var project in (List<ModBedrockPack.PackProject>)target.Tag)
                target.Children.Add(BuildPackItem(project));
        });
    }

    /// <summary>造一个内容包条目（高 42 的 MyListItem，Logo 用 CurseForge 缩略图）。</summary>
    private MyListItem BuildPackItem(ModBedrockPack.PackProject project)
    {
        var item = new MyListItem
        {
            SnapsToDevicePixels = true,
            Title = project.Name,
            Height = 42d,
            Type = MyListItem.CheckType.Clickable,
            Tag = project
        };

        // Logo：CurseForge 缩略图（http URL，MyListItem 支持网络图片）；没有就给默认图标
        if (!string.IsNullOrEmpty(project.LogoUrl))
            item.Logo = project.LogoUrl;
        else
            item.SvgIcon = _kind == PackKind.Addon ? "lucide/puzzle" : "lucide/image";

        // 副标题：下载量 · 更新时间
        var infoParts = new List<string>();
        if (project.DownloadCount > 0)
            infoParts.Add(Lang.Text("Bedrock.Pack.Downloads", Lang.Number(project.DownloadCount, "N0")));
        if (project.LastUpdate != DateTime.MinValue)
            infoParts.Add(project.LastUpdate.ToLocalTime().ToString("yyyy-MM-dd"));
        if (infoParts.Count > 0)
            item.Info = string.Join(" · ", infoParts);
        else if (!string.IsNullOrEmpty(project.Summary))
            item.Info = project.Summary;

        // 点整行 = 下载主文件
        item.Click += (_, _) => StartPackDownload(project);

        // 右侧图标按钮：下载 / 打开网页（懒加载）
        item.ContentHandler = (sender, _) =>
        {
            var btnDownload = new MyIconButton
            {
                SvgIcon = "lucide/download",
                ToolTip = Lang.Text("Bedrock.Pack.DownloadTip")
            };
            ToolTipService.SetPlacement(btnDownload, PlacementMode.Center);
            ToolTipService.SetVerticalOffset(btnDownload, 30d);
            ToolTipService.SetHorizontalOffset(btnDownload, 2d);
            btnDownload.Click += (_, _) => StartPackDownload(project);

            var btnWeb = new MyIconButton
            {
                SvgIcon = "lucide/external-link",
                ToolTip = Lang.Text("Bedrock.Pack.OpenWeb")
            };
            ToolTipService.SetPlacement(btnWeb, PlacementMode.Center);
            ToolTipService.SetVerticalOffset(btnWeb, 30d);
            ToolTipService.SetHorizontalOffset(btnWeb, 2d);
            btnWeb.Click += (_, _) =>
                ModBase.OpenWebsite($"https://www.curseforge.com/minecraft-bedrock/{(_kind == PackKind.Addon ? "addons" : "texture-packs")}/{project.Id}");

            sender.Buttons = new[] { btnDownload, btnWeb };
        };

        return item;
    }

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
