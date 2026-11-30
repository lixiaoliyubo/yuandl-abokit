// 【模块】src/Yuandl.Services.Desktop/MouseKey/MouseKeySession.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.Text;
using System.Windows.Threading;
using Yuandl.Platform.Interop;

namespace Yuandl.Services.Desktop.MouseKey;

/// <summary>
/// 键鼠录制 / 回放会话 —— MouseKeyPage 的宿主侧内核。
/// </summary>
/// <remarks>
/// <para>
/// <b>职责划分</b>（按本工程的宿主边界判据）：钩子安装、事件捕获、<c>SendInput</c> 回放
/// 是系统边界能力 → 宿主；脚本列表的增删改查、UI 状态 → 前端。
/// </para>
/// <para>
/// 🔴 <b>线程</b>：钩子必须在 UI 线程安装（低层钩子要求安装线程泵消息），
/// 事件回调也在 UI 线程。回放则放在**后台线程**跑 —— 脚本里含
/// <c>Thread.Sleep</c> 式节流，放 UI 线程会把界面连同钩子一起卡住。
/// </para>
/// <para>
/// 🔴 <b>录制期间的回调只做"攒字符串"</b>：系统会等待钩子回调返回。
/// 这里只把行 append 进 <see cref="StringBuilder"/>，不写库、不碰 UI。
/// </para>
/// </remarks>
internal sealed class MouseKeySession
{
    /// <summary>
    /// 回放时每条动作之间的间隔（毫秒，硬编码节流）。
    /// </summary>
    private const int StepDelayMs = 200;

    /// <summary>
    /// 键盘按下与抬起之间的间隔（毫秒，硬编码）。
    /// </summary>
    private const int KeyHoldMs = 100;

    private readonly Dispatcher _dispatcher;
    private readonly IBridgeEventPublisher _eventHub;
    private readonly GlobalMouseHook _mouseHook = new();
    private readonly GlobalKeyboardHook _keyboardHook = new();

    /// <summary>
    /// 录制累积的脚本（只在 UI 线程访问）。
    /// </summary>
    private readonly StringBuilder _script = new();

    private CancellationTokenSource? _playbackCts;

    public MouseKeySession(Dispatcher dispatcher, IBridgeEventPublisher eventHub)
    {
        _dispatcher = dispatcher;
        _eventHub = eventHub;
    }

    /// <summary>
    /// 是否正在录制。
    /// </summary>
    public bool IsRecording { get; private set; }

    /// <summary>
    /// 是否正在回放。
    /// </summary>
    public bool IsPlaying { get; private set; }

    /// <summary>
    /// 录制开关：键盘 / 鼠标（由前端下发的选项决定）。
    /// </summary>
    public bool RecordKeyboard { get; private set; } = true;

    /// <summary>
    /// 是否录制鼠标事件（<c>false</c> 时不挂鼠标钩子，脚本里只有键盘行）。
    /// </summary>
    public bool RecordMouse { get; private set; } = true;

    /// <summary>
    /// 开始录制。
    /// </summary>
    /// <param name="recordKeyboard">是否录制键盘。</param>
    /// <param name="recordMouse">是否录制鼠标。</param>
    /// <returns>成功与否及说明。</returns>
    public (bool Ok, string? Problem) StartRecording(bool recordKeyboard, bool recordMouse)
    {
        if (IsRecording)
        {
            return (true, null);
        }

        RecordKeyboard = recordKeyboard;
        RecordMouse = recordMouse;

        _script.Clear();

        try
        {
            if (RecordMouse)
            {
                _mouseHook.MouseEvent += OnMouseEvent;
                _mouseHook.Start();
            }

            if (RecordKeyboard)
            {
                _keyboardHook.KeyEvent += OnKeyEvent;
                _keyboardHook.Start();
            }
        }
        catch (Exception ex)
        {
            // 半装成功要回滚，否则下一次开始会因"已挂事件"而重复记录
            StopRecording();
            AppLog.Info($"[键鼠录制] 安装钩子失败：{ex}");
            return (false, ex.Message);
        }

        IsRecording = true;
        return (true, null);
    }

