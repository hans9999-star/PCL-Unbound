using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PCL.Core.App.Localization;
using PCL.Core.UI;

namespace PCL;

/// <summary>
///     基岩版**游戏版本**下载页（下载页的子分类）。<br/>
///     分支说明：<br/>
///     · 界面**模仿 Java 版安装页**（<see cref="PageDownloadInstall" />）：上半部是版本列表，
///       点某个版本进入「选项页」——顶部返回箭头 + 方块图标 + 版本名，下面是选项卡片，
///       底部「开始下载」按钮。<br/>
///     · 选项由 Java 的加载器列表换成两个**互斥单选**：<br/>
///       <b>实例共存</b>（解包 + 松散注册为独立实例，仅 UWP .appx 可用，与官方版并存）；<br/>
///       <b>替换当前官方版</b>（覆盖安装，仅 UWP .appx 可用；新包安装失败后先核实旧版是否仍在原位，
///       只有确认旧版已不在时才从本地缓存回滚，并按核实后的真实结果提示）。<br/>
///     · GDK 版是 <c>.msixvc</c> 加密容器，无法解包，其「实例共存」与「替换当前官方版」卡片均禁用。<br/>
///     · 点「开始下载」：先下载，下载完成后**自动按所选方式安装**。<br/>
///     · 材质包 / 模组（Addon）已拆到独立的左栏子分类（<see cref="PageDownloadBedrockPack" />）。
/// </summary>
public partial class PageDownloadBedrock
{
    private List<ModBedrock.BedrockVersionInfo> _versions = [];
    private bool _isLoading;

    /// <summary>当前在选项页选中的版本。</summary>
    private ModBedrock.BedrockVersionInfo? _selectedVersion;

    /// <summary>是否处于选项页（点版本进入，返回箭头退出）。</summary>
    public bool isInSelectPage;

    /// <summary>安装方式（互斥单选，未选为 null）。</summary>
    private enum BedrockInstallMode
    {
        Coexist, // 实例共存
        Replace // 替换当前官方版
    }

    private BedrockInstallMode? _selectedMode;

    public PageDownloadBedrock()
    {
        InitializeComponent();
        Loaded += (_, _) => Refresh();

        BtnBack.Click += (_, _) => ExitSelectPage();
        BtnStart.Click += (_, _) => BtnStart_Click();
        CardCoexist.MouseLeftButtonUp += CardCoexist_Click;
        CardReplace.MouseLeftButtonUp += CardReplace_Click;

        // 底部按钮默认隐藏，进入选项页时才显示；不参与列表页的切换动画
        disabledPageAnimControls.Add(BtnStart);
        BtnStart.IsEnabled = false;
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

    /// <summary>
    ///     造一个版本项（高 42 的 MyListItem）。<br/>
    ///     分支说明：点整行进入选项页（不再有行内下载/安装图标按钮，与 Java 版「点版本进安装页」一致）。
    /// </summary>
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

        // 点整行 = 进入选项页
        item.Click += (_, _) => EnterSelectPage(version);

        return item;
    }

    /// <summary>根据版本种类取方块图标路径（与版本列表一致）。</summary>
    private static string GetVersionLogo(ModBedrock.BedrockVersionInfo version)
    {
        return version.Kind == "UWP"
            ? ModBase.pathImage + "Blocks/CobbleStone.png"
            : string.Equals(version.SubKind, "Preview", StringComparison.OrdinalIgnoreCase)
                ? ModBase.pathImage + "Blocks/CommandBlock.png"
                : ModBase.pathImage + "Blocks/Grass.png";
    }

    #region 选项页切换

    /// <summary>点版本进入选项页。</summary>
    private void EnterSelectPage(ModBedrock.BedrockVersionInfo version)
    {
        if (isInSelectPage) return;
        isInSelectPage = true;
        _selectedVersion = version;
        _selectedMode = null;

        PanInner.Margin = new Thickness(25d, 10d, 25d, 40d);

        disabledPageAnimControls.Remove(BtnStart);
        BtnStart.Show = true;
        BtnStart.IsEnabled = false;

        PanSelect.Visibility = Visibility.Visible;
        PanSelect.IsHitTestVisible = true;
        PanMain.IsHitTestVisible = false;
        PanBack.IsHitTestVisible = false;
        PanBack.ScrollToHome();

        // 恢复选项页控件的动画状态（刷新时可能被隐藏）
        foreach (var control in GetAllAnimControls(PanSelect))
        {
            control.Opacity = 1d;
            if (control.RenderTransform is null || control.RenderTransform is TranslateTransform)
                control.RenderTransform = new TranslateTransform();
        }

        // 顶部信息
        TextSelectName.Text = version.Version;
        ImgLogo.Source = GetVersionLogo(version);
        RefreshOptionCards();

        ModAnimation.AniStart(new[]
        {
            ModAnimation.AaOpacity(PanMain, -PanMain.Opacity, 70, 10),
            ModAnimation.AaTranslateX(PanMain, -50 - ((TranslateTransform)PanMain.RenderTransform).X, 90, 10),
            ModAnimation.AaCode(() => PanMain.Visibility = Visibility.Collapsed, after: true),
            ModAnimation.AaOpacity(PanSelect, 1d - PanSelect.Opacity, 70, 100),
            ModAnimation.AaTranslateX(PanSelect, -((TranslateTransform)PanSelect.RenderTransform).X, 160, 100,
                new ModAnimation.AniEaseOutCubic()),
            ModAnimation.AaCode(() => PanBack.IsHitTestVisible = true, after: true)
        }, "PageDownloadBedrock SelectPageSwitch");
    }

