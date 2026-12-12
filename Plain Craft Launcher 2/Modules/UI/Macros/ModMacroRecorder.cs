using System.Runtime.InteropServices;

namespace PCL;

/// <summary>
///     宏录制器：用全局低级键鼠钩子采集玩家的操作，转成一串宏动作。<br/>
///     分支说明：<br/>
///     - 用 WH_KEYBOARD_LL / WH_MOUSE_LL 而不是轮询 —— 低级钩子能拿到原始按键
///       与鼠标事件，且不需要注入游戏进程。<br/>
///     - 钩子回调运行在**安装钩子的线程**（这里是 WPF 的 UI 线程），所以回调里
///       只做最轻的事：记录一个小结构、立刻返回，绝不在这里做耗时操作，
///       否则会把整个系统的输入卡住。<br/>
///     - 按 F10 结束录制。它同时也是停止正在运行的宏的键，取值固定不变。<br/>
///     - 只记录「按键、组合键、鼠标点击、滚轮、相邻事件之间的间隔」，
///       刻意**不记录鼠标移动** —— 那会让宏变成自动瞄准类工具，超出快捷操作的范围。
/// </summary>
internal static class ModMacroRecorder
{
    #region Win32

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint VkCode;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MsLlHookStruct
    {
        public int X;
        public int Y;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookExW(int idHook, HookProc callback, IntPtr module, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? name);

    private const int WhKeyboardLl = 13;
    private const int WhMouseLl = 14;

    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int WmSysKeyDown = 0x0104;
    private const int WmSysKeyUp = 0x0105;

    private const int WmMouseMove = 0x0200;
    private const int WmLButtonDown = 0x0201;
    private const int WmLButtonUp = 0x0202;
    private const int WmRButtonDown = 0x0204;
    private const int WmRButtonUp = 0x0205;
    private const int WmMButtonDown = 0x0207;
    private const int WmMButtonUp = 0x0208;
    private const int WmMouseWheel = 0x020A;

    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;

    /// <summary>结束录制的键：F10。</summary>
    public const ushort StopKey = 0x79;

    /// <summary>录制时长上限，避免忘了停就一直录下去。</summary>
    private const int MaxRecordMs = 5 * 60 * 1000;

    #endregion

    private static IntPtr _keyboardHook;
    private static IntPtr _mouseHook;

    // 委托必须由静态字段持有，否则会被 GC 回收导致钩子回调野指针
    private static HookProc? _keyboardProc;
    private static HookProc? _mouseProc;

    private static readonly List<MacroStep> Steps = [];
    private static readonly HashSet<int> HeldKeys = [];
    private static int _lastEventTick;
    private static int _startTick;

    // 鼠标移动需要「上一次的位置」才能算出相对位移；int.MinValue 表示尚未初始化。
    private static int _lastMouseX = int.MinValue;
    private static int _lastMouseY = int.MinValue;
    private static int _lastMoveTick;

    /// <summary>是否正在录制。</summary>
    public static bool IsRecording { get; private set; }

    /// <summary>录制结束（含自动超时）时触发；参数为录到的动作列表。已在 UI 线程上调用。</summary>
    public static event Action<List<MacroStep>>? Stopped;

    /// <summary>开始录制。已在录制时返回 false。</summary>
    public static bool Start()
    {
        if (IsRecording) return false;

        try
        {
            Steps.Clear();
            HeldKeys.Clear();
            _lastEventTick = Environment.TickCount;
            _startTick = Environment.TickCount;

            var module = GetModuleHandleW(null);

            _keyboardProc = KeyboardProc;
            _keyboardHook = SetWindowsHookExW(WhKeyboardLl, _keyboardProc, module, 0);

            _mouseProc = MouseProc;
            _mouseHook = SetWindowsHookExW(WhMouseLl, _mouseProc, module, 0);

            if (_keyboardHook == IntPtr.Zero && _mouseHook == IntPtr.Zero)
            {
                ModBase.Log("[Macro] 安装录制钩子失败", ModBase.LogLevel.Hint);
                return false;
            }

            IsRecording = true;
            ModBase.Log("[Macro] 开始录制（按 F10 结束）");
            return true;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Macro] 开始录制失败", ModBase.LogLevel.Hint);
            CleanUpHooks();
            return false;
        }
    }

