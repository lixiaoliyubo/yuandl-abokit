// 【模块】Yuandl.Platform/Interop/TopLevelWindows.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace Yuandl.Platform.Interop;

/// <summary>
/// 顶层窗口枚举 —— 供 GIF 录制选区覆盖层做「光标悬停在哪个窗口上」高亮。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么需要它</b>：只靠手工拖拽画矩形，想精确框住某个窗口几乎不可能（差几个像素很常见）。
/// 做法：「光标移动时找出包含该点的窗口，直接把它的矩形当选框」。
/// </para>
/// <para>
/// <b>范围</b>：本类只保留筛选与取矩形两步 ——
/// 覆盖层只需要「一组矩形」，要标题没有用场。
/// </para>
/// <para>
/// 🔴 <b>取的是 DWM 的「扩展框架边界」</b>（<c>DWMWA_EXTENDED_FRAME_BOUNDS</c> = 9），
/// 而不是 <c>GetWindowRect</c>。Win10 起 <c>GetWindowRect</c> 会把不可见的
/// 阴影/调整边框一并算进来（实测左右各多出 7 像素左右），用它做选框会录进一圈桌面背景。
/// 这里优先用扩展边界、失败才降级。
/// </para>
/// </remarks>
internal static class TopLevelWindows
{
    /// <summary>
    /// <c>DwmGetWindowAttribute</c> 的「扩展框架边界」属性号。
    /// </summary>
    private const int DwmwaExtendedFrameBounds = 9;

    /// <summary>
    /// <c>DwmGetWindowAttribute</c> 的「是否被 DWM 悬挂（不可见）」属性号。
    /// </summary>
    private const int DwmwaCloaked = 14;

    /// <summary>
    /// <c>GetWindowLongPtr</c> 的扩展样式索引。
    /// </summary>
    private const int GwlExStyle = -20;

    /// <summary>
    /// <c>GetWindow</c> 的「属主窗口」命令号。
    /// </summary>
    private const int GwOwner = 4;

    /// <summary>
    /// 扩展样式位：工具窗口（一般不应被选区高亮）。
    /// </summary>
    private const int WsExToolWindow = 0x00000080;

    /// <summary>
    /// 扩展样式位：任务栏窗口（UWP 框架窗口带此位，需放行）。
    /// </summary>
    private const int WsExAppWindow = 0x00040000;

    /// <summary>
    /// 枚举「用户能看见的顶层窗口」的矩形（**物理**像素，虚拟桌面坐标系）。
    /// </summary>
    /// <returns>所有候选窗口的框架矩形（DWM 扩展边界）；宽或高不足 1 像素的会被丢弃。</returns>
    /// <remarks>
    /// 筛选条件与旧 <c>WindowInfo.EnumerateVisible</c> 一致：
    /// 可见 + 有标题 + 非 UWP 框架窗口（<c>WS_EX_APPWINDOW</c> 例外）+ 无属主 + 非工具窗口 +
    /// 不是 DWM 悬挂（cloaked）窗口。最后额外排除本进程自己的窗口 ——
    /// 否则覆盖层会把自己高亮出来。
    /// </remarks>
    public static List<Rect> VisibleRects()
    {
        List<Rect> result = [];

        int selfPid = Environment.ProcessId;

        // 回调委托必须在调用期间保活（P/Invoke 只传函数指针）
        EnumWindowsProc callback = (hwnd, _) =>
        {
            if (IsCandidate(hwnd, selfPid) && TryGetFrameBounds(hwnd, out Rect rect) && rect.Width > 1 && rect.Height > 1)
            {
                result.Add(rect);
            }

            return true;
        };

        NativeMethods.EnumWindows(callback, 0);
        GC.KeepAlive(callback);

        return result;
    }

