using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using PCL.Core.App.Localization;
using PCL.Core.UI;

namespace PCL;

/// <summary>
///     基岩版实例的内容管理页（模组 / 材质包共用）。<br/>
///     分支说明：<br/>
///     · 交互与 Java 版实例的模组管理一致：导入内容包 / 打开目录 / 刷新 + 列表项删除。<br/>
///     · 基岩版的「模组」本质是行为包（behavior_packs），「材质包」是资源包（resource_packs），
///       两者结构相同（一个含 manifest.json 的目录），所以共用一个页面，靠构造参数区分。
/// </summary>
public partial class PageBedrockInstanceContent
{
    /// <summary>内容类型。</summary>
    public enum PackType
    {
        /// <summary>资源包（材质包）。</summary>
        Resource = 0,

        /// <summary>行为包（模组 / Addon）。</summary>
        Behavior = 1
    }

    private readonly PackType _type;

    private string PackDirName => _type == PackType.Behavior ? "behavior_packs" : "resource_packs";

    public PageBedrockInstanceContent() : this(PackType.Resource)
    {
    }

    public PageBedrockInstanceContent(PackType type)
    {
        _type = type;
        InitializeComponent();
        CardContent.Title = Lang.Text(type == PackType.Behavior
            ? "Instance.Bedrock.Mods.Title"
            : "Instance.Bedrock.Packs.Title");
        PanScroll = PanBack;
        Loaded += (_, _) => RefreshList();
        PageEnter += RefreshList;
    }

    /// <summary>刷新列表。</summary>
    private void RefreshList()
    {
        try
        {
            // 分支说明：加载卡片（PanLoad）在 XAML 里是默认可见的，
            // 必须在每次刷新结束时隐藏，否则它会一直悬浮在内容上方。
            PanLoad.Visibility = Visibility.Visible;
            PanList.Children.Clear();
            LabEmpty.Visibility = Visibility.Collapsed;

            var install = PageBedrockInstanceLeft.Install;
            if (install is null)
            {
                ShowEmpty(Lang.Text("Instance.Bedrock.NoSelection"));
                return;
            }

            var dir = ModBedrockPack.GetPacksDir(install, PackDirName);
            if (dir is null)
            {
                // 数据目录还没生成（该版本从没启动过）
                ShowEmpty(Lang.Text("Instance.Bedrock.Content.DataDirMissing"));
                return;
            }

            var packs = ModBedrockPack.ListInstalled(install, PackDirName);
            if (packs.Count == 0)
            {
                ShowEmpty(Lang.Text("Instance.Bedrock.Content.Empty"));
                return;
            }

            foreach (var pack in packs)
                PanList.Children.Add(BuildItem(pack));
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 刷新实例内容列表失败", ModBase.LogLevel.Developer);
        }
        finally
        {
            PanLoad.Visibility = Visibility.Collapsed;
        }
    }

    private void ShowEmpty(string message)
    {
        LabEmpty.Text = message;
        LabEmpty.Visibility = Visibility.Visible;
    }

