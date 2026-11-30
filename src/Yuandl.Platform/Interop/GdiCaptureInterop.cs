// 【模块】src/Yuandl.Platform/Interop/GdiCaptureInterop.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;

namespace Yuandl.Platform.Interop;

/// <summary>
/// 屏幕捕获（GIF 录制）用到的 GDI / user32 入口与配套结构体。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么不塞进 <see cref="NativeMethods"/></b>：那一份是「按域摊平的通用 Win32 声明」，
/// 而这一组是 <c>Services/Gif</c> 里 GIF 编码器专用依赖。
/// 单独成文件可以整组核对签名，也不会把通用声明文件撑大。
/// </para>
/// <para>
/// 🔴 <b><c>StretchBlt</c> 而非 <c>BitBlt</c></b>：本实现的源矩形与目标矩形同尺寸，
/// 两者结果一致，但保持既有调用不换 —— 换掉等于改了行为，需要重新验证。
/// </para>
/// <para>
/// 🔴 <b><c>CursorInfo</c> / <c>IconInfo</c> 的字段名保持小写拼写</b>
/// （<c>cbSize</c> / <c>flags</c> / <c>xHotspot</c>…），与声明处的调用代码保持一致。
/// </para>
/// </remarks>
internal static class GdiCaptureInterop
{
    /// <summary>
    /// <c>GetStockObject</c> 的预定义对象编号（只列本工程用得到的两个）。
    /// </summary>
    internal enum StockObjects
    {
        /// <summary>
        /// 空心画刷 —— 用它画椭圆只描边不填充。
        /// </summary>
        NULL_BRUSH = 5,

        /// <summary>
        /// DC 画笔 —— 颜色可由 <c>SetDCPenColor</c> 逐次改写。
        /// </summary>
        DC_PEN = 19,
    }

    /// <summary>
    /// <c>DrawIconEx</c> 的绘制标志。
    /// </summary>
    internal enum DrawIconExFlags
    {
        /// <summary>
        /// 用图标自身的掩码绘制（<c>Image | Mask</c>）。
        /// </summary>
        Normal = 0x0002 | 0x0001,
    }

    /// <summary>
    /// <c>CURSORINFO</c> —— 系统光标快照。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct CursorInfo
    {
        /// <summary>
        /// 结构体大小（字节），调用前须赋为 <c>sizeof(CURSORINFO)</c>。
        /// </summary>
        public int cbSize;

        /// <summary>
        /// <c>CURSOR_SHOWING</c>(1) 表示光标正在显示。
        /// </summary>
        public int flags;

        /// <summary>
        /// 当前光标图标句柄；系统所有，不需释放。
        /// </summary>
        public IntPtr hCursor;

        /// <summary>
        /// 光标的**物理**屏幕坐标（左上角，未减去热点）。
        /// </summary>
        /// <remarks>
        /// 显式写 <c>System.Drawing.Point</c>：本文件同时 <c>using System.Windows</c>
        /// （为 <see cref="Rect"/>），裸写 <c>Point</c> 会变成二义引用。
        /// </remarks>
        public System.Drawing.Point ptScreenPos;
    }

    /// <summary>
    /// <c>ICONINFO</c> —— 图标的热点与掩码位图句柄。
    /// </summary>
    /// <remarks>
    /// 🔴 <c>hbmMask</c> / <c>hbmColor</c> 由系统分配，**调用方必须 <c>DeleteObject</c>**，
    /// 否则每录一帧漏两个 GDI 对象 —— 按 20 fps 录 1 分钟就是 2400 个句柄，
    /// 几分钟内必然撞上每进程 10000 个 GDI 对象的上限而整窗变白。
    /// </remarks>
    [StructLayout(LayoutKind.Sequential)]
    internal struct IconInfo
    {
        /// <summary>
        /// <c>true</c> 表示图标，<c>false</c> 表示光标。
        /// </summary>
        public bool fIcon;

        /// <summary>
        /// 热点 X 坐标（像素）。
        /// </summary>
        public int xHotspot;

        /// <summary>
        /// 热点 Y 坐标（像素）。
        /// </summary>
        public int yHotspot;

        /// <summary>
        /// AND 掩码位图句柄，调用方需 <c>DeleteObject</c> 释放。
        /// </summary>
        public IntPtr hbmMask;

        /// <summary>
        /// 颜色位图句柄，调用方需 <c>DeleteObject</c> 释放。
        /// </summary>
        public IntPtr hbmColor;
    }

    // gdi32：光标图标绘制（捕获复制与位图创建见 NativeMethods 的 DC/位图族）

