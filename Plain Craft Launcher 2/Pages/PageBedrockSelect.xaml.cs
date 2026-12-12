using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PCL.Core.App.Localization;

namespace PCL;

/// <summary>
///     基岩版「选择版本」页的右栏。<br/>
///     分支说明：布局与 Java 版「实例选择」右栏（<see cref="PageSelectRight" />）一致 ——
///     顶部搜索框 + 可折叠的 <see cref="MyCard" /> 分类卡片 + 高 42 的 <see cref="MyListItem" /> 条目。<br/>
///     分类由左栏 <see cref="PageBedrockSelectLeft" /> 决定：官方版本 / 多版本实例。
///     点击条目 = 选中该版本，返回启动页。
/// </summary>
public partial class PageBedrockSelect
{
    private List<BedrockInstallation> _installed = [];
    private bool _isRefreshing;

    public PageBedrockSelect()
    {
        InitializeComponent();
        PanVerSearchBox.HintText = Lang.Text("Bedrock.Select.Search.Hint");
        PanVerSearchBox.TextChanged += (_, _) => RefreshCurrentList();
        // 分支说明：与 Java 版右栏不同，这里用 MyPageRight 的 PageEnter 钩子刷新 ——
        // Loaded 在进入动画前就触发，PageEnter 在页面完全进入后才触发，
        // 保证「返回后重新进入」也能拿到最新的已装版本列表。
        PageEnter += () => _ = RefreshAsync();
    }

    /// <summary>进入页面时重新枚举已安装版本（GetInstalled 要起 PowerShell，放后台线程）。</summary>
    public async Task RefreshAsync()
    {
        if (_isRefreshing) return;
        _isRefreshing = true;
        try
        {
            PanLoad.Visibility = Visibility.Visible;
            _installed = await Task.Run(ModBedrock.GetInstalled);
            // 每次进入页面都默认显示「官方版本」（与 Java 版选择页默认第一个文件夹一致）
            var left = ModMain.frmBedrockSelectLeft;
            if (left is not null)
            {
                left.filter = BedrockVersionFilter.Official;
                left.SetFilterChecked(BedrockVersionFilter.Official);
            }
            _currentFilter = BedrockVersionFilter.Official;
            RefreshCurrentList();
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 枚举已安装版本失败", ModBase.LogLevel.Developer);
        }
        finally
        {
            PanLoad.Visibility = Visibility.Collapsed;
            _isRefreshing = false;
        }
    }

    /// <summary>按左栏分类刷新卡片（左栏勾选时调用）。</summary>
    public void RefreshList(BedrockVersionFilter filter)
    {
        _currentFilter = filter;
        RefreshCurrentList();
    }

    private BedrockVersionFilter _currentFilter = BedrockVersionFilter.Official;

    private void RefreshCurrentList()
    {
        try
        {
            PanMain.Children.Clear();

            var searchText = PanVerSearchBox.Text?.Trim().ToLower() ?? "";
            var items = _installed.Where(i => _currentFilter == BedrockVersionFilter.Instances
                    ? i.IsLoose
                    : !i.IsLoose)
                .Where(i => string.IsNullOrEmpty(searchText) ||
                            i.DisplayName.ToLower().Contains(searchText) ||
                            i.Version.ToLower().Contains(searchText))
                .ToList();

            if (items.Count == 0)
            {
                PanEmpty.Visibility = Visibility.Visible;
                PanMain.Visibility = Visibility.Collapsed;
                return;
            }

            PanEmpty.Visibility = Visibility.Collapsed;
            PanMain.Visibility = Visibility.Visible;

            var cardTitle = _currentFilter == BedrockVersionFilter.Instances
                ? Lang.Text("Bedrock.Select.Card.Instances")
                : Lang.Text("Bedrock.Select.Card.Official");

            var newCard = new MyCard
            {
                Title = $"{cardTitle} ({items.Count})",
                Margin = new Thickness(0d, 0d, 0d, 15d)
            };
            var newStack = new StackPanel
            {
                Margin = new Thickness(20d, MyCard.SwapedHeight, 18d, 0d),
                VerticalAlignment = VerticalAlignment.Top,
                RenderTransform = new TranslateTransform(0d, 0d),
                Tag = items
            };
            newCard.Children.Add(newStack);
            newCard.SwapControl = newStack;
            PanMain.Children.Add(newCard);

            // 分支说明：与 Java 版「默认展开的卡片」同一路径 —— 构造时直接调用
            // MyCard.StackInstall 填充条目。若像折叠卡片那样只设 InstallMethod，
            // IsSwapped=false 是默认值、setter 会直接 return，条目永远不被填充，
            // 表现为「第一次点击只是把假展开折起，第二下才真正展开」。
            MyCard.StackInstall(ref newStack, stack =>
            {
                foreach (var item in (List<BedrockInstallation>)stack.Tag)
                    stack.Children.Add(BuildVersionItem(item));
            });
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 渲染选择列表失败", ModBase.LogLevel.Developer);
        }
    }