    /// <summary>返回版本列表页。</summary>
    public void ExitSelectPage()
    {
        if (!isInSelectPage)
            return;
        isInSelectPage = false;

        PanInner.Margin = new Thickness(25d, 10d, 25d, 25d);

        disabledPageAnimControls.Add(BtnStart);
        BtnStart.Show = false;
        _selectedMode = null;
        _selectedVersion = null;

        PanMain.Visibility = Visibility.Visible;
        PanSelect.IsHitTestVisible = false;
        PanMain.IsHitTestVisible = true;
        PanBack.IsHitTestVisible = false;
        PanBack.ScrollToHome();

        ModAnimation.AniStart(new[]
        {
            ModAnimation.AaOpacity(PanSelect, -PanSelect.Opacity, 70, 10),
            ModAnimation.AaTranslateX(PanSelect, 50d - ((TranslateTransform)PanSelect.RenderTransform).X, 90, 10),
            ModAnimation.AaCode(() => PanBack.ScrollToHome(), after: true),
            ModAnimation.AaOpacity(PanMain, 1d - PanMain.Opacity, 70, 100),
            ModAnimation.AaTranslateX(PanMain, -((TranslateTransform)PanMain.RenderTransform).X, 160, 100,
                new ModAnimation.AniEaseOutCubic()),
            ModAnimation.AaCode(() =>
            {
                PanSelect.Visibility = Visibility.Collapsed;
                PanBack.IsHitTestVisible = true;
            }, after: true)
        }, "PageDownloadBedrock SelectPageSwitch");
    }

    #endregion

    #region 选项卡片

    /// <summary>刷新两个选项卡片的可用性与选中状态。</summary>
    private void RefreshOptionCards()
    {
        var version = _selectedVersion;
        if (version is null) return;

        // 实例共存仅 UWP（.appx，ZIP 格式）可解包；GDK（.msixvc 加密容器）不可用
        var coexistAvailable = version.Kind == "UWP";
        CardCoexist.IsHitTestVisible = coexistAvailable;
        LabCoexist.Text = _selectedMode == BedrockInstallMode.Coexist
            ? Lang.Text("Bedrock.Install.State.Selected")
            : (coexistAvailable
                ? Lang.Text("Download.Install.State.CanAdd")
                : Lang.Text("Download.Install.State.NoVersion"));
        LabCoexist.Foreground = _selectedMode == BedrockInstallMode.Coexist
            ? (Brush)Application.Current.TryFindResource("ColorBrush1")
            : (Brush)Application.Current.TryFindResource("ColorBrushGray4");

        // 替换当前官方版只支持 UWP .appx；GDK 的 .msixvc 是加密容器，暂不支持由启动器覆盖安装
        var replaceAvailable = version.Kind == "UWP";
        CardReplace.IsHitTestVisible = replaceAvailable;
        LabReplace.Text = _selectedMode == BedrockInstallMode.Replace
            ? Lang.Text("Bedrock.Install.State.Selected")
            : (replaceAvailable
                ? Lang.Text("Download.Install.State.CanAdd")
                : Lang.Text("Bedrock.Install.State.ReplaceUnsupported"));
        LabReplace.Foreground = _selectedMode == BedrockInstallMode.Replace
            ? (Brush)Application.Current.TryFindResource("ColorBrush1")
            : (Brush)Application.Current.TryFindResource("ColorBrushGray4");

        BtnStart.IsEnabled = _selectedMode is not null;
    }

    /// <summary>点「实例共存」卡片：仅 UWP 可用，选中后互斥。</summary>
    private void CardCoexist_Click(object sender, MouseButtonEventArgs e)
    {
        if (_selectedVersion is null || _selectedVersion.Kind != "UWP") return;
        _selectedMode = BedrockInstallMode.Coexist;
        RefreshOptionCards();
    }

    /// <summary>点「替换当前官方版」卡片：仅 UWP 可用，选中后互斥。</summary>
    private void CardReplace_Click(object sender, MouseButtonEventArgs e)
    {
        if (_selectedVersion is null || _selectedVersion.Kind != "UWP") return;
        _selectedMode = BedrockInstallMode.Replace;
        RefreshOptionCards();
    }

    #endregion

    #region 开始下载

