// 【模块】Yuandl.Platform/Interop/WindowEdgeResizeController.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Yuandl.Platform.Interop;

/// <summary>
/// 无边框窗口的「边缘缩放」控制器 —— 客户区被 WebView2（子 HWND 链）占满时，
/// 顶层 <c>WindowChrome.ResizeBorderThickness</c> 收不到命中测试，由本控制器接管边缘缩放。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么不用"子类化子窗口窗口过程"的旧方案。</b>
/// 旧方案（<c>SetWindowLongPtr(GWLP_WNDPROC) + WM_NCHITTEST 返回 HTTRANSPARENT</c>）
/// 依赖子窗口与本进程同进程。Evergreen 156 起命中测试由
/// <c>Chrome_RenderWidgetHostHWND</c> 等**浏览器进程**创建的窗口应答，
/// 跨进程根本换不了窗口过程（2026-11-01 实测：挂钩只有最外层
/// <c>Chrome_WidgetWin_0</c> 生效，边缘命中仍被更深层截胡）—— 方案整体失效。
/// </para>
/// <para>
/// <b>做法。</b>低频轮询光标位置（60Hz，仅读坐标，开销可忽略）：
/// 光标进入窗口边缘带（与 <c>WindowChrome.ResizeBorderThickness</c> 同宽）时
/// 摆出对应缩放光标；此刻按下左键，就复用与标题栏拖拽相同的机制 ——
/// <c>ReleaseCapture + WM_NCLBUTTONDOWN(HT*)</c> 让系统进入标准的缩放模态循环。
/// </para>
/// <para>
/// 🔴 不向页面注入任何 DOM / 不拦截页面消息：页面（含右缘滚动条）交互不受影响，
///    仅窗口最外 6px 被缩放语义接管（与原生应用的边框行为一致）。
/// </para>
/// <para>
/// 🔴 窗口最大化 / 非正常状态不接管（四边贴屏，无需缩放）。
/// </para>
/// <para>
/// 🔴 <b>必须同时满足「光标在窗口矩形内」+「本窗是活动窗口」两个前提</b>（2026-11-01 修复）。
/// 本控制器按屏幕坐标全局轮询，原先只看"是否离窗口边 6px"，于是：
/// ① 点在窗口左右外侧（<c>p.X</c> 为负或大于宽度）也会被当成左/右边缘命；
/// ② 别的程序在前台时同样会触发 —— 两者叠加的结果是把 <c>WM_NCLBUTTONDOWN</c>
/// 发给一个不在前台的窗口，系统按"点了非客户区"处理，把本窗激活并提到最前。
/// 用户侧的表现就是「点别的应用，我的应用反而置顶；再点我的应用就沉到后面」。
/// </para>
/// </remarks>
internal sealed class WindowEdgeResizeController : IDisposable
{
    /// <summary>
    /// 缩放命中码（Win32 <c>HT*</c> 常量，与 <c>WM_NCLBUTTONDOWN</c> 配对）。
    /// </summary>
    private const int HtLeft = 10;
    private const int HtRight = 11;
    private const int HtTop = 12;
    private const int HtTopLeft = 13;
    private const int HtTopRight = 14;
    private const int HtBottom = 15;
    private const int HtBottomLeft = 16;
    private const int HtBottomRight = 17;

    /// <summary>
    /// 系统缩放光标的资源常量（<c>LoadCursor(null, IDC_*)</c>）。
    /// </summary>
    private const int IdcSizeNwse = 32642;
    private const int IdcSizeNesw = 32643;
    private const int IdcSizeWe = 32644;
    private const int IdcSizeNs = 32645;

    /// <summary>
    /// <c>WM_SETCURSOR</c> 相关：本控制器直接 <c>SetCursor</c>，无需消息配合。
    /// 轮询频率 60Hz，光标在边缘带内时由本类持续覆盖 Chromium 侧的箭头。
    /// </summary>
    private const int PollIntervalMs = 16;

    /// <summary>
    /// 受控的无边框窗口。
    /// </summary>
    private readonly Window _window;

    /// <summary>
    /// 边缘判定宽度（DIP），与 <c>WindowChrome.ResizeBorderThickness</c> 同值。
    /// </summary>
    private readonly int _borderDip;

