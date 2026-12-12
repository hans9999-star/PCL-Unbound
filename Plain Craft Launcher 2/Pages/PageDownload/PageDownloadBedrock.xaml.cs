using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PCL.Core.App.Localization;

namespace PCL;

/// <summary>
///     基岩版**游戏版本**下载页（下载页的子分类）。<br/>
///     分支说明：<br/>
///     · **UI 完全照搬 Java 版下载页**（PageDownloadClient）——
///       分类用可折叠的 <see cref="MyCard" />，版本项用高 42 的 <see cref="MyListItem" />，
///       右侧图标按钮通过 <c>ContentHandler</c> 懒加载，与 Java 版观感一致。<br/>
///     · 按 Release / Preview / Store 分组，每组一张卡片，标题带数量。<br/>
///     · 材质包 / 模组（Addon）已拆到独立的左栏子分类
///       （<see cref="PageDownloadBedrockPack" />）。
/// </summary>
public partial class PageDownloadBedrock
{
    private List<ModBedrock.BedrockVersionInfo> _versions = [];
    private bool _isLoading;

    public PageDownloadBedrock()
    {
        InitializeComponent();
        Loaded += (_, _) => Refresh();
    }

    /// <summary>拉取可下载版本并渲染（与 Java 版下载页的加载流程一致）。</summary>
    private async void Refresh()
    {
        if (_isLoading) return;
        _isLoading = true;

        try
        {
            PanMain.Children.Clear();
            PanLoad.Visibility = Visibility.Visible;

            _versions = await ModBedrock.FetchAvailableVersionsAsync();
            BuildCards();
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 拉取可下载版本失败", ModBase.LogLevel.Developer);
        }
        finally
        {
            PanLoad.Visibility = Visibility.Collapsed;
            _isLoading = false;
        }
    }