    /// <summary>
    /// 停止录制并返回累积的脚本文本。
    /// </summary>
    /// <remarks>
    /// 幂等：未录制时返回空串。
    /// </remarks>
    /// <returns>本次录制累积的脚本文本（每行一条动作）；未录制或无事件时为空串。</returns>
    public string StopRecording()
    {
        if (_mouseHook.IsActive)
        {
            _mouseHook.MouseEvent -= OnMouseEvent;
            _mouseHook.Stop();
        }

        if (_keyboardHook.IsActive)
        {
            _keyboardHook.KeyEvent -= OnKeyEvent;
            _keyboardHook.Stop();
        }

        IsRecording = false;
        string result = _script.ToString();
        _script.Clear();
        return result;
    }

    /// <summary>
    /// 取本次回放的取消令牌（每次调用换一个新的 —— 上一次的取消不该污染下一次）。
    /// </summary>
    /// <remarks>
    /// 桥接层拿它去 <c>Task.Run</c>；<see cref="CancelPlayback"/> 只能取消**最新**那一次，
    /// 这对"同一时刻只允许一次回放"的界面约束是足够的。
    /// </remarks>
    public CancellationToken PlaybackToken
    {
        get
        {
            // 上一次已取消/已释放的令牌源不重用（旧令牌的 Cancel 会立刻命中新回放）
            CancellationTokenSource previous = _playbackCts ?? new CancellationTokenSource();
            if (_playbackCts is not null)
            {
                previous.Dispose();
            }

            _playbackCts = new CancellationTokenSource();
            return _playbackCts.Token;
        }
    }

    /// <summary>
    /// 取消正在进行的回放（幂等）。
    /// </summary>
    public void CancelPlayback()
    {
        try
        {
            _playbackCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 令牌源已随回放收尾被释放 —— 说明没有在跑的回放，正是想要的结果
        }
    }

    /// <summary>
    /// 回放脚本。
    /// </summary>
    /// <param name="script">脚本文本（逐行）。</param>
    /// <param name="count">循环次数（&lt;1 视为 1）。</param>
    /// <param name="startSeconds">开始前倒计时秒数。</param>
    /// <param name="token">取消令牌；取消视为正常收尾，不当作错误回推。</param>
    /// <remarks>
    /// 🔴 本方法**在后台线程上跑**（调用方负责 <c>Task.Run</c>）：
    /// 脚本节流是同步等待，放 UI 线程会冻结界面。进度经
    /// <see cref="IBridgeEventPublisher"/> 回推前端（<c>mousekey.progress</c> / <c>mousekey.done</c>）。
    /// </remarks>
    public async Task PlayAsync(string script, int count, int startSeconds, CancellationToken token)
    {
        IsPlaying = true;

        try
        {
            // 倒计时：逐秒回推进度，让前端能显示"剩余 N 秒"
            for (int remain = Math.Max(0, startSeconds); remain > 0; remain -= 1)
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                PushProgress(remain, 0);
                await Task.Delay(1000, token).ConfigureAwait(false);
            }

            string[] lines = script.Replace("\r\n", "\n").Split('\n');
            int loops = Math.Max(1, count);

            for (int loop = 0; loop < loops; loop += 1)
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                PushProgress(0, loop + 1);

                foreach (string line in lines)
                {
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    if (!MockScriptFormat.TryParseLine(line, out MockActionLine action))
                    {
                        continue;
                    }

                    Execute(action);

                    // 每条动作之间留节流
                    await Task.Delay(StepDelayMs, token).ConfigureAwait(false);
                }
            }

