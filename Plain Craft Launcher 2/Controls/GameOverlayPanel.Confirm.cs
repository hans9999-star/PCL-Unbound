using System.Windows;
using System.Windows.Input;

namespace PCL;

/// <summary>
///     叠加面板内的确认层。<br/>
///     分支说明：面板是**独立置顶窗口**，用 <c>ModMain.MyMsgBox</c> 会把弹窗画到启动器主窗口上 ——
///     玩家人在游戏里，却必须切回启动器才能点「确定」，体验很割裂
///     （「删除宏」和「退出游戏」原先都是这个毛病）。<br/>
///     因此确认一律在面板内部完成：阴影遮罩 + 居中确认框，天然盖在面板所有内容之上。
/// </summary>
public partial class GameOverlayPanel
{
    /// <summary>待确认的动作；为 null 表示当前没有待确认的操作。</summary>
    private Action? _pendingConfirm;

    /// <summary>在面板内弹出确认；用户点「确定」后执行 <paramref name="onConfirm" />。</summary>
    private void AskConfirm(string message, Action onConfirm)
    {
        _pendingConfirm = onConfirm;
        TextConfirmMessage.Text = message;
        PanConfirm.Visibility = Visibility.Visible;
    }

    /// <summary>收起确认层并清掉待确认动作。</summary>
    private void CloseConfirm()
    {
        PanConfirm.Visibility = Visibility.Collapsed;
        _pendingConfirm = null;
    }

    private void BtnConfirmYes_Click(object sender, MouseButtonEventArgs e)
    {
        var action = _pendingConfirm;

        // 先收起再执行：动作里可能会关面板甚至结束游戏进程，
        // 留着一个还按着的确认框会让界面状态变得很难预料。
        CloseConfirm();

        try
        {
            action?.Invoke();
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Overlay] 确认后执行操作失败", ModBase.LogLevel.Hint);
        }
    }

    private void BtnConfirmNo_Click(object sender, MouseButtonEventArgs e) => CloseConfirm();
}
