using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PCL.Core.App.Localization;

namespace PCL;

/// <summary>
///     叠加面板的「自定义宏」部分。<br/>
///     分支说明：<br/>
///     - 单独拆成部分类，避免把主文件继续撑大。<br/>
///     - 执行宏与录制都必须**先关掉面板** —— 面板是置顶窗口，开着就不是游戏持有焦点，
///       SendInput 发出去的键会被面板自己吃掉。<br/>
///     - 面板关闭后按钮就点不到了，所以「停止」由 F10 承担（见 ModMacroRunner / ModMacroRecorder）。
/// </summary>
public partial class GameOverlayPanel
{
    private MacroDefinition? _editingMacro;
    private readonly List<MacroStep> _editingSteps = [];
    private readonly List<(MacroStep Step, TextBox? Box)> _editingRows = [];

    /// <summary>录制结束后面板是关闭状态，用这个字段把录到的动作交给下一次新建的面板实例。</summary>
    private static List<MacroStep>? _pendingRecordedSteps;

    #region 宏按钮列表

    /// <summary>在内置宏之后追加用户自定义的宏。</summary>
    private void BuildCustomMacroButtons()
    {
        foreach (var macro in ModMacroStore.All)
        {
            var captured = macro;

            var run = new MyButton
            {
                Text = captured.Name,
                Margin = new Thickness(0, 0, 4, 8),
                Padding = new Thickness(12, 6, 12, 6),
                MinWidth = 88,
                ColorType = MyButton.ColorState.Normal,
                ToolTip = captured.Summary
            };
            run.Click += (_, _) =>
            {
                if (ModMacroRunner.IsRunning) ModMacroRunner.Stop();
                else ExecuteCustomMacro(captured);
            };
            PanMacroButtons.Children.Add(run);

            // 紧凑的「编辑」入口：列表里放一个字按钮就够，删除放在编辑器里
            var edit = new MyButton
            {
                Text = "⋯",
                Margin = new Thickness(0, 0, 10, 8),
                Padding = new Thickness(10, 6, 10, 6),
                ColorType = MyButton.ColorState.Normal,
                ToolTip = Lang.Text("Main.Overlay.Macro.Edit")
            };
            edit.Click += (_, _) => OpenMacroEditor(captured);
            PanMacroButtons.Children.Add(edit);
        }
    }

    /// <summary>执行一个自定义宏：先关面板，再交给执行器。</summary>
    private void ExecuteCustomMacro(MacroDefinition macro)
    {
        HidePanel();
        _ = ModMacroRunner.RunAsync(macro);
    }

    #endregion

    #region 新建 / 录制 / 停止

    private void BtnMacroNew_Click(object sender, MouseButtonEventArgs e) => OpenMacroEditor(null);

    private async void BtnMacroRecord_Click(object sender, MouseButtonEventArgs e)
    {
        if (ModMacroRecorder.IsRecording) return;

        // 录制期间面板必须关掉，否则玩家的操作都进了面板、录不到游戏里的动作
        HidePanel();
        ModGameMacro.BringGameToFront();

        // 等焦点真正回到游戏再挂钩子；这里刻意保持在 UI 线程上 ——
        // 低级键鼠钩子要求安装它的线程有消息循环，UI 线程才有。
        await Task.Delay(450).ConfigureAwait(true);

        ModMacroRecorder.Stopped -= OnRecordingStopped;
        ModMacroRecorder.Stopped += OnRecordingStopped;

        if (!ModMacroRecorder.Start())
        {
            ModMacroRecorder.Stopped -= OnRecordingStopped;
            HintService.Hint(Lang.Text("Main.Overlay.Macro.RecordFailed"), HintType.Error);
        }
    }

    private void BtnMacroStop_Click(object sender, MouseButtonEventArgs e)
    {
        if (ModMacroRecorder.IsRecording) ModMacroRecorder.Stop();
        else ModMacroRunner.Stop();

        // Stop() 会把 CancellationToken 置为已取消，IsRunning 立刻变 false，
        // 所以这里马上刷新即可 —— 否则按钮停完还留在那，又像「点了没反应」。
        RefreshMacroStopButton();
    }