    /// <summary>按 Release / Preview / UWP 分组，每组一张可折叠卡片。</summary>
    private void BuildCards()
    {
        if (_versions.Count == 0)
        {
            PanMain.Children.Add(new TextBlock
            {
                Text = Lang.Text("Bedrock.Download.Empty"),
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.7,
                Margin = new Thickness(5, 10, 0, 0)
            });
            return;
        }

        // 分支说明：分组顺序与 Java 版一致 —— 正式版在前，预览版次之
        var groups = new[]
        {
            ("Release", "Bedrock.Kind.Release"),
            ("Preview", "Bedrock.Kind.Preview"),
            ("Store", "Bedrock.Kind.Store")
        };

        foreach (var (subKind, labelKey) in groups)
        {
            var items = _versions
                .Where(v => string.Equals(v.SubKind, subKind, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (items.Count == 0) continue;

            var title = Lang.Text(labelKey) + " (" + items.Count + ")";
            PanMain.Children.Add(BuildCategoryCard(title, items));
        }
    }

    /// <summary>造一张分类卡片（可折叠，与 Java 版下载页的卡片一致）。</summary>
    private FrameworkElement BuildCategoryCard(string title, List<ModBedrock.BedrockVersionInfo> items)
    {
        var card = new MyCard
        {
            Title = title,
            Margin = new Thickness(0d, 0d, 0d, 15d)
        };

        var stack = new StackPanel
        {
            Margin = new Thickness(20d, MyCard.SwapedHeight, 18d, 0d),
            VerticalAlignment = VerticalAlignment.Top,
            RenderTransform = new TranslateTransform(0d, 0d),
            Tag = items
        };

        void InstallMethod(StackPanel target)
        {
            foreach (var version in (List<ModBedrock.BedrockVersionInfo>)target.Tag)
                target.Children.Add(BuildVersionItem(version));
        }

        card.Children.Add(stack);
        card.SwapControl = stack;
        card.InstallMethod = InstallMethod;
        card.IsSwapped = true;

        return card;
    }

    /// <summary>造一个版本项（高 42 的 MyListItem，右侧带下载/安装图标按钮，与 Java 版一致）。</summary>
    private MyListItem BuildVersionItem(ModBedrock.BedrockVersionInfo version)
    {
        // 图标与 Java 版对应：正式版=草方块、预览版=命令方块、商店版=圆石
        var logo = version.Kind == "UWP"
            ? ModBase.pathImage + "Blocks/CobbleStone.png"
            : string.Equals(version.SubKind, "Preview", StringComparison.OrdinalIgnoreCase)
                ? ModBase.pathImage + "Blocks/CommandBlock.png"
                : ModBase.pathImage + "Blocks/Grass.png";

        var item = new MyListItem
        {
            Logo = logo,
            SnapsToDevicePixels = true,
            Title = version.Version,
            Height = 42d,
            Type = MyListItem.CheckType.Clickable,
            Tag = version
        };

        // 副标题：日期 · 大小（与 Java 版的 Info 位置一致）
        var infoParts = new List<string>();
        if (!string.IsNullOrEmpty(version.Date)) infoParts.Add(version.Date);
        if (version.SizeBytes > 0) infoParts.Add($"{version.SizeBytes / 1024 / 1024:N0} MB");
        if (infoParts.Count > 0) item.Info = string.Join(" · ", infoParts);

        // 点整行 = 下载
        item.Click += (_, _) => StartDownload(version);

        // 右侧图标按钮：下载 / 安装（懒加载，与 Java 版的 ContentHandler 一致）
        item.ContentHandler = (sender, _) =>
        {
            var btnDownload = new MyIconButton
            {
                SvgIcon = "lucide/download",
                ToolTip = Lang.Text("Bedrock.Download.DownloadTip")
            };
            ToolTipService.SetPlacement(btnDownload, PlacementMode.Center);
            ToolTipService.SetVerticalOffset(btnDownload, 30d);
            ToolTipService.SetHorizontalOffset(btnDownload, 2d);
            btnDownload.Click += (_, _) => StartDownload(version);

            var btnInstall = new MyIconButton
            {
                SvgIcon = "lucide/package-plus",
                ToolTip = Lang.Text("Bedrock.Download.InstallTip")
            };
            ToolTipService.SetPlacement(btnInstall, PlacementMode.Center);
            ToolTipService.SetVerticalOffset(btnInstall, 30d);
            ToolTipService.SetHorizontalOffset(btnInstall, 2d);
            btnInstall.Click += (_, _) => StartInstall(version);

            // 安装为独立实例（多实例共存，松散文件注册）
            // 分支说明：只有 UWP 版（.appx，ZIP 格式）能被解包松散注册；
            // GDK 版下载的是 .msixvc 加密容器，打不开，所以不显示该按钮。
            var buttons = new List<MyIconButton> { btnDownload, btnInstall };

            if (version.Kind == "UWP")
            {
                var btnInstance = new MyIconButton
                {
                    SvgIcon = "lucide/layers",
                    ToolTip = Lang.Text("Bedrock.Download.InstallAsInstanceTip")
                };
                ToolTipService.SetPlacement(btnInstance, PlacementMode.Center);
                ToolTipService.SetVerticalOffset(btnInstance, 30d);
                ToolTipService.SetHorizontalOffset(btnInstance, 2d);
                btnInstance.Click += (_, _) => StartInstallAsInstance(version);
                buttons.Add(btnInstance);
            }

            sender.Buttons = buttons.ToArray();
        };

        return item;
    }

    /// <summary>
    ///     开始下载某个版本。<br/>
    ///     分支说明：UWP 版本只有 Update ID，需要先调
    ///     <see cref="ModBedrockUwpResolve" /> 换成带签名的真实下载链（链接有时效，
    ///     每次下载都要现取），再交给内置下载器下载。
    /// </summary>
    private async void StartDownload(ModBedrock.BedrockVersionInfo version)
    {
        var url = version.DownloadUrl;

        if (!string.IsNullOrEmpty(version.UpdateId))
        {
            HintService.Hint($"正在解析 {version.Version} 的下载链接…");
            url = await ModBedrockUwpResolve.ResolveDownloadUrlAsync(version.UpdateId) ?? "";
            if (string.IsNullOrEmpty(url))
            {
                HintService.Hint($"无法解析 {version.Version} 的下载链接");
                return;
            }
        }

        ModBedrock.StartDownloadWithLoader(version, url);
    }

    /// <summary>安装已下载的版本（确认后执行，覆盖式 + 回滚保护）。</summary>
    private async void StartInstall(ModBedrock.BedrockVersionInfo version)
    {
        if (!System.IO.File.Exists(version.CachePath))
        {
            HintService.Hint(Lang.Text("Bedrock.Download.NotDownloaded"));
            return;
        }

        // 覆盖式安装会替换当前已装版本，先确认
        if (ModMain.MyMsgBox(
                Lang.Text("Bedrock.Download.InstallConfirm").Replace("%s", version.Version),
                Lang.Text("Bedrock.Download.Title"),
                Lang.Text("Common.Action.Confirm"),
                Lang.Text("Common.Action.Cancel"), isWarn: true) != 1)
            return;

        try
        {
            HintService.Hint($"{Lang.Text("Bedrock.Download.Installing")} {version.Version}...");
            var ok = await ModBedrock.InstallPackageAsync(version.CachePath, version.Version);
            HintService.Hint(ok
                ? Lang.Text("Bedrock.Download.InstallOkHint").Replace("%s", version.Version)
                : Lang.Text("Bedrock.Download.InstallFail"));
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 安装失败", ModBase.LogLevel.Hint);
            HintService.Hint(Lang.Text("Bedrock.Download.InstallFail"));
        }
    }

    /// <summary>
    ///     安装为「独立实例」（多实例共存）。<br/>
    ///     分支说明：采用 Windows 的**松散文件注册**（技术思路来自 LeviLauncher）——
    ///     把安装包解压到独立文件夹，再用 <c>Add-AppxPackage -Register</c> 注册该文件夹。
    ///     不需要重打包、不需要自签名证书，只要开发者模式。<br/>
    ///     与其它版本共存；切换时卸载旧注册会保留应用数据。
    /// </summary>
    private async void StartInstallAsInstance(ModBedrock.BedrockVersionInfo version)
    {
        if (!System.IO.File.Exists(version.CachePath))
        {
            HintService.Hint(Lang.Text("Bedrock.Download.NotDownloaded"));
            return;
        }

        if (ModMain.MyMsgBox(
                Lang.Text("Bedrock.Loose.Confirm").Replace("%s", version.Version),
                Lang.Text("Bedrock.Loose.Title"),
                Lang.Text("Common.Action.Confirm"),
                Lang.Text("Common.Action.Cancel")) != 1)
            return;

        try
        {
            HintService.Hint(Lang.Text("Bedrock.Loose.Extracting"));

            // ① 解包到独立实例目录
            var instanceDir = await ModBedrockLoose.ExtractInstanceAsync(version.CachePath, version.Version);
            if (instanceDir is null)
            {
                HintService.Hint(Lang.Text("Bedrock.Loose.ExtractFailed"));
                return;
            }

            // ② 松散注册（需要开发者模式）
            HintService.Hint(Lang.Text("Bedrock.Loose.Registering"));
            var ok = await ModBedrockLoose.RegisterAsync(instanceDir);

            HintService.Hint(ok
                ? Lang.Text("Bedrock.Loose.Ok").Replace("%s", version.Version)
                : Lang.Text("Bedrock.Loose.RegisterFailed"));
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 松散注册安装失败", ModBase.LogLevel.Hint);
            HintService.Hint(Lang.Text("Bedrock.Loose.RegisterFailed"));
        }
    }
}