    /// <summary>
    /// 取系统预定义 GDI 对象句柄。
    /// </summary>
    /// <param name="fnObject">预定义对象编号。</param>
    /// <returns>对象句柄；系统所有，不需释放。</returns>
    [DllImport("gdi32.dll")]
    internal static extern IntPtr GetStockObject(StockObjects fnObject);

    /// <summary>
    /// 改写「DC 画笔」的颜色（<c>0x00bbggrr</c> 顺序，注意与 <c>COLORREF</c> 的字节序一致）。
    /// </summary>
    /// <param name="hDc">设备上下文句柄。</param>
    /// <param name="color">新颜色（<c>COLORREF</c>）。</param>
    /// <returns>原颜色值；失败返回 <c>CLR_INVALID</c>。</returns>
    [DllImport("gdi32.dll")]
    internal static extern uint SetDCPenColor(IntPtr hDc, uint color);

    /// <summary>
    /// 画椭圆（使用当前画刷填充、当前画笔描边）。
    /// </summary>
    /// <param name="hDc">设备上下文句柄。</param>
    /// <param name="left">外接矩形左边界（像素）。</param>
    /// <param name="top">外接矩形上边界（像素）。</param>
    /// <param name="right">外接矩形右边界（像素）。</param>
    /// <param name="bottom">外接矩形下边界（像素）。</param>
    /// <returns>成功返回 <c>true</c>。</returns>
    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool Ellipse(IntPtr hDc, int left, int top, int right, int bottom);

    // user32：光标图标读取与绘制

    /// <summary>
    /// 读取当前光标的显示状态、句柄与位置。
    /// </summary>
    /// <param name="pci">接收结果的 <see cref="CursorInfo"/>；调用前须设置 <c>cbSize</c>。</param>
    /// <returns>成功返回 <c>true</c>。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetCursorInfo(ref CursorInfo pci);

    /// <summary>
    /// 复制一份图标句柄（<b>必须</b> <c>DestroyIcon</c> 释放）。
    /// </summary>
    /// <param name="hIcon">源图标句柄。</param>
    /// <returns>新图标句柄；失败返回 <see cref="IntPtr.Zero"/>。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    internal static extern IntPtr CopyIcon(IntPtr hIcon);

    /// <summary>
    /// 读取图标 / 光标的热点与掩码位图句柄。
    /// </summary>
    /// <param name="hIcon">图标句柄。</param>
    /// <param name="piconinfo">接收结果的 <see cref="IconInfo"/>；其中的位图需调用方释放。</param>
    /// <returns>成功返回 <c>true</c>。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetIconInfo(IntPtr hIcon, out IconInfo piconinfo);

    /// <summary>
    /// 在指定位置按指定尺寸绘制图标。
    /// </summary>
    /// <param name="hdc">目标设备上下文句柄。</param>
    /// <param name="left">左上角 X 坐标（像素）。</param>
    /// <param name="top">左上角 Y 坐标（像素）。</param>
    /// <param name="hIcon">图标句柄。</param>
    /// <param name="width">绘制宽度（像素）。</param>
    /// <param name="height">绘制高度（像素）。</param>
    /// <param name="istepIfAniCur">动画图标帧序号，静态图标传 0。</param>
    /// <param name="hbrFlickerFreeDraw">用于防闪烁的画刷句柄，不需要时传 <see cref="IntPtr.Zero"/>。</param>
    /// <param name="diFlags">绘制标志。</param>
    /// <returns>成功返回 <c>true</c>。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DrawIconEx(
        IntPtr hdc,
        int left,
        int top,
        IntPtr hIcon,
        int width,
        int height,
        uint istepIfAniCur,
        IntPtr hbrFlickerFreeDraw,
        DrawIconExFlags diFlags);

    /// <summary>
    /// 把 <see cref="Rectangle"/> 的物理像素取值取整成 <see cref="RECT"/>（左闭右开）。
    /// </summary>
    /// <remarks>
    /// WPF 的 <see cref="Rect"/> 是浮点（DIP 换算后必然带小数），而 GDI 只吃整数像素。
    /// 这里一律 <c>Math.Round</c> 而不是截断：截断会让区域向原点侧偏一个像素，
    /// 在高 DPI 下这个偏差会被缩放放大。
    /// </remarks>
    /// <param name="rect">WPF 浮点矩形。</param>
    /// <returns>四边取整后的 GDI 矩形。</returns>
    internal static RECT ToRect(Rect rect) => new()
    {
        Left = (int)Math.Round(rect.Left),
        Top = (int)Math.Round(rect.Top),
        Right = (int)Math.Round(rect.Right),
        Bottom = (int)Math.Round(rect.Bottom),
    };
}