    /// <summary>录制结束：把动作交给重新打开的面板，直接进编辑器让用户命名与微调。</summary>
    private void OnRecordingStopped(List<MacroStep> steps)
    {
        ModMacroRecorder.Stopped -= OnRecordingStopped;

        if (steps.Count == 0)
        {
            HintService.Hint(Lang.Text("Main.Overlay.Macro.RecordEmpty"));
            return;
        }

        _pendingRecordedSteps = steps;

        // 面板可能已经开着 —— 玩家在录制途中按了 Shift+Tab 就会这样。
        // 那种情况下 Open() 会因为窗口已存在而直接返回，录到的东西没人接收，
        // 所以这里必须主动把结果交给现有面板，而不是傻等新面板来取。
        if (ModGameOverlay.Panel is { } opened)
        {
            _pendingRecordedSteps = null;
            opened.BeginEditRecording(steps);
            return;
        }

        // 面板在开始录制时已经关掉了，这里重新打开
        ModGameOverlay.Open(() => new GameOverlayPanel());
    }

    /// <summary>把刚录到的动作交给一个已经打开的面板去编辑。</summary>
    internal void BeginEditRecording(List<MacroStep> steps) => OpenMacroEditor(new MacroDefinition
    {
        Name = DateTime.Now.ToString("HH:mm:ss") + " 录制",
        Steps = steps
    });

    /// <summary>面板加载时检查是否有刚录好的动作待接管。</summary>
    private void OpenPendingRecording()
    {
        RefreshMacroStopButton();

        var steps = _pendingRecordedSteps;
        if (steps is null) return;

        _pendingRecordedSteps = null;
        BeginEditRecording(steps);
    }

    /// <summary>
    ///     刷新「停止」按钮。<br/>
    ///     分支说明：只认「有宏正在运行」。<br/>
    ///     曾经把「正在录制」也算进来，结果按钮会在录制结束后依然显示，
    ///     但那时 Runner 里根本没有运行中的宏，点下去只是打一行日志、毫无反应 ——
    ///     玩家看到的正是「结束按钮点不动」。
    /// </summary>
    private void RefreshMacroStopButton()
    {
        BtnMacroStop.Visibility = ModMacroRunner.IsRunning ? Visibility.Visible : Visibility.Collapsed;
    }

    #endregion

    #region 编辑器

    /// <summary>打开编辑器；<paramref name="macro" /> 为 null 表示新建。</summary>
    private void OpenMacroEditor(MacroDefinition? macro)
    {
        // 必须先切到「快捷操作」页签：编辑器就放在 PanMacroTab 里面，
        // 而面板刚打开时停在「查询」页（PanMacroTab 是 Collapsed 的），
        // 直接设 Visible 会看不见编辑器 —— 录制结束后面板重开时会表现得像「没反应」。
        SwitchTab(3);

        // 每次进编辑器都从常态按钮开始，别把上次的确认态带过来

        _editingMacro = macro ?? new MacroDefinition { Name = Lang.Text("Main.Overlay.Macro.New") };
        _editingSteps.Clear();
        _editingSteps.AddRange(macro?.Steps ?? []);

        // 删除只对「已经存在的宏」有意义；新建时藏起来，免得点了不知道该删什么
        BtnMacroDelete.Visibility = macro is null ? Visibility.Collapsed : Visibility.Visible;

        TextMacroName.Text = _editingMacro.Name;
        TextMacroRepeat.Text = Math.Max(1, _editingMacro.RepeatCount).ToString();
        CheckMacroLoop.Checked = _editingMacro.Loop;
        TextMacroInterval.Text = Math.Max(0, _editingMacro.LoopIntervalMs).ToString();

        RebuildStepRows();
        PanMacroEdit.Visibility = Visibility.Visible;
    }