    /// <summary>
    /// 找出包含指定**物理**屏幕点的最上层窗口矩形；命中不到返回 <see langword="null"/>。
    /// </summary>
    /// <param name="physicalX">光标的物理屏幕横坐标。</param>
    /// <param name="physicalY">光标的物理屏幕纵坐标。</param>
    /// <param name="candidates">候选矩形，须按 Z 序自上而下排列（<see cref="VisibleRects"/> 的返回即可）。</param>
    /// <returns>命中的矩形；无窗口包含该点时返回 <see langword="null"/>。</returns>
    /// <remarks>
    /// <c>EnumWindows</c> 的枚举顺序是 Z 序（自上而下），因此第一个命中的就是视觉上的最上层窗口。
    /// </remarks>
    public static Rect? FindContaining(int physicalX, int physicalY, List<Rect> candidates)
    {
        foreach (Rect rect in candidates)
        {
            if (rect.Contains(physicalX, physicalY))
            {
                return rect;
            }
        }

        return null;
    }

    /// <summary>
    /// 判断窗口是否应参与选区：可见、有标题、非工具窗/有属主窗，且不属于本进程。
    /// </summary>
    /// <param name="hwnd">窗口句柄。</param>
    /// <param name="selfPid">本进程 id，用于排除自身窗口。</param>
    /// <returns><see langword="true"/> 表示该窗口可作为选区候选。</returns>
    private static bool IsCandidate(IntPtr hwnd, int selfPid)
    {
        if (!NativeMethods.IsWindowVisible(hwnd))
        {
            return false;
        }

        if (GetTitleLength(hwnd) <= 0)
        {
            return false;
        }

        long exStyle = NativeMethods.GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();

        // UWP 的 ApplicationFrameWindow 同时带 APPWINDOW，这一类要放行
        if ((exStyle & WsExAppWindow) == 0)
        {
            if (NativeMethods.GetWindow(hwnd, GwOwner) != IntPtr.Zero)
            {
                return false;
            }

            if ((exStyle & WsExToolWindow) != 0)
            {
                return false;
            }
        }

        // 悬挂窗口（其他虚拟桌面 / 已挂起的 UWP）不可见却"存在"，必须剔除
        if (NativeMethods.DwmGetWindowAttribute(hwnd, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
        {
            return false;
        }

        _ = NativeMethods.GetWindowThreadProcessId(hwnd, out int pid);
        return pid != selfPid;
    }

    /// <summary>
    /// 取窗口标题的实际写入长度（跨进程也可用）。
    /// </summary>
    /// <param name="hwnd">窗口句柄。</param>
    /// <returns>标题字符数；无标题返回 0。</returns>
    private static int GetTitleLength(IntPtr hwnd)
    {
        // ⚠️ GetWindowTextLength 对**别的进程**的窗口恒返回 0，所以标题长度必须用
        // GetWindowText 的实际写入长度来判定。
        StringBuilder buffer = new(256);
        int length = NativeMethods.GetWindowText(hwnd, buffer, buffer.Capacity);
        return length;
    }

    /// <summary>
    /// 取窗口的框架矩形：优先 DWM 扩展边界，失败降级到 <c>GetWindowRect</c>。
    /// </summary>
    /// <param name="hwnd">窗口句柄。</param>
    /// <param name="rect">取到的矩形（物理像素）；失败时为 <see cref="Rect.Empty"/>。</param>
    /// <returns><see langword="true"/> 表示取到宽高均为正的矩形。</returns>
    private static bool TryGetFrameBounds(IntPtr hwnd, out Rect rect)
    {
        RECT native = default;

        if (NativeMethods.DwmGetWindowAttribute(hwnd, DwmwaExtendedFrameBounds, ref native, Marshal.SizeOf<RECT>()) == 0)
        {
            rect = new Rect(
                native.Left,
                native.Top,
                Math.Max(0, native.Right - native.Left),
                Math.Max(0, native.Bottom - native.Top));
            return rect.Width > 0 && rect.Height > 0;
        }

        if (NativeMethods.GetWindowRect(hwnd, out native))
        {
            rect = new Rect(
                native.Left,
                native.Top,
                Math.Max(0, native.Right - native.Left),
                Math.Max(0, native.Bottom - native.Top));
            return rect.Width > 0 && rect.Height > 0;
        }

        rect = Rect.Empty;
        return false;
    }
}