    /// <summary>造一个内容包条目（高 42 的 MyListItem，图标取包内 pack_icon.png）。</summary>
    private MyListItem BuildItem(ModBedrockPack.InstalledPack pack)
    {
        var item = new MyListItem
        {
            Title = pack.Name,
            Height = 42d,
            Type = MyListItem.CheckType.Clickable,
            Tag = pack,
            SnapsToDevicePixels = true
        };

        // 图标：优先包内 pack_icon.png
        var icon = Path.Combine(pack.Path, "pack_icon.png");
        if (File.Exists(icon))
            item.Logo = icon;
        else
            item.SvgIcon = _type == PackType.Behavior ? "lucide/puzzle" : "lucide/image";

        // 副标题：版本 · 大小
        var infoParts = new List<string>();
        if (!string.IsNullOrEmpty(pack.Version)) infoParts.Add("v" + pack.Version);
        if (pack.SizeBytes > 0) infoParts.Add($"{pack.SizeBytes / 1024d / 1024d:N1} MB");
        if (!string.IsNullOrEmpty(pack.Uuid)) infoParts.Add(pack.Uuid);
        if (infoParts.Count > 0) item.Info = string.Join(" · ", infoParts);

        // 点整行 = 打开包目录
        item.Click += (_, _) => OpenDir(pack.Path);

        // 右侧图标按钮：打开目录 / 删除
        item.ContentHandler = (sender, _) =>
        {
            var btnOpen = new MyIconButton { SvgIcon = "lucide/folder-open" };
            btnOpen.ToolTip = Lang.Text("Common.Action.OpenFolder");
            ToolTipService.SetPlacement(btnOpen, PlacementMode.Center);
            ToolTipService.SetVerticalOffset(btnOpen, 30d);
            ToolTipService.SetHorizontalOffset(btnOpen, 2d);
            btnOpen.Click += (_, _) => OpenDir(pack.Path);

            var btnDelete = new MyIconButton { SvgIcon = "lucide/trash-2" };
            btnDelete.ToolTip = Lang.Text("Common.Action.Delete");
            ToolTipService.SetPlacement(btnDelete, PlacementMode.Center);
            ToolTipService.SetVerticalOffset(btnDelete, 30d);
            ToolTipService.SetHorizontalOffset(btnDelete, 2d);
            btnDelete.Click += (_, _) => DeletePack(pack);

            sender.Buttons = new[] { btnOpen, btnDelete };
        };

        return item;
    }

    /// <summary>删除内容包（需确认）。</summary>
    private void DeletePack(ModBedrockPack.InstalledPack pack)
    {
        var install = PageBedrockInstanceLeft.Install;
        if (install is null) return;

        if (ModMain.MyMsgBox(
                Lang.Text("Instance.Bedrock.Content.DeleteConfirm", pack.Name),
                Lang.Text("Common.Action.Delete"),
                Lang.Text("Common.Action.Confirm"),
                Lang.Text("Common.Action.Cancel"), isWarn: true) != 1)
            return;

        if (ModBedrockPack.DeletePack(install, PackDirName, pack.FolderName))
        {
            HintService.Hint(Lang.Text("Instance.Bedrock.Content.DeleteOk", pack.Name), HintType.Success);
            RefreshList();
        }
        else
        {
            HintService.Hint(Lang.Text("Instance.Bedrock.Content.DeleteFailed"), HintType.Error);
        }
    }

    private void BtnImport_Click(object sender, MouseButtonEventArgs e)
    {
        var install = PageBedrockInstanceLeft.Install;
        if (install is null) return;

        var file = SystemDialogs.SelectFile(
            Lang.Text("Instance.Bedrock.Content.ImportFilter"),
            Lang.Text("Instance.Bedrock.Content.Import"));
        if (string.IsNullOrEmpty(file)) return;

        if (ModBedrockPack.InstallToInstance(file, install))
        {
            HintService.Hint(Lang.Text("Instance.Bedrock.Content.ImportOk", Path.GetFileName(file)),
                HintType.Success);
            RefreshList();
        }
        else
        {
            HintService.Hint(Lang.Text("Instance.Bedrock.Content.ImportFailed"), HintType.Error);
        }
    }

    private void BtnOpenFolder_Click(object sender, MouseButtonEventArgs e) =>
        OpenDir(ModBedrockPack.GetPacksDir(PageBedrockInstanceLeft.Install, PackDirName));

    private void BtnRefresh_Click(object sender, MouseButtonEventArgs e) => RefreshList();

    private static void OpenDir(string? dir)
    {
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
        {
            HintService.Hint(Lang.Text("Instance.Bedrock.DirMissing"));
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{dir}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 打开目录失败", ModBase.LogLevel.Hint);
        }
    }
}