    /// <summary>造一个版本条目（高 42 的 MyListItem，与 Java 版实例条目的观感一致）。</summary>
    private MyListItem BuildVersionItem(BedrockInstallation install)
    {
        // 图标：多版本实例用图层，官方正式版用草方块，预览版用命令方块
        var logo = install.IsLoose
            ? ModBase.pathImage + "Blocks/CobbleStone.png"
            : install.IsBeta
                ? ModBase.pathImage + "Blocks/CommandBlock.png"
                : ModBase.pathImage + "Blocks/Grass.png";

        var item = new MyListItem
        {
            Logo = logo,
            SnapsToDevicePixels = true,
            Title = install.DisplayName,
            Info = $"v{install.Version}",
            Height = 42d,
            Type = MyListItem.CheckType.Clickable,
            Tag = install
        };

        // 点整行 = 选中并返回启动页
        item.Click += (_, _) => SelectVersion(install);

        // 右侧图标：打开所在文件夹（官方版位置受系统保护，仅实例可用）
        item.ContentHandler = (sender, _) =>
        {
            var buttons = new List<MyIconButton>();

            // 管理：进入该版本的实例管理（概览 / 模组 / 材质包）
            var btnManage = new MyIconButton { LogoScale = 1.1d, SvgIcon = "lucide/settings" };
            btnManage.ToolTip = Lang.Text("Bedrock.Select.Manage");
            ToolTipService.SetPlacement(btnManage, PlacementMode.Center);
            ToolTipService.SetVerticalOffset(btnManage, 30d);
            ToolTipService.SetHorizontalOffset(btnManage, 2d);
            btnManage.Click += (_, _) => OpenManage(install);
            buttons.Add(btnManage);

            if (install.IsLoose)
            {
                var btnOpenFolder = new MyIconButton { LogoScale = 1.1d, SvgIcon = "lucide/folder-open" };
                btnOpenFolder.ToolTip = Lang.Text("Common.Action.OpenFolder");
                ToolTipService.SetPlacement(btnOpenFolder, PlacementMode.Center);
                ToolTipService.SetVerticalOffset(btnOpenFolder, 30d);
                ToolTipService.SetHorizontalOffset(btnOpenFolder, 2d);
                btnOpenFolder.Click += (_, _) =>
                {
                    try
                    {
                        if (!string.IsNullOrEmpty(install.InstallLocation) &&
                            Directory.Exists(install.InstallLocation))
                            Process.Start("explorer.exe", $"\"{install.InstallLocation}\"");
                    }
                    catch (Exception ex)
                    {
                        ModBase.Log(ex, "[Bedrock] 打开实例文件夹失败", ModBase.LogLevel.Developer);
                    }
                };
                buttons.Add(btnOpenFolder);
            }
            sender.Buttons = buttons.ToArray();
        };

        return item;
    }

    /// <summary>进入某个基岩版的实例管理。</summary>
    private static void OpenManage(BedrockInstallation install)
    {
        PageBedrockInstanceLeft.Install = install;
        ModMain.frmMain.PageChange(FormMain.PageType.BedrockInstance);
    }

    /// <summary>选中某个版本：写回启动页并返回。</summary>
    private void SelectVersion(BedrockInstallation install)
    {
        if (ModMain.frmLaunchLeft is null) return;

        ModMain.frmLaunchLeft.SetSelectedBedrockVersion(install);
        ModMain.frmMain.PageBack();
    }
}
