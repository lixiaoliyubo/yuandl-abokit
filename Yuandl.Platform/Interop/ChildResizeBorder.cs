using System.Runtime.InteropServices;
using System.Windows;

namespace Yuandl.Platform.Interop;

/// <summary>
/// 把「窗口边缘缩放」的命中测试交还给顶层窗口。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么需要它。</b>主窗口客户区整块交给 WebView2（一个子 HWND）。光标落在子窗口上时
/// <c>WM_NCHITTEST</c> 由子窗口应答，顶层 <c>WindowChrome.ResizeBorderThickness</c>
/// 永远收不到这条消息 —— 表现就是「拖窗口四边改不了大小」。
/// </para>
/// <para>
/// <b>做法。</b>给子窗口挂一层窗口过程：在距客户区边缘 <c>borderDip</c> 以内返回
/// <c>HTTRANSPARENT</c>，命中测试会继续下探到父窗口（WPF + WindowChrome），
/// 由它返回 <c>HTLEFT</c> / <c>HTTOP</c> 等缩放码；其余像素原样回传原始窗口过程，
/// 子窗口（WebView2）自身行为完全不受影响。
/// </para>
/// <para>
/// 🔴 相比「在窗口四周留一圈 WPF 像素当热区」的做法，这样前端可以真正贴满客户区，
/// 不会出现一圈色带。
/// </para>
/// <para>
/// 🔴 窗口过程是**非托管回调**，内部绝不能抛异常（异常穿过托管/非托管边界会直接崩进程），
/// 因此所有分支都做了兜底，失败时退回原始窗口过程。
/// </para>
/// </remarks>
internal sealed class ChildResizeBorder : IDisposable
{
    /// <summary>
    /// <c>WM_NCHITTEST</c>。
    /// </summary>
    private const int WmNcHitTest = 0x0084;

    /// <summary>
    /// <c>HTTRANSPARENT</c>：让命中测试继续找下面的窗口（即父窗口）。
    /// </summary>
    private const int HtTransparent = -1;

    /// <summary>
    /// <c>GWLP_WNDPROC</c>。
    /// </summary>
    private const int GwlWndProcIndex = -4;

    private readonly Window _window;

    private readonly IntPtr _child;

    private readonly int _borderDip;

    /// <summary>
    /// 子类化委托实例 —— 必须长期持有，否则 GC 回收后系统回调即崩溃。
    /// </summary>
    private readonly WindowProc _hook;

    private IntPtr _original;

    private bool _disposed;

    /// <summary>
    /// 代理所附着的子窗口句柄（用于宿主侧检测「子窗口是否被重建」）。
    /// </summary>
    public IntPtr ChildHandle => _child;

    /// <summary>
    /// 代理是否仍有效（未 Dispose 且原始过程已记录）。
    /// </summary>
    public bool IsValid => !_disposed && _original != IntPtr.Zero;

    private ChildResizeBorder(Window window, IntPtr child, int borderDip)
    {
        _window = window;
        _child = child;
        _borderDip = borderDip;
        _hook = OnChildMessage;
    }

    /// <summary>
    /// 给指定子窗口安装「边缘缩放」代理。
    /// </summary>
    /// <param name="window">顶层窗口（提供客户区尺寸与屏幕坐标换算）。</param>
    /// <param name="child">要子类化的子窗口句柄（本工程即 WebView2 的宿主 HWND）。</param>
    /// <param name="borderDip">边缘判定宽度（DIP），应与 <c>WindowChrome.ResizeBorderThickness</c> 一致。</param>
    /// <returns>安装成功返回实例（用完必须 <see cref="Dispose"/>），失败返回 <see langword="null"/>。</returns>
    public static ChildResizeBorder? Attach(Window window, IntPtr child, int borderDip = 6)
    {
        try
        {
            if (child == IntPtr.Zero)
            {
                return null;
            }

            ChildResizeBorder border = new(window, child, borderDip);

            // 🔴 必须在**创建实例委托之后**再换过程：句柄一换，后续消息就走实例方法，
            //    它能访问 _original。当前在线程即 UI 线程，两次调用之间不会有消息派发。
            IntPtr original = NativeMethods.SetWindowLongPtr(
                child,
                GwlWndProcIndex,
                Marshal.GetFunctionPointerForDelegate(border._hook));

            if (original == IntPtr.Zero)
            {
                AppLog.Warn(
                    $"[窗口] 子窗口过程子类化失败（Win32 错误 {Marshal.GetLastWin32Error()}），边缘缩放未启用");
                return null;
            }

            border._original = original;
            return border;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[窗口] 安装边缘缩放代理失败（已忽略）：{ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 子窗口的窗口过程。
    /// </summary>
    /// <param name="hWnd">子窗口句柄。</param>
    /// <param name="msg">消息号。</param>
    /// <param name="wParam">消息参数。</param>
    /// <param name="lParam">消息参数（<c>WM_NCHITTEST</c> 时是屏幕坐标）。</param>
    /// <returns>处理结果；未处理的消息一律转交原始窗口过程。</returns>
    private IntPtr OnChildMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (msg == WmNcHitTest && !_disposed && IsNearClientEdge(lParam))
            {
                return (IntPtr)HtTransparent;
            }
        }
        catch
        {
            // 🔴 窗口过程里绝不能抛：命中测试失败就按原样处理
        }

        return NativeMethods.CallWindowProc(_original, hWnd, msg, wParam, lParam);
    }

    /// <summary>
    /// 判断屏幕坐标点是否落在窗口客户区的边缘带内。
    /// </summary>
    /// <param name="lParam"><c>WM_NCHITTEST</c> 的 <c>lParam</c>（低 16 位 x、高 16 位 y，均为屏幕物理像素）。</param>
    /// <returns>在边缘带内返回 <see langword="true"/>。</returns>
    private bool IsNearClientEdge(IntPtr lParam)
    {
        // 最大化时四边都贴着屏幕边，不需要（也不应该）再抢命中测试
        if (_window.WindowState != WindowState.Normal)
        {
            return false;
        }

        double width = _window.ActualWidth;
        double height = _window.ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return false;
        }

        long value = lParam.ToInt64();
        int screenX = (short)(value & 0xFFFF);
        int screenY = (short)((value >> 16) & 0xFFFF);

        // PointFromScreen：屏幕物理像素 → 窗口客户区 DIP（自动处理 DPI 与多屏负坐标）
        Point point = _window.PointFromScreen(new Point(screenX, screenY));

        return point.X < _borderDip
            || point.Y < _borderDip
            || point.X > width - _borderDip
            || point.Y > height - _borderDip;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            // 还原原始窗口过程，避免子窗口销毁后仍回调到已释放的对象
            NativeMethods.SetWindowLongPtr(_child, GwlWndProcIndex, _original);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[窗口] 还原子窗口过程失败（已忽略）：{ex.Message}");
        }
    }
}
