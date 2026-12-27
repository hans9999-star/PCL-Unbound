using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PCL;

/// <summary>
///     基岩版内容包列表卡片（对齐 Java 版 <see cref="MyCompItem" /> 的视觉与交互）。<br/>
///     分支说明：保留下载 / 打开 CurseForge 网页两个按钮，整卡点击触发下载。
/// </summary>
public partial class MyBedrockCompItem
{
    private string stateLast;
    private bool isMouseDown;

    public MyBedrockCompItem()
    {
        InitializeComponent();

        MouseEnter += (_, _) => RefreshColor(this, EventArgs.Empty);
        MouseLeave += (_, _) => RefreshColor(this, EventArgs.Empty);
        MouseLeftButtonDown += Button_MouseDown;
        PreviewMouseLeftButtonUp += Button_MouseUp;
        MouseLeave += (_, _) => isMouseDown = false;
        BtnDownload.Click += (_, _) => DownloadRequested?.Invoke(Project);
        BtnOpen.Click += (_, _) => OpenRequested?.Invoke(Project);
    }

    /// <summary>当前卡片对应的内容包。</summary>
    public ModBedrockPack.PackProject Project { get; set; } = new();

    /// <summary>点击整卡时触发下载。</summary>
    public event Action<ModBedrockPack.PackProject>? DownloadRequested;

    /// <summary>点击「打开网页」按钮时触发。</summary>
    public event Action<ModBedrockPack.PackProject>? OpenRequested;

    // Logo
    public string Logo
    {
        get => PathLogo.Source?.ToString() ?? "";
        set => PathLogo.Source = string.IsNullOrEmpty(value) ? null : value;
    }

    // 标题
    public string Title
    {
        get => LabTitle.Text;
        set => LabTitle.Text = value;
    }

    // 简介
    public string Description
    {
        get => LabInfo.Text;
        set
        {
            LabInfo.Text = value;
            if (string.IsNullOrEmpty(value))
            {
                LabInfo.ToolTip = null;
                ToolTipInfo.Content = null;
            }
            else
            {
                ToolTipInfo.Content = value;
                LabInfo.ToolTip = ToolTipInfo;
            }
        }
    }

    // 主分类（替代 Java 版的版本列展示）
    public string Category
    {
        get => LabVersion.Text;
        set => LabVersion.Text = value;
    }

    // 下载量
    public string DownloadCountText
    {
        get => LabDownload.Text;
        set => LabDownload.Text = value;
    }

    // 更新时间
    public string TimeText
    {
        get => LabTime.Text;
        set => LabTime.Text = value;
    }

    // 来源
    public string SourceText
    {
        get => LabSource.Text;
        set => LabSource.Text = value;
    }

    /// <summary>刷新悬停颜色动画。</summary>
    public void RefreshColor(object sender, EventArgs e)
    {
        string stateNew;
        int time;
        if (IsMouseOver)
        {
            if (isMouseDown)
            {
                stateNew = "MouseDown";
                time = 120;
            }
            else
            {
                stateNew = "MouseOver";
                time = 120;
            }
        }
        else
        {
            stateNew = "Idle";
            time = 180;
        }

        if ((stateLast ?? "") == (stateNew ?? ""))
            return;
        stateLast = stateNew;

        if (IsLoaded && !ModAnimation.AniExitsAnyControl())
        {
            var ani = new List<ModAnimation.AniData>();
            if (IsMouseOver)
            {
                ani.Add(ModAnimation.AaOpacity(PanButtons, 1d - PanButtons.Opacity,
                    (int)Math.Round(time * 0.35d), (int)Math.Round(time * 0.15d)));
                ani.AddRange(new[]
                {
                    ModAnimation.AaColor(RectBack, Border.BackgroundProperty,
                        isMouseDown ? "ColorBrush6" : "ColorBrushBg1", time),
                    ModAnimation.AaOpacity(RectBack, 1d - RectBack.Opacity, time,
                        ease: new ModAnimation.AniEaseOutFluent())
                });
                ani.Add(ModAnimation.AaScaleTransform(RectBack,
                    1d - ((ScaleTransform)RectBack.RenderTransform).ScaleX,
                    (int)Math.Round(time * 1.2d), ease: new ModAnimation.AniEaseOutFluent()));
            }
            else
            {
                ani.Add(ModAnimation.AaOpacity(PanButtons, -PanButtons.Opacity, (int)Math.Round(time * 0.4d)));
                ani.AddRange(new[]
                {
                    ModAnimation.AaOpacity(RectBack, -RectBack.Opacity, time),
                    ModAnimation.AaColor(RectBack, Border.BackgroundProperty,
                        isMouseDown ? "ColorBrush6" : "ColorBrush7", time),
                    ModAnimation.AaScaleTransform(RectBack, 0.996d - ((ScaleTransform)RectBack.RenderTransform).ScaleX,
                        time, ease: new ModAnimation.AniEaseOutFluent()),
                    ModAnimation.AaScaleTransform(RectBack, -0.196d, 1, after: true)
                });
            }

            ModAnimation.AniStart(ani, "BedrockCompItem Color " + Uuid);
        }
        else
        {
            ModAnimation.AniStop("BedrockCompItem Color " + Uuid);
            if (_RectBack is not null)
                RectBack.Opacity = 0d;
            PanButtons.Opacity = 0d;
        }
    }

    // 点击判定：点到按钮区域时不触发整卡点击
    private void Button_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!isMouseDown)
            return;
        DownloadRequested?.Invoke(Project);
    }

    private void Button_MouseDown(object sender, MouseButtonEventArgs e)
    {
        var clickPosition = e.GetPosition(this);
        var isClickOnButton =
            _IsClickOnActionButton(BtnDownload, clickPosition) ||
            _IsClickOnActionButton(BtnOpen, clickPosition);
        if (isClickOnButton) return;

        var isClickOnLabInfo = false;
        if (LabInfo.Visibility == Visibility.Visible)
        {
            var labInfoBounds = new Rect(LabInfo.TranslatePoint(new Point(0d, 0d), this), LabInfo.RenderSize);
            isClickOnLabInfo = labInfoBounds.Contains(clickPosition);
        }

        if (IsMouseDirectlyOver || isClickOnLabInfo) isMouseDown = true;
    }

    private bool _IsClickOnActionButton(FrameworkElement button, Point clickPosition)
    {
        if (button is null || button.Visibility != Visibility.Visible) return false;
        var bounds = new Rect(button.TranslatePoint(new Point(0d, 0d), this), button.RenderSize);
        return bounds.Contains(clickPosition);
    }

    private Border _RectBack;

    public Border RectBack
    {
        get
        {
            if (_RectBack is null)
            {
                var rect = new Border
                {
                    Name = "RectBack",
                    CornerRadius = new CornerRadius(3d),
                    RenderTransform = new ScaleTransform(0.8d, 0.8d),
                    RenderTransformOrigin = new Point(0.5d, 0.5d),
                    BorderThickness = new Thickness(ModBase.GetWPFSize(1d)),
                    SnapsToDevicePixels = true,
                    IsHitTestVisible = false,
                    Opacity = 0d
                };
                rect.SetResourceReference(Border.BackgroundProperty, "ColorBrush7");
                rect.SetResourceReference(Border.BorderBrushProperty, "ColorBrush6");
                SetColumnSpan(rect, 999);
                SetRowSpan(rect, 999);
                Children.Insert(0, rect);
                _RectBack = rect;
            }

            return _RectBack;
        }
    }

    public int Uuid = ModBase.GetUuid();
}
