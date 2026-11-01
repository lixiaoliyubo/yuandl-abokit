// 【模块】Yuandl.Platform/Interop/GlobalMouseHook.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Yuandl.Platform.Interop;

/// <summary>
/// 低层全局鼠标钩子捕获到的事件类型。
/// </summary>
internal enum GlobalMouseButton
{
    /// <summary>
    /// 本工程不关心（中键双击 / X 键双击等）。
    /// </summary>
    None,

    /// <summary>
    /// 鼠标移动（无按键变化）。
    /// </summary>
    Move,

    /// <summary>
    /// 左键按下。
    /// </summary>
    LeftDown,

    /// <summary>
    /// 左键抬起。
    /// </summary>
    LeftUp,

    /// <summary>
    /// 左键双击。
    /// </summary>
    LeftDouble,

    /// <summary>
    /// 右键按下。
    /// </summary>
    RightDown,

    /// <summary>
    /// 右键抬起。
    /// </summary>
    RightUp,

    /// <summary>
    /// 中键按下。
    /// </summary>
    MiddleDown,

    /// <summary>
    /// 中键抬起。
    /// </summary>
    MiddleUp,

    /// <summary>
    /// 垂直滚轮。
    /// </summary>
    Wheel,

    /// <summary>
    /// 水平滚轮。
    /// </summary>
    HWheel,
}

/// <summary>
/// <see cref="GlobalMouseHook.MouseEvent"/> 的负载。
/// </summary>
internal sealed class GlobalMouseHookEventArgs : EventArgs
{
    /// <summary>
    /// 事件类型。
    /// </summary>
    public GlobalMouseButton Button { get; init; }

    /// <summary>
    /// 光标位置（**物理**屏幕像素）。
    /// </summary>
    public POINT Position { get; init; }

    /// <summary>
    /// 滚轮增量（仅 <see cref="GlobalMouseButton.Wheel"/> / <see cref="GlobalMouseButton.HWheel"/> 有效）。
    /// </summary>
    public int WheelDelta { get; init; }
}

/// <summary>
/// <c>WH_MOUSE_LL</c> 全局低层鼠标钩子。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么需要</b>：屏幕取色时用户操作的是**别的窗口**，宿主窗口收不到任何鼠标消息。
/// 全局钩子是在系统把鼠标消息投递到目标窗口之前被调用的，因此既能看到位置/按键/滚轮，
/// 又不必去 Hook 别人的进程（<c>WH_MOUSE_LL</c> 是就地回调，不需要注入 DLL）。
/// </para>
/// <para>
/// 🔴 <b>回调在安装钩子的线程上执行，且系统会**等待**它返回</b>。整个系统的鼠标输入
/// 都被这个回调阻塞，所以它里面**只能做微秒级的事**（读一个结构、取一个像素）。
/// 布局、绘制、跨进程调用一律丢给 <see cref="System.Windows.Threading.Dispatcher"/> 异步处理，
/// 回调里只保留最小工作。
/// </para>
/// <para>
/// <b>线程</b>：本类在 UI 线程创建并 <see cref="Start"/>，因此事件也在 UI 线程触发
/// （UI 线程本来就在泵消息，满足低层钩子的前提）。
/// </para>
/// </remarks>
internal sealed class GlobalMouseHook : IDisposable
{
    /// <summary>
    /// <c>WH_MOUSE_LL</c>
    /// </summary>
    private const int WhMouseLl = 14;

    private const int WmMouseMove = 0x0200;
    private const int WmLButtonDown = 0x0201;
    private const int WmLButtonUp = 0x0202;
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonDown = 0x0204;
    private const int WmRButtonUp = 0x0205;
    private const int WmMButtonDown = 0x0207;
    private const int WmMButtonUp = 0x0208;
    private const int WmMouseWheel = 0x020A;
    private const int WmMouseHWheel = 0x020E;

    /// <summary>
    /// 🔴 委托实例必须由本字段持有：系统只保存函数指针，被 GC 回收后再回调即崩溃。
    /// </summary>
    private readonly LowLevelMouseProc _proc;

