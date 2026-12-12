using System.Windows;
using System.Windows.Controls;

namespace PCL;

/// <summary>
///     基岩版实例管理的左栏。<br/>
///     分支说明：与 Java 版实例左栏（<see cref="PageInstanceLeft" />）同一套交互 ——
///     单选列表在自己这一层切换右栏页面（PageChangeRun），不经过 FormMain 的页面栈。
/// </summary>
public partial class PageBedrockInstanceLeft
{
    /// <summary>当前正在管理的基岩版实例（由实例选择页写入）。</summary>
    public static BedrockInstallation? Install;

    /// <summary>当前子页面编号。</summary>
    public FormMain.PageSubType pageID = FormMain.PageSubType.BedrockInstanceOverall;

    public PageBedrockInstanceLeft()
    {
        InitializeComponent();
        AnimatedControl = PanItem;
    }

    /// <summary>勾选事件改变右侧子页面。</summary>
    private void PageCheck(object sender, ModBase.RouteEventArgs e)
    {
        if (sender is MyListItem { Tag: { } tag })
            PageChange((FormMain.PageSubType)ModBase.Val(tag));
    }

    /// <summary>切换现有子页面（只换右栏，与 Java 版实例左栏一致）。</summary>
    public void PageChange(FormMain.PageSubType id)
    {
        if (pageID == id)
            return;
        ModAnimation.AniBeginControl();
        try
        {
            PageChangeRun((MyPageRight)PageGet(id));
            pageID = id;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "切换基岩版实例子页面失败（ID " + (int)id + "）", ModBase.LogLevel.Feedback);
        }
        finally
        {
            ModAnimation.AniEndControl();
        }
    }

    /// <summary>把右栏换成目标页面（带动画，与 Java 版 PageInstanceLeft.PageChangeRun 相同）。</summary>
    private static void PageChangeRun(MyPageRight target)
    {
        ModAnimation.AniStop("FrmMain PageChangeRight");
        if (target.Parent is not null)
            target.SetValue(ContentPresenter.ContentProperty, null);
        ModMain.frmMain!.pageRight = target;
        ((MyPageRight)ModMain.frmMain.PanMainRight.Child).PageOnExit();
        ModAnimation.AniStart(new[]
        {
            ModAnimation.AaCode(() =>
            {
                ((MyPageRight)ModMain.frmMain.PanMainRight.Child).PageOnForceExit();
                ModMain.frmMain.PanMainRight.Child = ModMain.frmMain.pageRight;
                ModMain.frmMain.pageRight.Opacity = 0d;
            }, 130),
            ModAnimation.AaCode(() =>
            {
                ModMain.frmMain.pageRight.Opacity = 1d;
                ModMain.frmMain.pageRight.PageOnEnter();
            }, 30, true)
        }, "PageLeft PageChange");
    }

    /// <summary>获取某个子页面对应的右栏实例。</summary>
    public object PageGet(FormMain.PageSubType id)
    {
        if ((int)id == -1 || id == FormMain.PageSubType.Default)
            id = pageID;
        switch (id)
        {
            case FormMain.PageSubType.BedrockInstanceOverall:
            {
                ModMain.frmBedrockInstanceOverview ??= new PageBedrockInstanceOverview();
                return ModMain.frmBedrockInstanceOverview;
            }
            case FormMain.PageSubType.BedrockInstanceMods:
            {
                ModMain.frmBedrockInstanceMods ??= new PageBedrockInstanceContent(PageBedrockInstanceContent.PackType.Behavior);
                return ModMain.frmBedrockInstanceMods;
            }
            case FormMain.PageSubType.BedrockInstancePacks:
            {
                ModMain.frmBedrockInstancePacks ??= new PageBedrockInstanceContent(PageBedrockInstanceContent.PackType.Resource);
                return ModMain.frmBedrockInstancePacks;
            }

            default:
            {
                throw new ArgumentOutOfRangeException(nameof(id), "未知的基岩版实例子页面编号：" + (int)id);
            }
        }
    }
}