    /// <summary>
    ///     点「开始下载」：先下载，下载完成后**自动按所选方式安装**。<br/>
    ///     分支说明：UWP 版本的 Update ID 需要先解析成真实下载链；已缓存且大小匹配时跳过下载直接安装。
    /// </summary>
    private async void BtnStart_Click()
    {
        if (_selectedVersion is null || _selectedMode is null) return;
        var version = _selectedVersion;
        var mode = _selectedMode.Value;

        BtnStart.IsEnabled = false;

        try
        {
            // 已缓存且大小匹配 → 直接安装
            if (File.Exists(version.CachePath) &&
                (version.SizeBytes < 0 || new FileInfo(version.CachePath).Length == version.SizeBytes))
            {
                HintService.Hint(Lang.Text("Bedrock.Install.Cached"));
                _ = InstallAsync(version, mode);
                ExitSelectPage();
                return;
            }

            // UWP 需要先解析下载链
            var url = version.DownloadUrl;
            if (!string.IsNullOrEmpty(version.UpdateId))
            {
                HintService.Hint(Lang.Text("Bedrock.Install.Resolving"));
                url = await ModBedrockUwpResolve.ResolveDownloadUrlAsync(version.UpdateId) ?? "";
                if (string.IsNullOrEmpty(url))
                {
                    // 分支说明：Beta（预览测试版）需要微软账户令牌，匿名 FE3 解析必然失败，
                    // 给出明确的提示而不是笼统的「无法解析」。
                    HintService.Hint(
                        version.IsUwpBeta
                            ? Lang.Text("Bedrock.Install.BetaRequiresAccount")
                            : Lang.Text("Bedrock.Install.ResolveFailed"),
                        HintType.Error);
                    BtnStart.IsEnabled = _selectedMode is not null;
                    return;
                }
            }

            // 下载完成后自动安装
            ModBedrock.StartDownloadWithLoader(version, url, () => _ = InstallAsync(version, mode));
            ExitSelectPage();
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 开始下载失败", ModBase.LogLevel.Normal);
            HintService.Hint(Lang.Text("Bedrock.Download.Failed"), HintType.Error);
            BtnStart.IsEnabled = _selectedMode is not null;
        }
    }

    /// <summary>按所选方式安装已下载的包。</summary>
    private async Task InstallAsync(ModBedrock.BedrockVersionInfo version, BedrockInstallMode mode)
    {
        try
        {
            if (mode == BedrockInstallMode.Coexist)
            {
                HintService.Hint(Lang.Text("Bedrock.Loose.Extracting"));
                var instanceDir = await ModBedrockLoose.ExtractInstanceAsync(version.CachePath, version.Version);
                if (instanceDir is null)
                {
                    HintService.Hint(Lang.Text("Bedrock.Loose.ExtractFailed"), HintType.Error);
                    return;
                }

                HintService.Hint(Lang.Text("Bedrock.Loose.Registering"));
                var ok = await ModBedrockLoose.RegisterAsync(instanceDir);
                // 注意：这些文案用的是 %s 占位符，Lang.Text(key) 不会替换它，必须手动替换
                HintService.Hint(ok
                    ? Lang.Text("Bedrock.Loose.Ok").Replace("%s", version.Version)
                    : Lang.Text("Bedrock.Loose.RegisterFailed"), ok ? HintType.Success : HintType.Error);
            }
            else
            {
                HintService.Hint(Lang.Text("Bedrock.Download.Installing"));
                // 覆盖安装只负责执行与核实，这里按核实后的真实结果给出**一条**准确提示；
                // 具体失败原因（Add-AppxPackage 的输出）已由底层写入日志，不塞进单行 toast。
                var result = await ModBedrock.InstallPackageAsync(version.CachePath, version.Version);
                switch (result.Outcome)
                {
                    case BedrockInstallOutcome.Success:
                        HintService.Hint(Lang.Text("Bedrock.Download.InstallOkHint").Replace("%s", version.Version), HintType.Success);
                        break;
                    case BedrockInstallOutcome.FailedOldKept when result.Previous is not null:
                        HintService.Hint(Lang.Text("Bedrock.Download.InstallFailOldKept").Replace("%s", version.Version), HintType.Error);
                        break;
                    case BedrockInstallOutcome.FailedOldKept:
                        HintService.Hint(Lang.Text("Bedrock.Download.InstallFail"), HintType.Error);
                        break;
                    case BedrockInstallOutcome.FailedOldStateUnknown:
                        HintService.Hint(Lang.Text("Bedrock.Download.InstallFailStateUnknown"), HintType.Error);
                        break;
                    case BedrockInstallOutcome.FailedRolledBack:
                        HintService.Hint(Lang.Text("Bedrock.Download.InstallFailRolledBack").Replace("%s", version.Version), HintType.Warning);
                        break;
                    case BedrockInstallOutcome.FailedRollbackFailed:
                        HintService.Hint(Lang.Text("Bedrock.Download.InstallFailRollbackFailed"), HintType.Error);
                        break;
                }
            }
        }
        catch (Exception ex)
        {
            // 底层日志用 Normal，避免 ModBase 自动弹 Error 后再叠一条通用失败提示
            ModBase.Log(ex, "[Bedrock] 安装失败", ModBase.LogLevel.Normal);
            HintService.Hint(Lang.Text("Bedrock.Download.InstallFail"), HintType.Error);
        }
    }

    #endregion
}
