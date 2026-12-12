using System.Runtime.InteropServices;
using PCL.Core.App.Localization;

namespace PCL;

/// <summary>
///     自定义宏的执行器。<br/>
///     分支说明：<br/>
///     - 整个执行过程包在 <see cref="ModGameMacro.RunOnGameAsync" /> 里 ——
///       SendInput 只送达前台窗口，必须先关掉面板、把游戏切回前台再发，
///       否则按键会被面板自己吃掉。<br/>
///     - 循环宏（<see cref="MacroDefinition.Loop" />）会一直跑，用一个
///       CancellationToken 让面板上的「停止」能随时把它叫停。<br/>
///     - 取消属于正常流程，不能记成执行失败，所以单独捕获 OperationCanceledException。
/// </summary>
internal static class ModMacroRunner
{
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

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookExW(int idHook, HookProc callback, IntPtr module, uint threadId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? name);

    private const int WhKeyboardLl = 13;

    private static IntPtr _stopKeyHook;
    private static HookProc? _stopKeyProc;

    private static CancellationTokenSource? _cts;

    /// <summary>当前是否有宏正在执行。</summary>
    public static bool IsRunning => _cts is { IsCancellationRequested: false };

    /// <summary>请求停止当前宏。</summary>
    public static void Stop()
    {
        try
        {
            _cts?.Cancel();
            ModBase.Log("[Macro] 已请求停止当前宏");
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Macro] 停止宏失败", ModBase.LogLevel.Developer);
        }
    }

    /// <summary>执行一个宏。重复次数与循环由宏自身定义。</summary>
    public static async Task RunAsync(MacroDefinition macro)
    {
        if (macro.Steps.Count == 0)
        {
            HintService.Hint(Lang.Text("Main.Overlay.Macro.Empty"));
            return;
        }

        if (IsRunning)
        {
            HintService.Hint(Lang.Text("Main.Overlay.Macro.Busy"));
            return;
        }

        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        // 钩子必须在 UI 线程上安装（低级钩子要求安装线程有消息循环），
        // 这里位于 RunAsync 第一个 await 之前，仍在调用方的 UI 线程上。
        InstallStopKeyHook();

        try
        {
            await ModGameMacro.RunOnGameAsync(async () =>
            {
                var rounds = macro.Loop ? int.MaxValue : Math.Max(1, macro.RepeatCount);

                for (var round = 0; round < rounds; round++)
                {
                    token.ThrowIfCancellationRequested();

                    foreach (var step in macro.Steps)
                    {
                        token.ThrowIfCancellationRequested();
                        await ExecuteStepAsync(step).ConfigureAwait(false);
                    }

                    if (!macro.Loop) continue;
                    if (macro.LoopIntervalMs > 0)
                        await Task.Delay(macro.LoopIntervalMs, token).ConfigureAwait(false);
                }
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            ModBase.Log("[Macro] 宏已被停止");
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Macro] 执行宏出错", ModBase.LogLevel.Hint);
        }
        finally
        {
            UninstallStopKeyHook();
            _cts?.Dispose();
            _cts = null;
        }
    }

    /// <summary>
    ///     执行期间挂一个只认 F10 的键盘钩子，让循环宏能被停下来。<br/>
    ///     分支说明：宏执行时面板是关着的，面板上的「停止」按钮根本点不到，
    ///     所以必须有个不依赖面板的出口。只在宏运行期间挂钩，跑完立刻卸掉。
    /// </summary>
    private static void InstallStopKeyHook()
    {
        try
        {
            _stopKeyProc = StopKeyProc;
            _stopKeyHook = SetWindowsHookExW(WhKeyboardLl, _stopKeyProc, GetModuleHandleW(null), 0);
            if (_stopKeyHook == IntPtr.Zero)
                ModBase.Log("[Macro] 安装停止键钩子失败（F10 将无法停止循环宏）", ModBase.LogLevel.Debug);
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Macro] 安装停止键钩子异常", ModBase.LogLevel.Developer);
        }
    }

    private static void UninstallStopKeyHook()
    {
        try
        {
            if (_stopKeyHook != IntPtr.Zero) UnhookWindowsHookEx(_stopKeyHook);
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Macro] 卸载停止键钩子异常", ModBase.LogLevel.Developer);
        }
        finally
        {
            _stopKeyHook = IntPtr.Zero;
            _stopKeyProc = null;
        }
    }

    private static IntPtr StopKeyProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                var msg = wParam.ToInt32();
                if (msg is 0x0100 or 0x0104)
                {
                    var data = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
                    if ((int)data.VkCode == ModMacroRecorder.StopKey)
                    {
                        Stop();
                        return 1; // 吞掉 F10，别让它也传给游戏
                    }
                }
            }
            catch (Exception ex)
            {
                ModBase.Log(ex, "[Macro] 停止键钩子异常", ModBase.LogLevel.Developer);
            }
        }

        return CallNextHookEx(_stopKeyHook, nCode, wParam, lParam);
    }

    private static async Task ExecuteStepAsync(MacroStep step)
    {
        switch (step.Kind)
        {
            case MacroStepKind.Key:
                await ModGameMacro.TapKeyAsync((ushort)step.Vk).ConfigureAwait(false);
                break;

            case MacroStepKind.Combo:
                await ModGameMacro.TapComboAsync(
                    step.Modifiers.Select(m => (ushort)m).ToArray(),
                    (ushort)step.Vk).ConfigureAwait(false);
                break;

            case MacroStepKind.KeyHold:
                await ModGameMacro.HoldKeyAsync((ushort)step.Vk, step.HoldMs).ConfigureAwait(false);
                break;

            case MacroStepKind.ComboHold:
                await ModGameMacro.HoldComboAsync(
                    step.Modifiers.Select(m => (ushort)m).ToArray(),
                    (ushort)step.Vk, step.HoldMs).ConfigureAwait(false);
                break;

            case MacroStepKind.MouseClick:
                await ModGameMacro.ClickMouseAsync(step.Button switch
                {
                    1 => ModGameMacro.MouseButton.Right,
                    2 => ModGameMacro.MouseButton.Middle,
                    _ => ModGameMacro.MouseButton.Left
                }).ConfigureAwait(false);
                break;

            case MacroStepKind.MouseHold:
                await ModGameMacro.HoldMouseAsync(step.Button switch
                {
                    1 => ModGameMacro.MouseButton.Right,
                    2 => ModGameMacro.MouseButton.Middle,
                    _ => ModGameMacro.MouseButton.Left
                }, step.HoldMs).ConfigureAwait(false);
                break;

            case MacroStepKind.MouseMove:
                // 多步平滑：把总位移拆成若干小步，避免游戏视角瞬间跳变
                await ModGameMacro.MoveMouseAsync(step.Dx, step.Dy,
                    steps: Math.Clamp((int)(Math.Abs(step.Dx) + Math.Abs(step.Dy)) / 12, 1, 24))
                    .ConfigureAwait(false);
                break;

            case MacroStepKind.Wheel:
                ModGameMacro.ScrollWheel(step.Notches);
                break;

            case MacroStepKind.Delay:
                await Task.Delay(Math.Clamp(step.DelayMs, 1, 60000)).ConfigureAwait(false);
                break;

            case MacroStepKind.Text:
                await ModGameMacro.TypeTextAsync(step.Text).ConfigureAwait(false);
                break;
        }
    }
}