            PushDone(true, null);
        }
        catch (OperationCanceledException)
        {
            // 用户取消：不算错误
        }
        catch (Exception ex)
        {
            AppLog.Info($"[键鼠回放] 执行异常：{ex}");
            PushDone(false, ex.Message);
        }
        finally
        {
            // 🔴 收尾必须补抬修饰键：脚本可能停在"Ctrl 已按下"，否则用户键盘持续卡住
            InputSynthesizer.ReleaseModifiers();
            IsPlaying = false;
        }
    }

    /// <summary>
    /// 执行一条动作。
    /// </summary>
    /// <param name="action">已解析的一行脚本：类型（<c>Mouse</c>/<c>Keyboard</c>）、按键、坐标与滚轮增量。</param>
    private static void Execute(MockActionLine action)
    {
        if (action.Kind == "Mouse")
        {
            switch (action.Button.ToLowerInvariant())
            {
                case "left":
                case "right":
                case "middle":
                    InputSynthesizer.Mouse(action.Button, down: true, 0, action.X, action.Y);
                    Thread.Sleep(KeyHoldMs);
                    InputSynthesizer.Mouse(action.Button, down: false, 0, action.X, action.Y);
                    break;
                case "wheel":
                    InputSynthesizer.Mouse("wheel", down: true, action.Delta, action.X, action.Y);
                    break;
                default:
                    break;
            }

            return;
        }

        if (action.Kind == "Keyboard")
        {
            InputSynthesizer.Keyboard(action.Keys, down: true);
            Thread.Sleep(KeyHoldMs);
            InputSynthesizer.Keyboard(action.Keys, down: false);
        }
    }

    /// <summary>
    /// 鼠标事件 → 脚本行。忽略 <c>Move</c>（不录轨迹）。
    /// </summary>
    /// <param name="sender">事件源（鼠标钩子服务，未使用）。</param>
    /// <param name="e">鼠标事件参数：按键类型、屏幕坐标与滚轮增量。</param>
    private void OnMouseEvent(object? sender, GlobalMouseHookEventArgs e)
    {
        if (!IsRecording || !RecordMouse)
        {
            return;
        }

        string? button = e.Button switch
        {
            GlobalMouseButton.LeftDown => "Left",
            GlobalMouseButton.LeftUp => "Left",
            GlobalMouseButton.RightDown => "Right",
            GlobalMouseButton.RightUp => "Right",
            GlobalMouseButton.MiddleDown => "Middle",
            GlobalMouseButton.MiddleUp => "Middle",
            GlobalMouseButton.Wheel => "Wheel",
            _ => null,
        };

        if (button is null)
        {
            return;
        }

        // 只录"按下"：抬起与按下是同一坐标，录两条会让回放点两次
        bool isDown = e.Button is GlobalMouseButton.LeftDown or GlobalMouseButton.RightDown or GlobalMouseButton.MiddleDown;
        if (button != "Wheel" && !isDown)
        {
            return;
        }

        int delta = button == "Wheel" ? e.WheelDelta : 0;
        _script.Append($"Mouse,{button},{delta},{e.Position.X},{e.Position.Y}\n");
    }

    /// <summary>
    /// 键盘事件 → 脚本行。
    /// </summary>
    /// <param name="virtualKey">Win32 虚拟键码（左右 Ctrl/Alt/Shift 会归一为同一键）。</param>
    /// <param name="isDown"><c>true</c> = 按下，<c>false</c> = 抬起；只记录按下，抬起直接忽略。</param>
    /// <param name="extended">是否为扩展键（本方法不使用）。</param>
    private void OnKeyEvent(uint virtualKey, bool isDown, bool extended)
    {
        if (!IsRecording || !RecordKeyboard || !isDown)
        {
            return;
        }

        ushort vk = (ushort)virtualKey;

        // 左右 Ctrl/Alt/Shift 归一：按枚举名记录，不区分左右
        vk = vk switch
        {
            0xA0 or 0xA1 => 0x10,
            0xA2 or 0xA3 => 0x11,
            0xA4 or 0xA5 => 0x12,
            _ => vk,
        };

        _script.Append($"Keyboard,{MockScriptFormat.KeyNameOf(vk)}\n");
    }

    /// <summary>
    /// 回推进度（从后台线程切回 UI 线程再发事件）。
    /// </summary>
    /// <param name="remainSeconds">倒计时剩余秒数，仅在倒计时阶段有意义（其余时段为 0）。</param>
    /// <param name="loop">当前已进入的循环轮次，从 1 开始。</param>
    private void PushProgress(int remainSeconds, int loop) =>
        _dispatcher.InvokeAsync(() =>
            _eventHub.Publish("mousekey.progress", new { remainSeconds, loop }));

    /// <summary>
    /// 回推结束。
    /// </summary>
    /// <param name="ok"><c>true</c> = 正常跑完；<c>false</c> = 异常中断。</param>
    /// <param name="message">失败原因（异常原文）；成功时为 <see langword="null"/>。</param>
    private void PushDone(bool ok, string? message) =>
        _dispatcher.InvokeAsync(() =>
            _eventHub.Publish("mousekey.done", new { ok, message }));

    /// <summary>
    /// 页面卸载 / 应用退出时的兜底清理。
    /// </summary>
    public void Dispose()
    {
        CancelPlayback();
        StopRecording();
        _mouseHook.Dispose();
        _keyboardHook.Dispose();

        _playbackCts?.Dispose();
        _playbackCts = null;
    }
}
