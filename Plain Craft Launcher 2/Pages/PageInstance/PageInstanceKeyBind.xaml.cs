using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using PCL.Core.App.Localization;

namespace PCL;

/// <summary>
///     实例的按键管理页。<br/>
///     分支说明：<br/>
///     - 读取该实例 <c>options.txt</c> 里的全部 <c>key_*</c> 行，列表展示并可修改绑定；<br/>
///     - 「录入」模式：点一下待改的按键，然后按下想要的键，直接写入（与游戏内改键体验一致）；<br/>
///     - 游戏运行时 options.txt 被占用，保存会失败，因此顶部会提示先关闭游戏。
/// </summary>
public partial class PageInstanceKeyBind
{
    /// <summary>当前正在录入的条目（null 表示未进入录入模式）。</summary>
    private ModKeyBinding.Binding? _capturing;

    /// <summary>本次会话里被改动过的绑定（键名 → 新值）。</summary>
    private readonly Dictionary<string, string> _pending = new(StringComparer.OrdinalIgnoreCase);

    public PageInstanceKeyBind()
    {
        InitializeComponent();
        PanScroll = PanBack;
        PanSearch.HintText = Lang.Text("Instance.KeyBind.SearchHint");
        PanSearch.TextChanged += (_, _) => RefreshList();
        Loaded += (_, _) => RefreshList();
        PageEnter += RefreshList;
        // 录入模式：捕获下一次按键
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private void BtnRefresh_Click(object sender, MouseButtonEventArgs e) => RefreshList();

    private void BtnSave_Click(object sender, MouseButtonEventArgs e)
    {
        if (_pending.Count == 0) return;
        var instance = PageInstanceLeft.McInstance;
        if (instance is null) return;

        var n = ModKeyBinding.Write(instance, _pending);
        if (n > 0)
        {
            HintService.Hint(Lang.Text("Instance.KeyBind.Saved", n), HintType.Success);
            _pending.Clear();
            BtnSave.IsEnabled = false;
            RefreshList();
        }
        else
        {
            HintService.Hint(Lang.Text("Instance.KeyBind.SaveFailed"), HintType.Error);
        }
    }

    private void BtnReset_Click(object sender, MouseButtonEventArgs e)
    {
        _pending.Clear();
        BtnSave.IsEnabled = false;
        _capturing = null;
        RefreshList();
        HintService.Hint(Lang.Text("Instance.KeyBind.ResetDone"));
    }

    /// <summary>重建列表。</summary>
    private void RefreshList()
    {
        try
        {
            PanList.Children.Clear();
            LabEmpty.Visibility = Visibility.Collapsed;
            _capturing = null;

            var instance = PageInstanceLeft.McInstance;
            if (instance is null)
            {
                ShowEmpty(Lang.Text("Instance.Bedrock.NoSelection"));
                return;
            }

            var path = ModGameSettingsFile.GetPath(instance);
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path))
            {
                ShowEmpty(Lang.Text("Instance.KeyBind.NoOptions"));
                return;
            }

            var bindings = ModKeyBinding.Read(instance);
            if (bindings.Count == 0)
            {
                ShowEmpty(Lang.Text("Instance.KeyBind.Empty"));
                return;
            }

            var search = PanSearch.Text?.Trim().ToLower() ?? "";
            var shown = bindings.Where(b =>
                    string.IsNullOrEmpty(search) ||
                    b.Key.ToLower().Contains(search) ||
                    DisplayName(b.Key).ToLower().Contains(search) ||
                    b.Value.ToLower().Contains(search))
                .ToList();

            if (shown.Count == 0)
            {
                ShowEmpty(Lang.Text("Instance.KeyBind.NoMatch"));
                return;
            }

            foreach (var binding in shown)
                PanList.Children.Add(BuildItem(binding));
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[KeyBind] 刷新按键列表失败", ModBase.LogLevel.Developer);
        }
    }

    private void ShowEmpty(string message)
    {
        LabEmpty.Text = message;
        LabEmpty.Visibility = Visibility.Visible;
    }

    private MyListItem BuildItem(ModKeyBinding.Binding binding)
    {
        // 待保存的改动优先显示
        var currentValue = _pending.TryGetValue(binding.Key, out var pending2) ? pending2 : binding.Value;

        var item = new MyListItem
        {
            Title = DisplayName(binding.Key),
            Info = currentValue,
            Height = 42d,
            Type = MyListItem.CheckType.Clickable,
            Tag = binding,
            SnapsToDevicePixels = true,
            SvgIcon = "lucide/keyboard"
        };

        if (_pending.ContainsKey(binding.Key))
            item.Info = currentValue + "  " + Lang.Text("Instance.KeyBind.Modified");

        // 点整行 = 进入录入模式
        item.Click += (_, _) => StartCapture(binding);
        item.ContentHandler = (sender, _) =>
        {
            var btnSet = new MyIconButton { SvgIcon = "lucide/pencil" };
            btnSet.ToolTip = Lang.Text("Instance.KeyBind.Rebind");
            ToolTipService.SetPlacement(btnSet, PlacementMode.Center);
            ToolTipService.SetVerticalOffset(btnSet, 30d);
            ToolTipService.SetHorizontalOffset(btnSet, 2d);
            btnSet.Click += (_, _) => StartCapture(binding);

            var btnClear = new MyIconButton { SvgIcon = "lucide/x" };
            btnClear.ToolTip = Lang.Text("Instance.KeyBind.Unbind");
            ToolTipService.SetPlacement(btnClear, PlacementMode.Center);
            ToolTipService.SetVerticalOffset(btnClear, 30d);
            ToolTipService.SetHorizontalOffset(btnClear, 2d);
            btnClear.Click += (_, _) =>
            {
                _pending[binding.Key] = "key.keyboard.unknown";
                BtnSave.IsEnabled = true;
                RefreshList();
            };

            sender.Buttons = new[] { btnSet, btnClear };
        };

        return item;
    }

    /// <summary>进入录入模式，等待用户按下一个键。</summary>
    private void StartCapture(ModKeyBinding.Binding binding)
    {
        _capturing = binding;
        HintService.Hint(Lang.Text("Instance.KeyBind.PressKey", DisplayName(binding.Key)));
        Focus();
    }

    /// <summary>录入模式下捕获按键。</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_capturing is null) return;

        // Esc 取消
        if (e.Key == Key.Escape)
        {
            _capturing = null;
            HintService.Hint(Lang.Text("Instance.KeyBind.Canceled"));
            e.Handled = true;
            return;
        }

        var token = ToMinecraftToken(e.Key, Keyboard.Modifiers);
        if (token is null) return;

        _pending[_capturing.Key] = token;
        BtnSave.IsEnabled = true;
        _capturing = null;
        e.Handled = true;
        RefreshList();
    }

    /// <summary>
    ///     把 WPF 的按键转换成 Minecraft 的按键标识。<br/>
    ///     例如 Space → <c>key.keyboard.space</c>，A → <c>key.keyboard.a</c>，
    ///     Ctrl+K → <c>key.keyboard.keyboard.k</c>（Minecraft 用 modifiers 前缀表示组合键）。
    /// </summary>
    private static string? ToMinecraftToken(Key key, ModifierKeys modifiers)
    {
        // 只按修饰键本身时不算数，避免误录
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.System)
            return null;

        var name = key switch
        {
            Key.Space => "space",
            Key.Enter => "enter",
            Key.Tab => "tab",
            Key.Back => "backspace",
            Key.Escape => "escape",
            Key.Delete => "delete",
            Key.Insert => "insert",
            Key.Home => "home",
            Key.End => "end",
            Key.PageUp => "page.up",
            Key.PageDown => "page.down",
            Key.Up => "up",
            Key.Down => "down",
            Key.Left => "left",
            Key.Right => "right",
            >= Key.A and <= Key.Z => key.ToString().ToLowerInvariant(),
            >= Key.D0 and <= Key.D9 => ((int)key - (int)Key.D0).ToString(),
            >= Key.NumPad0 and <= Key.NumPad9 => "keypad." + ((int)key - (int)Key.NumPad0),
            >= Key.F1 and <= Key.F24 => key.ToString().ToLowerInvariant(),
            Key.OemMinus => "minus",
            Key.OemPlus => "equal",
            Key.OemOpenBrackets => "left.bracket",
            Key.OemCloseBrackets => "right.bracket",
            Key.OemSemicolon => "semicolon",
            Key.OemQuotes => "apostrophe",
            Key.OemComma => "comma",
            Key.OemPeriod => "period",
            Key.OemQuestion => "slash",
            Key.OemPipe => "backslash",
            Key.OemTilde => "grave",
            _ => null
        };
        if (name is null) return null;

        // 组合键：Minecraft 用 keyboard.<modifier>.<name> 的形式
        var prefix = "";
        if ((modifiers & ModifierKeys.Control) != 0) prefix += "keyboard.";
        if ((modifiers & ModifierKeys.Shift) != 0) prefix += "left.shift.";
        if ((modifiers & ModifierKeys.Alt) != 0) prefix += "left.alt.";

        return "key.keyboard." + prefix + name;
    }

    /// <summary>
    ///     把 <c>key_jump</c> 这类内部键名转成用户能看懂的名字。<br/>
    ///     有本地化条目就用条目，没有就回退成去掉 <c>key_</c> 前缀的原名。
    /// </summary>
    private static string DisplayName(string key)
    {
        var translationKey = "Instance.KeyBind.Name." + key;
        var text = Lang.Text(translationKey);
        // 资源缺失时 Lang.Text 返回键本身，此时回退
        if (text == translationKey)
            return key.StartsWith("key_", StringComparison.OrdinalIgnoreCase) ? key[4..] : key;
        return text;
    }
}
