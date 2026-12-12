using System.Windows;
using PCL.Core.App.Localization;

namespace PCL;

/// <summary>
///     基岩版「选择版本」页的左栏。<br/>
///     分支说明：基岩版没有「文件夹」概念，左栏换成两个版本来源分类：
///     <see cref="BedrockVersionFilter.Official" />（商店正式/预览）与
///     <see cref="BedrockVersionFilter.Instances" />（松散注册的多版本实例）。
///     用户通过这里切换右侧卡片内容 —— 与 Java 版左栏切换文件夹的交互一致。
/// </summary>
public partial class PageBedrockSelectLeft
{
    /// <summary>当前选中的分类。</summary>
    public BedrockVersionFilter filter = BedrockVersionFilter.Official;

    public PageBedrockSelectLeft()
    {
        InitializeComponent();
        AnimatedControl = PanItem;
        // 每次重新挂载都回到「官方版本」（右栏 RefreshAsync 也会强制同步一次，双保险）
        Loaded += (_, _) => SetFilterChecked(BedrockVersionFilter.Official);
    }

    /// <summary>勾选事件改变右侧分类。</summary>
    private void PageCheck(object senderRaw, ModBase.RouteEventArgs e)
    {
        var sender = (MyListItem)senderRaw;
        if (sender.Tag is null) return;
        filter = (BedrockVersionFilter)(int)ModBase.Val(sender.Tag);
        ModMain.frmBedrockSelect?.RefreshList(filter);
    }

    /// <summary>把勾选状态同步到指定分类（不经过用户点击路径）。</summary>
    public void SetFilterChecked(BedrockVersionFilter value)
    {
        filter = value;
        var target = value == BedrockVersionFilter.Instances ? ItemInstances : ItemOfficial;
        target.SetChecked(true, false, true);
    }

    /// <summary>语言切换后刷新左栏文字。</summary>
    public void RefreshLanguage()
    {
        ItemOfficial.Title = Lang.Text("Bedrock.Select.Left.Official");
        ItemInstances.Title = Lang.Text("Bedrock.Select.Left.Instances");
    }
}

/// <summary>基岩版版本来源分类（左栏）。</summary>
public enum BedrockVersionFilter
{
    /// <summary>官方版本：商店正式版 / 预览版。</summary>
    Official = 0,

    /// <summary>多版本实例：松散注册的独立包。</summary>
    Instances = 1
}
