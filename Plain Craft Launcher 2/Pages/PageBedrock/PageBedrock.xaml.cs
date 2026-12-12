using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PCL.Core.App.Localization;

namespace PCL;

/// <summary>
///     基岩版**启动**页。<br/>
///     分支说明：基岩版的**下载**功能已合并进顶栏「下载」页（见 PageDownloadBedrock），
///     本页只负责「启动已安装的基岩版」以及未安装时引导去下载页。
/// </summary>
public partial class PageBedrock
{
    private List<BedrockInstallation> _installations = [];
    private bool _isLoading;

    public PageBedrock()
    {
        InitializeComponent();
        Loaded += (_, _) => Refresh();
    }

    /// <summary>重新枚举已安装的基岩版。</summary>
    private async void Refresh()
    {
        if (_isLoading) return;
        _isLoading = true;

        try
        {
            PanVersions.Children.Clear();
            BtnRefresh.IsEnabled = false;

            // GetInstalled() 要起 PowerShell，放到后台线程免得卡界面
            _installations = await Task.Run(ModBedrock.GetInstalled);
            BuildInstalledList();

            // Xbox 账号状态（读注册表，很快，同步即可）
            RefreshXboxAccount();
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 刷新基岩版列表失败", ModBase.LogLevel.Developer);
        }
        finally
        {
            BtnRefresh.IsEnabled = true;
            _isLoading = false;
        }
    }

    private void BuildInstalledList()
    {
        PanVersions.Children.Clear();

        var hasAny = _installations.Count > 0;
        CardEmpty.Visibility = hasAny ? Visibility.Collapsed : Visibility.Visible;

        foreach (var installation in _installations)
            PanVersions.Children.Add(BuildInstalledCard(installation));
    }

    /// <summary>为单个已安装版本造一张卡片（含启动按钮）。</summary>
    private FrameworkElement BuildInstalledCard(BedrockInstallation installation)
    {
        var card = new MyCard { Margin = new Thickness(0, 0, 0, 15) };
        var panel = new StackPanel { Margin = new Thickness(25, 25, 25, 20) };

        // 第一行：名称 + 版本号
        var titleRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        titleRow.Children.Add(new TextBlock
        {
            Text = installation.DisplayName,
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center
        });
        titleRow.Children.Add(new TextBlock
        {
            Text = $"v{installation.Version}",
            FontSize = 13,
            Opacity = 0.7,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        });
        panel.Children.Add(titleRow);

        // 第二行：包名（技术信息，小字）
        panel.Children.Add(new TextBlock
        {
            Text = installation.PackageName,
            FontSize = 11.5,
            Opacity = 0.45,
            Margin = new Thickness(0, 0, 0, 12)
        });

        // 第三行：启动按钮
        var button = new MyButton
        {
            Text = Lang.Text("Bedrock.Launch"),
            ColorType = MyButton.ColorState.Highlight,
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(18, 6, 18, 6)
        };
        var target = installation;
        button.Click += (_, _) => LaunchBedrock(target);
        panel.Children.Add(button);

        card.Children.Add(panel);
        return card;
    }

    private void LaunchBedrock(BedrockInstallation installation)
    {
        if (ModBedrock.IsRunning())
        {
            HintService.Hint(Lang.Text("Bedrock.AlreadyRunning"));
            return;
        }

        if (ModBedrock.Launch(installation))
        {
            HintService.Hint(Lang.Text("Bedrock.Launching").Replace("%s", installation.DisplayName));
            ModBase.Log($"[Bedrock] 已发出启动命令：{installation.DisplayName} {installation.Version}");
        }
        else
        {
            HintService.Hint(Lang.Text("Bedrock.LaunchFailed"));
        }
    }

    /// <summary>
    ///     刷新 Xbox 账号状态。<br/>
    ///     分支说明：基岩版使用 Windows **系统级 Xbox 账号**，这里显示的就是
    ///     游戏真正会用的那个账号；启动器只做状态展示与登录引导，不代替登录。
    /// </summary>
    private void RefreshXboxAccount()
    {
        try
        {
            var account = ModBedrockXbox.GetAccount();

            if (account is null)
            {
                // 未登录
                PanAccountInfo.Visibility = Visibility.Collapsed;
                PanNotSignedIn.Visibility = Visibility.Visible;
                BtnXboxLogin.Text = Lang.Text("Bedrock.Xbox.OpenXbox");
                return;
            }

            // 已登录
            PanAccountInfo.Visibility = Visibility.Visible;
            PanNotSignedIn.Visibility = Visibility.Collapsed;

            LabGamertag.Text = account.DisplayGamertag;

            var metaParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(account.Xuid)) metaParts.Add($"XUID {account.Xuid}");
            if (!string.IsNullOrWhiteSpace(account.Email)) metaParts.Add(account.Email);
            if (!string.IsNullOrWhiteSpace(account.AgeGroup)) metaParts.Add(account.AgeGroup);
            LabAccountMeta.Text = string.Join(" · ", metaParts);

            BtnXboxLogin.Text = Lang.Text("Bedrock.Xbox.SwitchAccount");
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 刷新 Xbox 账号状态失败", ModBase.LogLevel.Developer);
        }
    }

    private void BtnRefresh_Click(object sender, MouseButtonEventArgs e) => Refresh();

    /// <summary>打开 Xbox 应用登录 / 切换账号。</summary>
    private void BtnXboxLogin_Click(object sender, MouseButtonEventArgs e) => ModBedrockXbox.OpenXboxApp();

    /// <summary>打开 Windows 账户设置。</summary>
    private void BtnXboxSettings_Click(object sender, MouseButtonEventArgs e) =>
        ModBedrockXbox.OpenWindowsAccountSettings();

    private void BtnOpenStore_Click(object sender, MouseButtonEventArgs e) => ModBedrock.OpenStorePage();

    /// <summary>跳转到「下载」页的基岩版分类。</summary>
    private void BtnGoDownload_Click(object sender, MouseButtonEventArgs e)
    {
        try
        {
            // 分支说明：基岩版下载已合并进下载页，这里直接切到下载页并定位到基岩版分类
            ModMain.frmMain?.PageChange(FormMain.PageType.Download, FormMain.PageSubType.DownloadBedrock);
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 跳转到下载页失败", ModBase.LogLevel.Developer);
        }
    }
}