    private void CloseMacroEditor()
    {
        PanMacroEdit.Visibility = Visibility.Collapsed;
        _editingMacro = null;
        _editingRows.Clear();
    }

    /// <summary>按当前动作列表重建行。</summary>
    private void RebuildStepRows()
    {
        PanMacroSteps.Children.Clear();
        _editingRows.Clear();

        for (var i = 0; i < _editingSteps.Count; i++)
        {
            var step = _editingSteps[i];
            var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var label = new TextBlock
            {
                Text = StepKindName(step.Kind),
                Foreground = System.Windows.Media.Brushes.White,
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            Grid.SetColumn(label, 0);
            row.Children.Add(label);

            TextBox? box = null;
            if (step.Kind is MacroStepKind.Key or MacroStepKind.Combo or MacroStepKind.Delay or MacroStepKind.Text)
            {
                box = new TextBox
                {
                    Background = new System.Windows.Media.SolidColorBrush(
                        System.Windows.Media.Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
                    Foreground = System.Windows.Media.Brushes.White,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(8, 5, 8, 5),
                    FontSize = 13,
                    CaretBrush = System.Windows.Media.Brushes.White,
                    Text = step.Kind switch
                    {
                        MacroStepKind.Delay => step.DelayMs.ToString(),
                        MacroStepKind.Text => step.Text,
                        _ => ModMacroKeyMap.Format(step.Vk, step.Modifiers)
                    }
                };
                Grid.SetColumn(box, 1);
                row.Children.Add(box);
            }
            else
            {
                var desc = new TextBlock
                {
                    Text = step.Describe(),
                    Foreground = new System.Windows.Media.SolidColorBrush(
                        System.Windows.Media.Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)),
                    FontSize = 13,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(desc, 1);
                row.Children.Add(desc);
            }

            var up = MakeRowButton("↑", 2, i, -1);
            var down = MakeRowButton("↓", 3, i, 1);
            var del = MakeRowButton("✕", 4, i, 0);
            row.Children.Add(up);
            row.Children.Add(down);
            row.Children.Add(del);

            PanMacroSteps.Children.Add(row);
            _editingRows.Add((step, box));
        }
    }

    private MyButton MakeRowButton(string text, int column, int index, int delta)
    {
        var button = new MyButton
        {
            Text = text,
            Margin = new Thickness(6, 0, 0, 0),
            Padding = new Thickness(10, 5, 10, 5),
            ColorType = MyButton.ColorState.Normal
        };
        button.Click += (_, _) =>
        {
            ApplyStepValues();

            if (delta == 0)
            {
                if (index >= 0 && index < _editingSteps.Count) _editingSteps.RemoveAt(index);
            }
            else
            {
                var target = index + delta;
                if (index >= 0 && index < _editingSteps.Count && target >= 0 && target < _editingSteps.Count)
                    (_editingSteps[index], _editingSteps[target]) = (_editingSteps[target], _editingSteps[index]);
            }

            RebuildStepRows();
        };
        Grid.SetColumn(button, column);
        return button;
    }

    private static string StepKindName(MacroStepKind kind) => kind switch
    {
        MacroStepKind.Key => Lang.Text("Main.Overlay.Macro.AddKey"),
        MacroStepKind.Combo => Lang.Text("Main.Overlay.Macro.AddKey"),
        MacroStepKind.MouseClick => Lang.Text("Main.Overlay.Macro.AddLeft"),
        MacroStepKind.Wheel => Lang.Text("Main.Overlay.Macro.AddWheelUp"),
        MacroStepKind.Delay => Lang.Text("Main.Overlay.Macro.AddDelay"),
        MacroStepKind.Text => Lang.Text("Main.Overlay.Macro.AddText"),
        _ => kind.ToString()
    };

    /// <summary>添加动作按钮：按 Tag 决定加哪种步骤。</summary>
    private void BtnAddStep_Click(object sender, MouseButtonEventArgs e)
    {
        var tag = (sender as FrameworkElement)?.Tag as string ?? "Key";

        ApplyStepValues();

        MacroStep? step = tag switch
        {
            "Left" => new MacroStep { Kind = MacroStepKind.MouseClick, Button = 0 },
            "Right" => new MacroStep { Kind = MacroStepKind.MouseClick, Button = 1 },
            "Middle" => new MacroStep { Kind = MacroStepKind.MouseClick, Button = 2 },
            "WheelUp" => new MacroStep { Kind = MacroStepKind.Wheel, Notches = 1 },
            "WheelDown" => new MacroStep { Kind = MacroStepKind.Wheel, Notches = -1 },
            "Delay" => new MacroStep { Kind = MacroStepKind.Delay, DelayMs = 200 },
            "Text" => new MacroStep { Kind = MacroStepKind.Text, Text = "" },
            _ => new MacroStep { Kind = MacroStepKind.Key, Vk = 0x20 }
        };

        _editingSteps.Add(step);
        RebuildStepRows();
    }

    /// <summary>把行里输入框的内容写回动作对象（保存或改动顺序前调用）。</summary>
    private void ApplyStepValues()
    {
        foreach (var (step, box) in _editingRows)
        {
            if (box is null) continue;

            switch (step.Kind)
            {
                case MacroStepKind.Delay:
                    step.DelayMs = int.TryParse(box.Text, out var ms) ? Math.Clamp(ms, 1, 60000) : 200;
                    break;

                case MacroStepKind.Text:
                    step.Text = box.Text ?? "";
                    break;

                case MacroStepKind.Key:
                case MacroStepKind.Combo:
                    if (ModMacroKeyMap.TryParse(box.Text, out var vk, out var mods))
                    {
                        step.Vk = vk;
                        step.Modifiers = mods;
                        // 带修饰键就升级成组合键，去掉修饰键就退回单键
                        step.Kind = mods.Length > 0 ? MacroStepKind.Combo : MacroStepKind.Key;
                    }
                    break;
            }
        }
    }

    /// <summary>
    ///     点「删除」：交给面板内的共用确认层。
    /// </summary>
    private void BtnMacroDelete_Click(object sender, MouseButtonEventArgs e)
    {
        if (_editingMacro is null) return;
        AskConfirm(Lang.Text("Main.Overlay.Macro.DeleteConfirm"), DeleteEditingMacro);
    }

    /// <summary>确认后真正删除当前编辑的宏。</summary>
    private void DeleteEditingMacro()
    {
        if (_editingMacro is null) return;

        var name = _editingMacro.Name;
        ModMacroStore.Remove(_editingMacro.Id);
        ModBase.Log($"[Macro] 已删除宏「{name}」");
        CloseMacroEditor();

        // 列表重建，删掉的按钮要立刻消失
        PanMacroButtons.Children.Clear();
        BuildMacroButtons();
    }

    private void BtnMacroSave_Click(object sender, MouseButtonEventArgs e)
    {
        if (_editingMacro is null) return;

        ApplyStepValues();

        var name = TextMacroName.Text?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            HintService.Hint(Lang.Text("Main.Overlay.Macro.NameRequired"));
            return;
        }

        _editingMacro.Name = name;
        _editingMacro.Steps = [.. _editingSteps];
        _editingMacro.RepeatCount = int.TryParse(TextMacroRepeat.Text, out var times) ? Math.Clamp(times, 1, 9999) : 1;
        _editingMacro.Loop = CheckMacroLoop.Checked == true;
        _editingMacro.LoopIntervalMs = int.TryParse(TextMacroInterval.Text, out var gap) ? Math.Clamp(gap, 0, 600000) : 200;

        ModMacroStore.AddOrUpdate(_editingMacro);
        CloseMacroEditor();

        // 列表重建：先清空再重来，避免内置宏被重复追加
        PanMacroButtons.Children.Clear();
        BuildMacroButtons();
    }

    private void BtnMacroCancel_Click(object sender, MouseButtonEventArgs e) => CloseMacroEditor();

    #endregion
}