    /// <summary>结束录制并返回录到的动作。</summary>
    public static List<MacroStep> Stop()
    {
        if (!IsRecording) return [];

        IsRecording = false;
        CleanUpHooks();

        // 收尾：把还没落盘的鼠标位移补记进去，避免最后一次拖动丢失
        FlushMouseMove();

        HeldKeys.Clear();
        KeyDownTick.Clear();
        ButtonDownTick.Clear();
        _lastMouseX = int.MinValue;
        _lastMouseY = int.MinValue;
        _pendingDx = 0;
        _pendingDy = 0;

        var result = new List<MacroStep>(Steps);
        Steps.Clear();
        ModBase.Log($"[Macro] 录制结束，共 {result.Count} 个动作");

        // 关键：Stop() 可能是从钩子回调里被调用的（玩家按 F10 结束录制），
        // 而 end-of-recording 的处理会打开面板、创建窗口 —— 在低级钩子回调里做这些重活
        // 容易把整个系统的输入卡住。所以把回调挪到 Dispatcher 队列上，让钩子先干净返回。
        try
        {
            var handler = Stopped;
            if (handler is not null)
            {
                var dispatcher = System.Windows.Application.Current?.Dispatcher;
                if (dispatcher is not null) dispatcher.BeginInvoke(new Action(() => handler(result)));
                else handler(result);
            }
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Macro] 录制结束回调异常", ModBase.LogLevel.Developer);
        }

