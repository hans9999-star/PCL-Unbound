using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PCL.Core.App.Localization;

namespace PCL;

/// <summary>
///     基岩版实例「概览」页。<br/>
///     分支说明：卡片布局与 Java 版实例概览一致，展示包信息 + 常用快捷操作。
///     实例来源为 <see cref="PageBedrockInstanceLeft.Install" />。
/// </summary>
public partial class PageBedrockInstanceOverview
{
    public PageBedrockInstanceOverview()
    {
        InitializeComponent();
        Loaded += (_, _) => RefreshInfo();
        PageEnter += RefreshInfo;
    }

    /// <summary>刷新版本信息卡片。</summary>
    private void RefreshInfo()
    {
        try
        {
            PanInfo.Children.Clear();

            var install = PageBedrockInstanceLeft.Install;
            if (install is null)
            {
                PanInfo.Children.Add(new TextBlock
                {
                    Text = Lang.Text("Instance.Bedrock.NoSelection"),
                    Opacity = 0.7
                });
                return;
            }

            AddRow("Instance.Bedrock.Field.Name", install.DisplayName);
            AddRow("Instance.Bedrock.Field.Version", install.Version);
            AddRow("Instance.Bedrock.Field.Package", install.PackageName);
            AddRow("Instance.Bedrock.Field.Family", install.FamilyName);
            AddRow("Instance.Bedrock.Field.Aumid", install.Aumid);
            AddRow("Instance.Bedrock.Field.Type",
                install.IsLoose ? Lang.Text("Instance.Bedrock.Type.Loose") : Lang.Text("Instance.Bedrock.Type.Store"));
            AddRow("Instance.Bedrock.Field.Location", install.InstallLocation);

            var dataDir = ModBedrockPack.GetComMojangDir(install) ?? "";
            AddRow("Instance.Bedrock.Field.DataDir",
                Directory.Exists(dataDir) ? dataDir : Lang.Text("Instance.Bedrock.DataDir.NotCreated"));
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Bedrock] 刷新实例概览失败", ModBase.LogLevel.Developer);
        }
    }

    /// <summary>加一行「标签：值」（标签在左、值可选中复制）。</summary>
    private void AddRow(string labelKey, string value)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 9) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var label = new TextBlock
        {
            Text = Lang.Text(labelKey),
            Opacity = 0.65,
            VerticalAlignment = VerticalAlignment.Top
        };
        var val = new TextBox
        {
            Text = value,
            IsReadOnly = true,
            BorderThickness = new Thickness(0),
            Background = System.Windows.Media.Brushes.Transparent,
            TextWrapping = TextWrapping.Wrap,
            IsTabStop = false,
            Padding = new Thickness(0)
        };
        Grid.SetColumn(val, 1);
        grid.Children.Add(label);
        grid.Children.Add(val);
        PanInfo.Children.Add(grid);
    }

    /// <summary>打开一个目录（不存在则提示）。</summary>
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

    private void BtnLaunch_Click(object sender, MouseButtonEventArgs e)
    {
        var install = PageBedrockInstanceLeft.Install;
        if (install is null) return;

        if (ModBedrock.IsRunning())
        {
            HintService.Hint(Lang.Text("Bedrock.AlreadyRunning"));
            return;
        }

        if (ModBedrock.Launch(install))
            HintService.Hint(Lang.Text("Bedrock.Launching").Replace("%s", install.DisplayName));
        else
            HintService.Hint(Lang.Text("Bedrock.LaunchFailed"));
    }

    private void BtnInstallDir_Click(object sender, MouseButtonEventArgs e) =>
        OpenDir(PageBedrockInstanceLeft.Install?.InstallLocation);

    private void BtnDataDir_Click(object sender, MouseButtonEventArgs e) =>
        OpenDir(ModBedrockPack.GetComMojangDir(PageBedrockInstanceLeft.Install));

    private void BtnResourceDir_Click(object sender, MouseButtonEventArgs e) =>
        OpenDir(ModBedrockPack.GetPacksDir(PageBedrockInstanceLeft.Install, "resource_packs"));

    private void BtnBehaviorDir_Click(object sender, MouseButtonEventArgs e) =>
        OpenDir(ModBedrockPack.GetPacksDir(PageBedrockInstanceLeft.Install, "behavior_packs"));
}