    /// <summary>
    /// 轮询定时器（<see cref="PollIntervalMs"/> 毫秒一跳）。
    /// </summary>
    private readonly DispatcherTimer _timer;

    /// <summary>
    /// 光标已在边缘带内时为 true；离开时恢复默认并复位，避免每 tick 重复 SetCursor。
    /// </summary>
    private bool _cursorActive;

    /// <summary>
    /// 上一 tick 左键是否按下（用于检测"刚按下"的下降沿，避免模态循环重入）。
    /// </summary>
    private bool _leftButtonDown;

    /// <summary>
    /// 正处于系统缩放模态循环中（<see cref="NativeMethods.SendMessage"/> 阻塞期间
    /// 轮询仍会触发，必须短路，否则重入）。
    /// </summary>
    private bool _inModalResize;

    /// <summary>
    /// 窗口句柄（首次 <see cref="Start"/> 时缓存，为 0 表示句柄尚未就绪）。
    /// </summary>
    private IntPtr _windowHandle;

    /// <summary>
    /// 创建控制器（须在窗口句柄就绪后调用 <see cref="Start"/>）。
    /// </summary>
    /// <param name="window">无边框主窗口。</param>
    /// <param name="borderDip">边缘判定宽度（DIP），应与 <c>WindowChrome.ResizeBorderThickness</c> 一致。</param>
    public WindowEdgeResizeController(Window window, int borderDip = 6)
    {
        _window = window;
        _borderDip = borderDip;
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(PollIntervalMs),
        };
        _timer.Tick += (_, _) => Poll();
    }

    /// <summary>
    /// 开始轮询（幂等）。
    /// </summary>
    public void Start()
    {
        if (_windowHandle == IntPtr.Zero)
        {
            _windowHandle = new WindowInteropHelper(_window).Handle;
        }

        if (_windowHandle == IntPtr.Zero || _timer.IsEnabled)
        {
            return;
        }

        _timer.Start();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _timer.Stop();
        RestoreCursor();
    }

    /// <summary>
    /// 单次轮询：判断光标是否在边缘带内，并处理"带内按下 → 进入系统缩放"。
    /// </summary>
    private void Poll()
    {
        try
        {
            // 🔴 只有「本窗是活动窗口且可见」时才允许改光标 / 起缩放。
            //    本控制器是按屏幕坐标全局轮询的（16ms 一次），不判断活动态的话，
            //    用户在**别的程序**上点击、只要落点恰好在本窗边缘带内，就会把
            //    WM_NCLBUTTONDOWN 发给本窗 → 系统按"点了非客户区"处理，把本窗
            //    激活并提到最前（表现为"点别的应用，我的应用反而置顶"），
            //    缩放模态循环结束后焦点回到原窗口，又表现为"再点我的应用就沉到后面"。
            if (_inModalResize
                || _window.WindowState != WindowState.Normal
                || !_window.IsVisible
                || !_window.IsActive
                || _windowHandle == IntPtr.Zero
                || !NativeMethods.GetCursorPos(out POINT cursor))
            {
                // 失活/隐藏时把可能残留的缩放光标复位，避免光标停在别的程序上不还原
                RestoreCursor();
                return;
            }

            if (!NativeMethods.GetWindowRect(_windowHandle, out RECT rect))
            {
                return;
            }

            int hit = HitTestEdge(cursor.X, cursor.Y, rect);
            bool pressed = NativeMethods.GetAsyncKeyState(NativeMethods.VkLButton) < 0;

            if (hit != 0)
            {
                SetResizeCursor(hit);

                // 下降沿（上一 tick 未按下、本 tick 按下）才触发，避免模态循环重入
                if (pressed && !_leftButtonDown)
                {
                    BeginResize(hit);
                }
            }
            else if (_cursorActive)
            {
                RestoreCursor();
            }

            _leftButtonDown = pressed;
        }
        catch
        {
            // 轮询属于纯增强，任何异常都静默跳过本轮
        }
    }

    /// <summary>
    /// 计算光标落在哪条缩放边缘；不在边缘带内返回 0。
    /// </summary>
    /// <param name="x">光标屏幕物理像素 X。</param>
    /// <param name="y">光标屏幕物理像素 Y。</param>
    /// <param name="rect">窗口屏幕物理像素矩形。</param>
    /// <returns><c>HT*</c> 缩放码；不在带内返回 0。</returns>
    private int HitTestEdge(int x, int y, RECT rect)
    {
        _ = rect; // 保留参数便于日志排查；坐标换算由 PointFromScreen 完成

        // 把光标屏幕坐标换算为窗口 DIP 坐标（PointFromScreen 已处理 DPI 与多屏负坐标），
        // 阈值直接用 borderDip，与 WindowChrome 完全一致。
        Point p = _window.PointFromScreen(new Point(x, y));
        double width = _window.ActualWidth;
        double height = _window.ActualHeight;
        double b = _borderDip;

        if (width <= 0 || height <= 0)
        {
            return 0;
        }

        // 🔴 必须先判定「光标落在窗口矩形内」：下面的 p.X < b 对**负值**同样成立 ——
        //    原来只要点在窗口左右外侧（y 又恰好落在窗口竖直范围内），就会被判成
        //    HtLeft / HtRight，于是在别的窗口上点击也可能触发本窗缩放。
        if (p.X < 0 || p.Y < 0 || p.X > width || p.Y > height)
        {
            return 0;
        }

        bool nearLeft = p.X < b;
        bool nearRight = p.X > width - b;
        bool nearTop = p.Y < b;
        bool nearBottom = p.Y > height - b;

        if (!nearLeft && !nearRight && !nearTop && !nearBottom)
        {
            return 0;
        }

        return (nearLeft, nearRight, nearTop, nearBottom) switch
        {
            (true, false, true, false) => HtTopLeft,
            (false, true, true, false) => HtTopRight,
            (true, false, false, true) => HtBottomLeft,
            (false, true, false, true) => HtBottomRight,
            (true, false, false, false) => HtLeft,
            (false, true, false, false) => HtRight,
            (false, false, true, false) => HtTop,
            (false, false, false, true) => HtBottom,
            _ => 0,
        };
    }

    /// <summary>
    /// 进入系统缩放模态循环（与标题栏拖拽同一机制）。
    /// </summary>
    /// <param name="hit"><c>HT*</c> 缩放码。</param>
    private void BeginResize(int hit)
    {
        try
        {
            _inModalResize = true;
            RestoreCursor();

            // 必须先释放 WPF/WebView2 的鼠标捕获，系统缩放循环才能接管
            NativeMethods.ReleaseCapture();
            _ = NativeMethods.SendMessage(_windowHandle, NativeMethods.WmNcLButtonDown, (IntPtr)hit, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[窗口] 边缘缩放启动失败（已忽略）：{ex.Message}");
        }
        finally
        {
            _inModalResize = false;
            _leftButtonDown = true;
        }
    }

    /// <summary>
    /// 按缩放方向摆出对应的系统光标。
    /// </summary>
    /// <param name="hit"><c>HT*</c> 缩放码（由 <see cref="HitTestEdge"/> 给出）。</param>
    private void SetResizeCursor(int hit)
    {
        int idcCursor = hit switch
        {
            HtLeft or HtRight => IdcSizeWe,
            HtTop or HtBottom => IdcSizeNs,
            HtTopLeft or HtBottomRight => IdcSizeNwse,
            _ => IdcSizeNesw, // HtTopRight / HtBottomLeft
        };

        IntPtr cursor = NativeMethods.LoadCursor(IntPtr.Zero, idcCursor);
        if (cursor != IntPtr.Zero)
        {
            _ = NativeMethods.SetCursor(cursor);
            _cursorActive = true;
        }
    }

    /// <summary>
    /// 恢复默认光标（让子窗口/系统接管下一次 <c>WM_SETCURSOR</c>）。
    /// </summary>
    private void RestoreCursor()
    {
        if (!_cursorActive)
        {
            return;
        }

        IntPtr cursor = NativeMethods.LoadCursor(IntPtr.Zero, NativeMethods.IdcArrow);
        if (cursor != IntPtr.Zero)
        {
            _ = NativeMethods.SetCursor(cursor);
        }

        _cursorActive = false;
    }
}
