// 【模块】Yuandl.Platform/Interop/GlobalKeyboardHook.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Yuandl.Platform.Interop;

/// <summary>
/// <c>WH_KEYBOARD_LL</c> 全局低层键盘钩子。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么需要</b>：MouseKeyPage 录制期间用户操作的是**别的窗口**（主窗口已隐藏），
/// 宿主收不到任何键盘消息。全局钩子在系统把按键投递给目标窗口之前被调用，
/// 因此既能"看见"按键，又不用注入别的进程（<c>WH_KEYBOARD_LL</c> 是就地回调）。
/// </para>
/// <para>
/// 🔴 <b>回调在安装钩子的线程上执行，且系统会等待它返回</b>：整个系统的键盘输入
/// 都被这个回调阻塞，所以它里面**只能做微秒级的事**（读一个结构、比一下值）。
/// 写库、拼字符串、跨进程调用一律丢给调用方异步处理（见 <see cref="KeyEvent"/> 的消费端）。
/// </para>
/// <para>
/// <b>线程</b>：在 UI 线程创建并 <see cref="Start"/>，事件也在 UI 线程触发
/// （UI 线程本就在泵消息，满足低层钩子的前提）。
/// </para>
/// <para>
/// ⚠️ <b>不吞事件</b>：录制期间按键仍会照常传到目标窗口 ——
/// 回调从不置 <c>Handled</c>，永远 <c>CallNextHookEx</c> 放行。
/// </para>
/// </remarks>
internal sealed class GlobalKeyboardHook : IDisposable
{
    private const int WmKeydown = 0x0100;
    private const int WmKeyup = 0x0101;
    private const int WmSyskeydown = 0x0104;
    private const int WmSyskeyup = 0x0105;

    /// <summary>
    /// 🔴 委托实例必须由本字段持有：系统只保存函数指针，被 GC 回收后再回调即崩溃。
    /// </summary>
    private readonly LowLevelKeyboardProc _proc;

    /// <summary>
    /// 已安装钩子的句柄；<see cref="IntPtr.Zero"/> 表示未安装。
    /// </summary>
    private IntPtr _handle;

    /// <summary>
    /// 创建钩子对象（此时尚未安装，需另调 <see cref="Start"/>）。
    /// </summary>
    public GlobalKeyboardHook() => _proc = HookProc;

    /// <summary>
    /// 钩子是否已安装。
    /// </summary>
    /// <value>已安装返回 <c>true</c>；未安装或已 <see cref="Stop"/> 返回 <c>false</c>。</value>
    public bool IsActive => _handle != IntPtr.Zero;

    /// <summary>
    /// 键盘事件（在安装线程即 UI 线程上触发）。
    /// </summary>
    /// <remarks>
    /// 参数：虚拟键码、是否为按下、是否按下了扩展位（用于区分左右 Ctrl/Alt 等）。
    /// </remarks>
    public event Action<uint, bool, bool>? KeyEvent;

    /// <summary>
    /// 安装钩子；已安装时是空操作。失败抛 <see cref="Win32Exception"/>。
    /// </summary>
    public void Start()
    {
        if (_handle != IntPtr.Zero)
        {
            return;
        }

        _handle = NativeMethods.SetWindowsHookExKeyboard(NativeMethods.WhKeyboardLl, _proc, IntPtr.Zero, 0);

        if (_handle == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "安装全局键盘钩子失败");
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
    /// 钩子回调：解析按键消息并触发 <see cref="KeyEvent"/>，随后无条件放行。
    /// </summary>
    /// <param name="nCode">钩子码；小于 0 表示必须直接转交下一钩子。</param>
    /// <param name="wParam">消息类型（按下 / 抬起，含 Sys 变体）。</param>
    /// <param name="lParam">指向 <c>KBDLLHOOKSTRUCT</c> 的指针。</param>
    /// <returns><c>CallNextHookEx</c> 的返回值（系统要求原样返回）。</returns>
    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int message = wParam.ToInt32();
            bool isDown = message is WmKeydown or WmSyskeydown;
            bool isUp = message is WmKeyup or WmSyskeyup;

            if (isDown || isUp)
            {
                KBDLLHOOKSTRUCT data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                // 0x01 = 扩展键位标志（LLKHF_EXTENDED）
                bool extended = (data.flags & 0x01) != 0;

                try
                {
                    KeyEvent?.Invoke(data.vkCode, isDown, extended);
                }
                catch (Exception ex)
                {
                    // 回调里抛异常会穿透到系统消息循环，必须就地兜住
                    AppLog.Info($"[键鼠录制] 键盘事件处理异常：{ex}");
                }
            }
        }

        // 永远放行，不吞按键
        return NativeMethods.CallNextHookEx(_handle, nCode, wParam, lParam);
    }

    /// <summary>
    /// 释放资源：等同 <see cref="Stop"/>（未安装时是空操作）。
    /// </summary>
    public void Dispose() => Stop();
}