    /// <summary>
    /// 钩子句柄；<see cref="IntPtr.Zero"/> 表示未安装。
    /// </summary>
    private IntPtr _handle;

    /// <summary>
    /// 创建实例但不安装钩子，需再调用 <see cref="Start"/>。
    /// </summary>
    public GlobalMouseHook() => _proc = HookProc;

    /// <summary>
    /// 钩子是否已安装。
    /// </summary>
    public bool IsActive => _handle != IntPtr.Zero;

    /// <summary>
    /// 鼠标事件（在安装线程即 UI 线程上触发）。
    /// </summary>
    public event EventHandler<GlobalMouseHookEventArgs>? MouseEvent;

    /// <summary>
    /// 安装钩子；已安装时是空操作。失败抛 <see cref="Win32Exception"/>。
    /// </summary>
    public void Start()
    {
        if (_handle != IntPtr.Zero)
        {
            return;
        }

        // WH_MOUSE_LL 不需要模块句柄（该参数对低层钩子无意义），传 null 更诚实
        _handle = NativeMethods.SetWindowsHookEx(WhMouseLl, _proc, IntPtr.Zero, 0);

        if (_handle == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "安装全局鼠标钩子失败");
        }
    }

    /// <summary>
    /// 卸载钩子；未安装时是空操作。
    /// </summary>
    public void Stop()
    {
        if (_handle == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.UnhookWindowsHookEx(_handle);
        _handle = IntPtr.Zero;
    }

    /// <summary>
    /// 低层鼠标钩子回调：把 WndProc 消息码翻译成事件类型并派发。
    /// </summary>
    /// <param name="nCode">钩子码；小于 0 时应直接放行给下一个钩子。</param>
    /// <param name="wParam">鼠标消息码（<c>WM_MOUSE*</c>）。</param>
    /// <param name="lParam">指向 <see cref="MSLLHOOKSTRUCT"/> 的指针。</param>
    /// <returns>始终为 <c>CallNextHookEx</c> 的返回值，不吞事件。</returns>
    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            GlobalMouseButton button = wParam.ToInt32() switch
            {
                WmMouseMove => GlobalMouseButton.Move,
                WmLButtonDown => GlobalMouseButton.LeftDown,
                WmLButtonUp => GlobalMouseButton.LeftUp,
                WmLButtonDblClk => GlobalMouseButton.LeftDouble,
                WmRButtonDown => GlobalMouseButton.RightDown,
                WmRButtonUp => GlobalMouseButton.RightUp,
                WmMButtonDown => GlobalMouseButton.MiddleDown,
                WmMButtonUp => GlobalMouseButton.MiddleUp,
                WmMouseWheel => GlobalMouseButton.Wheel,
                WmMouseHWheel => GlobalMouseButton.HWheel,
                _ => GlobalMouseButton.None,
            };

            if (button != GlobalMouseButton.None)
            {
                MSLLHOOKSTRUCT data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);

                // 滚轮增量在 mouseData 的高 16 位，且是**有符号**的：
                // (int)mouseData >> 16 恰好给出正确的负值（向上滚 = 正）。
                int delta = (int)(data.mouseData >> 16);

                GlobalMouseHookEventArgs args = new()
                {
                    Button = button,
                    Position = data.pt,
                    WheelDelta = button is GlobalMouseButton.Wheel or GlobalMouseButton.HWheel ? delta : 0,
                };

                try
                {
                    MouseEvent?.Invoke(this, args);
                }
                catch (Exception ex)
                {
                    // 回调里抛异常会穿透到系统消息循环，必须就地兜住；
                    // 取色本身是"尽力而为"的辅助功能，不能因为一次异常把鼠标卡死。
                    AppLog.Info($"[取色] 鼠标事件处理异常：{ex}");
                }
            }
        }

        // 永远放行，不吞事件
        return NativeMethods.CallNextHookEx(_handle, nCode, wParam, lParam);
    }

    /// <summary>
    /// 释放钩子（等价于 <see cref="Stop"/>，重复调用安全）。
    /// </summary>
    public void Dispose() => Stop();
}