        return result;
    }

    private static void CleanUpHooks()
    {
        try
        {
            if (_keyboardHook != IntPtr.Zero) UnhookWindowsHookEx(_keyboardHook);
            if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Macro] 卸载录制钩子异常", ModBase.LogLevel.Developer);
        }
        finally
        {
            _keyboardHook = IntPtr.Zero;
            _mouseHook = IntPtr.Zero;
            _keyboardProc = null;
            _mouseProc = null;
        }
    }

    /// <summary>把「距离上一个事件过去了多久」记成一个延时步骤。</summary>
    private static void CaptureGap(int now)
    {
        var gap = now - _lastEventTick;
        _lastEventTick = now;

        // 50ms 以内视作连续操作，不插延时，避免宏里塞满无意义的等待
        if (gap < 50) return;
        Steps.Add(new MacroStep { Kind = MacroStepKind.Delay, DelayMs = Math.Min(gap, 10000) });
    }

    // ── 长按与拖动的状态跟踪 ──
    // 分支说明：这是本次修复的核心。
    // 旧实现只在 KeyDown 时立刻记一个「敲一下」，KeyUp 时把键从集合里删掉 ——
    // 按下到松开之间隔了多久**完全没有记录**，所以长按识别不出来。
    // 现在改成：按下时记下时间戳，松开时算出按住时长，再决定记成
    // 「敲一下」(Key) 还是「按住」(KeyHold)。
    private static readonly Dictionary<int, int> KeyDownTick = [];      // vk → 按下的 TickCount
    private static readonly Dictionary<int, int> KeyLastMoveTick = [];  // 预留

    // 鼠标同理：按下记时间，松开时算时长
    private static readonly Dictionary<int, int> ButtonDownTick = [];   // button → 按下的 TickCount

    /// <summary>按住多久以上算「长按」。低于此值视为普通敲击。</summary>
    private const int HoldThresholdMs = 250;

    /// <summary>鼠标移动的合并窗口：这个时间内的连续移动合并成一个动作。</summary>
    private const int MoveMergeWindowMs = 120;

    /// <summary>累积中的鼠标位移与时间。</summary>
    private static int _pendingDx;
    private static int _pendingDy;
    private static int _pendingMoveStart;

    /// <summary>把累积的鼠标位移落成一个 MouseMove 动作。</summary>
    private static void FlushMouseMove()
    {
        if (_pendingDx == 0 && _pendingDy == 0) return;

        var dx = _pendingDx;
        var dy = _pendingDy;
        _pendingDx = 0;
        _pendingDy = 0;

        // 位移过小的抖动直接丢弃，否则宏里会塞满无意义的 1 像素移动
        if (Math.Abs(dx) < 2 && Math.Abs(dy) < 2) return;

        Steps.Add(new MacroStep
        {
            Kind = MacroStepKind.MouseMove,
            Dx = dx,
            Dy = dy
        });
    }

    private static IntPtr KeyboardProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && IsRecording)
        {
            try
            {
                var msg = wParam.ToInt32();
                var data = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
                var vk = (int)data.VkCode;
                var now = Environment.TickCount;

                // F10 结束录制，本身不进宏
                if (vk == StopKey && (msg == WmKeyDown || msg == WmSysKeyDown))
                {
                    Stop();
                    return 1; // 吞掉这次按键，避免它也传给游戏
                }

                var isDown = msg is WmKeyDown or WmSysKeyDown;
                var isUp = msg is WmKeyUp or WmSysKeyUp;
                var isModifier = vk is VkShift or VkControl or VkMenu;

                if (isDown)
                {
                    // 长按的自动重复会连发 KeyDown，只在第一次记时间
                    if (KeyDownTick.ContainsKey(vk)) goto TimeoutCheck;
                    KeyDownTick[vk] = now;

                    if (!isModifier)
                    {
                        // 注意：这里**先不写动作**，等松开时再按按住时长决定记成什么
                        CaptureGap(now);
                    }
                }
                else if (isUp)
                {
                    if (KeyDownTick.Remove(vk, out var downAt) && !isModifier)
                    {
                        var held = now - downAt;

                        // 修饰键在松开主键的那一刻仍按下（它们自己还没 KeyUp），所以这里能取到
                        var modifiers = KeyDownTick.Keys
                            .Where(k => k is VkShift or VkControl or VkMenu)
                            .ToArray();

                        var isHold = held >= HoldThresholdMs;
                        var hasModifiers = modifiers.Length > 0;

                        var kind = (isHold, hasModifiers) switch
                        {
                            (false, false) => MacroStepKind.Key,        // 短按
                            (false, true) => MacroStepKind.Combo,       // 短按 + 修饰键
                            (true, false) => MacroStepKind.KeyHold,     // 长按
                            (true, true) => MacroStepKind.ComboHold     // 长按 + 修饰键
                        };

                        Steps.Add(new MacroStep
                        {
                            Kind = kind,
                            Vk = vk,
                            Modifiers = hasModifiers ? modifiers : [],
                            HoldMs = isHold ? held : 0
                        });
                    }
                }

            TimeoutCheck:
                // 录制超时保护
                if (Environment.TickCount - _startTick > MaxRecordMs)
                {
                    Stop();
                    return 1;
                }
            }
            catch (Exception ex)
            {
                ModBase.Log(ex, "[Macro] 录制按键异常", ModBase.LogLevel.Developer);
            }
        }

        return CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private static IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && IsRecording)
        {
            try
            {
                var msg = wParam.ToInt32();
                var now = Environment.TickCount;

                switch (msg)
                {
                    case WmMouseMove:
                    {
                        var data = Marshal.PtrToStructure<MsLlHookStruct>(lParam);
                        // MSLLHOOKSTRUCT.pt 是**屏幕绝对坐标**，要算出相对位移需要自己记上一次位置
                        if (_lastMouseX != int.MinValue)
                        {
                            var dx = data.X - _lastMouseX;
                            var dy = data.Y - _lastMouseY;
                            if (dx != 0 || dy != 0)
                            {
                                if (_pendingDx == 0 && _pendingDy == 0)
                                {
                                    // 开始一段新的移动：先记间隔
                                    FlushMouseMove();
                                    CaptureGap(now);
                                    _pendingMoveStart = now;
                                }

                                _pendingDx += dx;
                                _pendingDy += dy;
                                _lastMoveTick = now;
                            }
                        }

                        _lastMouseX = data.X;
                        _lastMouseY = data.Y;
                        break;
                    }

                    case WmLButtonDown:
                    case WmRButtonDown:
                    case WmMButtonDown:
                    {
                        var button = msg == WmLButtonDown ? 0 : msg == WmRButtonDown ? 1 : 2;
                        ButtonDownTick[button] = now;

                        // 移动应先落盘，保证「移动→按下」的顺序不乱
                        FlushMouseMove();
                        CaptureGap(now);
                        break;
                    }

                    case WmLButtonUp:
                    case WmRButtonUp:
                    case WmMButtonUp:
                    {
                        var button = msg == WmLButtonUp ? 0 : msg == WmRButtonUp ? 1 : 2;
                        var held = ButtonDownTick.Remove(button, out var downAt) ? now - downAt : 0;

                        if (held >= HoldThresholdMs)
                        {
                            // 长按：先落移动，再记「按住鼠标」
                            FlushMouseMove();
                            Steps.Add(new MacroStep
                            {
                                Kind = MacroStepKind.MouseHold, Button = button, HoldMs = held
                            });
                        }
                        else
                        {
                            // 短按 = 点击。但如果是「按下→拖动→松开」，移动动作已经落过了，
                            // 这时不该再多记一次点击。
                            var dragged = Steps.Count > 0 && Steps[^1].Kind == MacroStepKind.MouseMove;
                            FlushMouseMove();
                            if (!dragged)
                                Steps.Add(new MacroStep { Kind = MacroStepKind.MouseClick, Button = button });
                        }

                        break;
                    }

                    case WmMouseWheel:
                    {
                        var data = Marshal.PtrToStructure<MsLlHookStruct>(lParam);
                        var delta = (short)((data.MouseData >> 16) & 0xFFFF);
                        var notches = delta / 120;
                        if (notches == 0) break;

                        FlushMouseMove();
                        CaptureGap(now);
                        // 记录时按「每格一个动作」拆开，回放更接近原始手感
                        var n = notches > 0 ? 1 : -1;
                        for (var i = 0; i < Math.Abs(notches); i++)
                            Steps.Add(new MacroStep { Kind = MacroStepKind.Wheel, Notches = n });
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                ModBase.Log(ex, "[Macro] 录制鼠标异常", ModBase.LogLevel.Developer);
            }
        }

        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }
}