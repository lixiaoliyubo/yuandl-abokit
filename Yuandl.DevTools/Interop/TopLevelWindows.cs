using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace Yuandl.DevTools.Interop;

/// <summary>
/// 顶层窗口枚举 —— 供 GIF 录制选区覆盖层做「光标悬停在哪个窗口上」高亮。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么需要它</b>：只靠手工拖拽画矩形，想精确框住某个窗口几乎不可能（差几个像素很常见）。
/// 旧实现（<c>GifGatherWindow.Window_PreviewMove</c>）的做法是「光标移动时找出包含该点的窗口，
/// 直接把它的矩形当选框」—— 这里复刻同一套语义。
/// </para>
/// <para>
/// <b>与旧实现的关系</b>：旧工程为此维护了一整套 <c>WindowInfo</c> / <c>IWindowInfo</c>
/// （含标题、是否最大化、子窗口枚举等本研究用不到的能力）。本类只保留筛选与取矩形两步 ——
/// 覆盖层只需要「一组矩形」，要标题没有用场。
/// </para>
/// <para>
/// 🔴 <b>取的是 DWM 的「扩展框架边界」</b>（<c>DWMWA_EXTENDED_FRAME_BOUNDS</c> = 9），
/// 而不是 <c>GetWindowRect</c>。Win10 起 <c>GetWindowRect</c> 会把不可见的
/// 阴影/调整边框一并算进来（实测左右各多出 7 像素左右），用它做选框会录进一圈桌面背景。
/// 旧实现同样优先用扩展边界、失败才降级 —— 这里保持一致。
/// </para>
/// </remarks>
internal static class TopLevelWindows
{
    private const int DwmwaExtendedFrameBounds = 9;
    private const int DwmwaCloaked = 14;

    private const int GwlExStyle = -20;
    private const int GwOwner = 4;

    private const int WsExToolWindow = 0x00000080;
    private const int WsExAppWindow = 0x00040000;

    /// <summary>
    /// 枚举「用户能看见的顶层窗口」的矩形（**物理**像素，虚拟桌面坐标系）。
    /// </summary>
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

    /// <summary>找出包含指定**物理**屏幕点的最上层窗口矩形；命中不到返回 <see langword="null"/>。</summary>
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

        // UWP 的 ApplicationFrameWindow 同时带 APPWINDOW，这一类要放行（旧实现同样如此）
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

    private static int GetTitleLength(IntPtr hwnd)
    {
        // ⚠️ GetWindowTextLength 对**别的进程**的窗口恒返回 0，所以标题长度必须用
        // GetWindowText 的实际写入长度来判定（旧实现也是这么做的）。
        StringBuilder buffer = new(256);
        int length = NativeMethods.GetWindowText(hwnd, buffer, buffer.Capacity);
        return length;
    }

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
