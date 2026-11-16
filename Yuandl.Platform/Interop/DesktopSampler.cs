// 【模块】Yuandl.Platform/Interop/DesktopSampler.cs
// 【前端入口】经宿主桥接 NativeBridge.Duplicate、NativeBridge.FontZoom 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Yuandl.Platform.Interop;

/// <summary>
/// 屏幕像素（32 位，<c>Argb</c> 排列）。
/// </summary>
/// <param name="A">Alpha 通道，0–255；屏幕取色恒为 255，越界取不到时为 0。</param>
/// <param name="R">红色通道，0–255。</param>
/// <param name="G">绿色通道，0–255。</param>
/// <param name="B">蓝色通道，0–255。</param>
/// <remarks>
/// 屏幕 DC 上的 <c>GetPixel</c> 没有 alpha 概念，A 恒为 255；
/// **越界取不到时**（<c>CopyFromScreen</c> 落在屏幕外）会得到 A=0，
/// 这里也如实返回 0，便于上层识别"没取到"。
/// </remarks>
internal readonly record struct Rgba32(byte A, byte R, byte G, byte B);

/// <summary>
/// 桌面像素采样 —— 取色引擎的"眼睛"。
/// </summary>
/// <remarks>
/// <para>
/// 单点采样直接调 GDI 的 <c>GetPixel</c>，区域用 <c>BitBlt</c>，
/// 不引入 <c>System.Drawing.Common</c> 包，贴合本工程
/// 「BCL + Win32」的依赖红线。
/// </para>
/// <para>
/// 🔴 <b>本类里的"一次读屏"在一台 3440×1440 本地会话上是 16.7ms</b>
/// （= 一个显示刷新周期；这是显示栈强加的垂直同步等待，见
/// <c>tools/oracle-gdi-speed</c> 的实测）。它**与用什么图元、读多大区域、
/// 是否连读都无关** —— <c>GetPixel</c>、<c>BitBlt 1×1</c>、<c>BitBlt 50×50</c>
/// 全都是 16.667ms，连读 32 次也还是每次 16.667ms。
/// 因此：**这类调用绝不能出现在全局鼠标钩子的回调里**（那会把整个系统的鼠标输入挂住），
/// 也不该出现在 UI 线程上（那是 100% 的 UI 线程占用）。
/// 需要按帧连续读屏的地方请用 <see cref="ScreenSampleSurface"/>
/// + 一条专用采样线程，见 <c>ColorPickerSession</c>。
/// </para>
/// <para>
/// <b>坐标</b>：一律是**物理**屏幕像素（本进程在 manifest 里声明了 per-monitor v2，
/// 全局钩子给出的也是物理坐标）。DIP 换算只发生在浮窗定位那一步。
/// </para>
/// </remarks>
internal static class DesktopSampler
{
    /// <summary>
    /// <c>CLR_INVALID</c> —— <c>GetPixel</c> 失败时的返回值。
    /// </summary>
    private const uint ClrInvalid = 0xFFFFFFFF;

    /// <summary>
    /// 桌面窗口句柄（<c>GetDC(NULL)</c>）。
    /// </summary>
    private static readonly IntPtr HwndDesktop = IntPtr.Zero;

    /// <summary>
    /// 取屏幕上某一点的像素。取不到（越界 / DC 不可用）时返回全 0。
    /// </summary>
    /// <param name="x">物理屏幕像素 X。</param>
    /// <param name="y">物理屏幕像素 Y。</param>
    /// <returns>该点的 ARGB 值（A 恒为 255）；越界或取不到时为全 0。</returns>
    /// <remarks>
    /// ⚠️ <b>调用一次 = 一个显示刷新周期</b>（本机 ~16.7ms），见类注释。
    /// 只适合"会话开始/结束各一次"这类一次性场合；按帧连续采样请走
    /// <see cref="ScreenSampleSurface"/>。
    /// </remarks>
    public static Rgba32 GetPixel(int x, int y)
    {
        IntPtr hdc = NativeMethods.GetDC(HwndDesktop);
        if (hdc == IntPtr.Zero)
        {
            return default;
        }

        try
        {
            uint colorRef = NativeMethods.GetPixel(hdc, x, y);
            return colorRef == ClrInvalid ? default : FromColorRef(colorRef);
        }
        finally
        {
            NativeMethods.ReleaseDC(HwndDesktop, hdc);
        }
    }

    /// <summary>
    /// <c>COLORREF</c>(0x00BBGGRR) → <see cref="Rgba32"/>（不透明）。
    /// </summary>
    /// <param name="colorRef">GDI 的 <c>COLORREF</c> 值，低字节为红。</param>
    /// <returns>通道已换序的 ARGB 像素，A 固定为 255。</returns>
    private static Rgba32 FromColorRef(uint colorRef) => new(
        255,
        (byte)(colorRef & 0xFF),
        (byte)((colorRef >> 8) & 0xFF),
        (byte)((colorRef >> 16) & 0xFF));
}

/// <summary>
/// 一块可反复复用的屏幕采样面：桌面 DC + 内存 DC + **DIB 段**。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么用 DIB 段而不是 <c>CreateCompatibleBitmap</c></b>：DIB 段的像素落在
/// **本进程内存**里（<see cref="Pixels"/> 直接可读），所以"取光标下那个像素"退化成
/// 一次内存读，不再需要第二次读屏。这一点在本机尤其关键 —— 第二次读屏同样要
/// 16.7ms（实测，见类注释）。
/// </para>
/// <para>
/// <b>线程</b>：非线程安全。设计上由**一条专用采样线程**独占：
/// 只有它会调 <see cref="Capture"/>/<see cref="CapturePixel"/>，
/// 采完立刻在**同一线程**用 <see cref="CreateFrame"/> 把像素**拷贝**成
/// 已 <c>Freeze()</c> 的 <see cref="BitmapSource"/>（10KB memcpy，~微秒级），
/// 再把这个不可变对象交给 UI 线程 —— 于是两块线程之间没有任何共享可变状态。
/// </para>
/// <para>
/// 顺带的好处：GDI 对象只在会话开始建一次、结束销毁一次，
/// 而不是每帧 <c>GetDC</c>/<c>CreateCompatibleDC</c>/<c>CreateCompatibleBitmap</c>/<c>DeleteObject</c>。
/// </para>
/// </remarks>
internal sealed class ScreenSampleSurface : IDisposable
{
    /// <summary>
    /// <c>SRCCOPY</c>
    /// </summary>
    private const uint Srccopy = 0x00CC0020;

    private const uint DibRgbColors = 0;

    /// <summary>
    /// <c>BI_RGB</c>
    /// </summary>
    private const uint BiRgb = 0;

    /// <summary>
    /// 屏幕 DC（<c>GetDC(NULL)</c>），释放时归还。
    /// </summary>
    private IntPtr _screenDc;

    /// <summary>
    /// 内存 DC（与屏幕 DC 兼容），位图选入其中。
    /// </summary>
    private IntPtr _memoryDc;

    /// <summary>
    /// 32bpp DIB 段位图句柄。
    /// </summary>
    private IntPtr _bitmap;

    /// <summary>
    /// 内存 DC 原先选中的位图，<see cref="Dispose"/> 时换回。
    /// </summary>
    private IntPtr _previous;

    /// <summary>
    /// 只做字段赋值；外部应经 <see cref="TryCreate"/> 创建（失败时有回滚清理）。
    /// </summary>
    /// <param name="width">采样面宽（物理像素）。</param>
    /// <param name="height">采样面高（物理像素）。</param>
    /// <param name="screenDc">屏幕 DC。</param>
    /// <param name="memoryDc">内存 DC。</param>
    /// <param name="bitmap">DIB 段位图。</param>
    /// <param name="pixels">像素缓冲区首地址。</param>
    /// <param name="previous">内存 DC 原先选中的位图。</param>
    private ScreenSampleSurface(int width, int height, IntPtr screenDc, IntPtr memoryDc, IntPtr bitmap, IntPtr pixels, IntPtr previous)
    {
        Width = width;
        Height = height;
        _screenDc = screenDc;
        _memoryDc = memoryDc;
        _bitmap = bitmap;
        _previous = previous;
        Pixels = pixels;
    }

    /// <summary>
    /// 采样面宽（物理像素）。
    /// </summary>
    public int Width { get; }

    /// <summary>
    /// 采样面高（物理像素）。
    /// </summary>
    public int Height { get; }

    /// <summary>
    /// 行字节数（32bpp，故 = 宽 × 4；DIB 段按 4 字节对齐，无需补位）。
    /// </summary>
    public int Stride => Width * 4;

    /// <summary>
    /// 像素缓冲区首地址（本进程内存，<c>BGRA</c> 字节序）。
    /// </summary>
    public IntPtr Pixels { get; }

    /// <summary>
    /// 创建成功则返回采样面；DC/位图拿不到时返回 <see langword="null"/>（调用方自行降级）。
    /// </summary>
    /// <param name="width">采样面宽（物理像素），须大于 0。</param>
    /// <param name="height">采样面高（物理像素），须大于 0。</param>
    /// <returns>已建好 GDI 资源的采样面；尺寸非法或系统资源申请失败时为 <see langword="null"/>。</returns>
    public static ScreenSampleSurface? TryCreate(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
        {
            return null;
        }

        IntPtr memoryDc = IntPtr.Zero;
        IntPtr bitmap = IntPtr.Zero;

        try
        {
            memoryDc = NativeMethods.CreateCompatibleDC(screenDc);
            if (memoryDc == IntPtr.Zero)
            {
                return null;
            }

            BITMAPINFO info = new()
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height, // 负值 = 自顶向下，行序与屏幕一致（省掉翻转）
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = BiRgb,
                },
            };

            bitmap = NativeMethods.CreateDIBSection(screenDc, ref info, DibRgbColors, out IntPtr pixels, IntPtr.Zero, 0);
            if (bitmap == IntPtr.Zero || pixels == IntPtr.Zero)
            {
                return null;
            }

            IntPtr previous = NativeMethods.SelectObject(memoryDc, bitmap);
            return new ScreenSampleSurface(width, height, screenDc, memoryDc, bitmap, pixels, previous);
        }
        catch (Exception)
        {
            if (bitmap != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(bitmap);
            }

            if (memoryDc != IntPtr.Zero)
            {
                NativeMethods.DeleteDC(memoryDc);
            }

            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            throw;
        }
    }

    /// <summary>
    /// 把屏幕上以 (<paramref name="left"/>, <paramref name="top"/>) 为左上角的 <c>Width×Height</c> 区域拷进采样面。
    /// </summary>
    /// <param name="left">区域左上角的物理屏幕 X。</param>
    /// <param name="top">区域左上角的物理屏幕 Y。</param>
    /// <returns>区域整体在屏幕外时返回 <see langword="false"/>（调用方改用 <see cref="CapturePixel"/> 兜底）。</returns>
    public bool Capture(int left, int top) =>
        NativeMethods.BitBlt(_memoryDc, 0, 0, Width, Height, _screenDc, left, top, Srccopy);

    /// <summary>
    /// 只拷屏幕上的**一个**像素到采样面 (0,0)（贴屏幕边时区域拷不了，用这个兜底）。
    /// </summary>
    /// <param name="x">目标像素的物理屏幕 X。</param>
    /// <param name="y">目标像素的物理屏幕 Y。</param>
    /// <returns>拷贝成功为 <see langword="true"/>；坐标在屏幕外时 <c>BitBlt</c> 失败返回 <see langword="false"/>。</returns>
    public bool CapturePixel(int x, int y) =>
        NativeMethods.BitBlt(_memoryDc, 0, 0, 1, 1, _screenDc, x, y, Srccopy);

    /// <summary>
    /// 读采样面内的某个像素（纯内存读，不再触碰系统边界）。
    /// </summary>
    /// <param name="x">采样面内的列号（0 起，相对采样面左上角）。</param>
    /// <param name="y">采样面内的行号（0 起，相对采样面左上角）。</param>
    /// <returns>该像素的 ARGB 值（A 恒为 255）；越界时返回全 0。</returns>
    public Rgba32 ReadPixel(int x, int y)
    {
        if (Pixels == IntPtr.Zero || x < 0 || y < 0 || x >= Width || y >= Height)
        {
            return default;
        }

        uint value = unchecked((uint)Marshal.ReadInt32(Pixels, (y * Stride) + (x * 4)));

        // DIB 的 32bpp 布局是 B,G,R,保留 —— 屏幕 DC 没有 alpha 概念，如实给 255
        return new Rgba32(
            255,
            (byte)((value >> 16) & 0xFF),
            (byte)((value >> 8) & 0xFF),
            (byte)(value & 0xFF));
    }

    /// <summary>
    /// 把采样面当前内容拷成一张已冻结的位图（可安全跨线程交给 UI）。
    /// </summary>
    /// <returns>已 <c>Freeze()</c> 的 96 DPI <c>Bgr32</c> 位图，内容为采样面上一帧的拷贝。</returns>
    /// <remarks>
    /// <para>
    /// 用 <see cref="PixelFormats.Bgr32"/> 而不是 <c>Bgra32</c>。实测（<c>tools/oracle-gdi-speed</c>）：
    /// 本机 <c>BitBlt</c> 填出的第 4 个字节是 <c>0xFF</c>（**不是恒 0**，与直觉相反），
    /// 所以两种格式在本机都能显示出图像。但那个字节**由显示驱动决定**：
    /// <c>Bgra32</c> 把"整幅可见"押在它非 0 上，万一某驱动填 0，放大镜会整幅透明且**不报任何错**；
    /// <c>Bgr32</c> 明确忽略该字节，任何驱动下都是不透明图像。
    /// </para>
    /// <para>
    /// 同一组实测还做了通道顺序的交叉验证：DIB 路径与已端到端验证过的 <c>COLORREF</c> 单点取色
    /// 在同一像素上给出相同 RGB，且 <c>CopyPixels</c> 拷回与 DIB 内存逐字节相同 —— 顺序无误。
    /// </para>
    /// </remarks>
    public BitmapSource CreateFrame()
    {
        BitmapSource frame = BitmapSource.Create(
            Width,
            Height,
            96,
            96,
            PixelFormats.Bgr32,
            null,
            Pixels,
            Stride * Height,
            Stride);

        frame.Freeze();
        return frame;
    }

    /// <summary>
    /// 释放全部 GDI 资源（位图、内存 DC、屏幕 DC），可重复调用。
    /// </summary>
    public void Dispose()
    {
        if (_previous != IntPtr.Zero && _memoryDc != IntPtr.Zero)
        {
            NativeMethods.SelectObject(_memoryDc, _previous);
            _previous = IntPtr.Zero;
        }

        if (_bitmap != IntPtr.Zero)
        {
            NativeMethods.DeleteObject(_bitmap);
            _bitmap = IntPtr.Zero;
        }

        if (_memoryDc != IntPtr.Zero)
        {
            NativeMethods.DeleteDC(_memoryDc);
            _memoryDc = IntPtr.Zero;
        }

        if (_screenDc != IntPtr.Zero)
        {
            NativeMethods.ReleaseDC(IntPtr.Zero, _screenDc);
            _screenDc = IntPtr.Zero;
        }
    }
}

/// <summary>
/// 桌面壁纸层采样 —— 日历挂件毛玻璃的"背景眼睛"。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么不直接抓屏</b>：挂件永远置底，屏幕抓取会把"抓屏那一刻盖在挂件上的
/// 任何窗口"一起烤进玻璃 —— 挂件挪位置后背景可能突然变成某窗口的纯色
/// （2026-11-16 用户实测：挂件移到右上角后毛玻璃变纯白）。改为对桌面宿主窗口
/// <c>Progman</c> 调 <c>PrintWindow(PW_RENDERFULLCONTENT)</c>，拿到的永远是
/// 壁纸 + 桌面图标层，与哪些窗口盖在上面无关（2026-11-16 与壁纸文件逐像素对照验证：
/// RGB 一致，如天空 (97,153,202) vs 文件 (96,154,202)）。
/// </para>
/// <para>
/// <b>实现路线</b>（全部经过 Python 原型实测）：<c>PrintWindow</c> 的目标 DC 选
/// <see cref="NativeMethods.CreateCompatibleBitmap"/>（DDB）—— DIB 段会让
/// <c>PrintWindow</c> 返回失败；读回用 <see cref="NativeMethods.GetDIBits"/> 的
/// 32bpp <c>BI_RGB</c>（BGRA，每行 4 字节对齐无补位）。
/// </para>
/// <para>
/// <b>范围</b>：<c>Progman</c> 只覆盖主屏（副屏壁纸在独立的 <c>WorkerW</c> 上），
/// 挂件在副屏或桌面比请求区域还小时返回失败，由调用方回退到旧抓屏路径；
/// 区域只越出边缘（模糊余量伸到屏外）时平移进界照抓。
/// </para>
/// </remarks>
internal static class WallpaperSampler
{
    /// <summary>
    /// <c>PW_RENDERFULLCONTENT</c> —— 连 DWM 合成内容一起渲染（Win 8.1+）。
    /// </summary>
    private const uint PwRenderFullContent = 0x2;

    /// <summary>
    /// <c>BI_RGB</c>
    /// </summary>
    private const uint BiRgb = 0;

    /// <summary>
    /// 抓取指定物理像素矩形下的壁纸层，拷成一张已冻结的位图。
    /// </summary>
    /// <param name="left">矩形左上角物理像素 X。</param>
    /// <param name="top">矩形左上角物理像素 Y。</param>
    /// <param name="width">矩形宽（物理像素），须大于 0。</param>
    /// <param name="height">矩形高（物理像素），须大于 0。</param>
    /// <param name="frame">输出位图（已 <c>Freeze()</c>，<c>Bgr32</c> 96 DPI）；失败时为 <see langword="null"/>。</param>
    /// <returns>成功返回 <see langword="true"/>；桌面宿主不存在 / 区域越出主屏 / 渲染或读回失败返回 <see langword="false"/>（调用方回退抓屏）。</returns>
    public static bool TryCaptureRegion(int left, int top, int width, int height, out BitmapSource? frame)
    {
        frame = null;
        if (width <= 0 || height <= 0)
        {
            return false;
        }

        IntPtr progman = NativeMethods.FindWindow("Progman", null);
        if (progman == IntPtr.Zero || !NativeMethods.GetWindowRect(progman, out RECT desktop))
        {
            return false;
        }

        int desktopWidth = desktop.Right - desktop.Left;
        int desktopHeight = desktop.Bottom - desktop.Top;
        if (desktopWidth <= 0 || desktopHeight <= 0)
        {
            return false;
        }

        // 区域（含模糊余量）越出桌面矩形时**平移进界**而不是放弃：挂件贴屏幕上/左/右
        // 边缘时余量会伸出屏外（如右上角挂件 top-padding 为负），壁纸快照少一圈余量
        // 最多造成模糊边缘轻微错位，不该因此回退到会闪的抓屏路径（2026-11-16 实测：
        // 直接判失败导致每 30s 走一次 WDA 开关回退，挂件肉眼可见地一闪一闪）
        left = Math.Clamp(left, desktop.Left, Math.Max(desktop.Left, desktop.Right - width));
        top = Math.Clamp(top, desktop.Top, Math.Max(desktop.Top, desktop.Bottom - height));
        if (left + width > desktop.Right || top + height > desktop.Bottom)
        {
            return false; // 桌面比请求区域还小，无法满足
        }

        IntPtr hdcWindow = NativeMethods.GetDC(progman);
        if (hdcWindow == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            IntPtr hdcMemory = NativeMethods.CreateCompatibleDC(hdcWindow);
            if (hdcMemory == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                IntPtr bitmap = NativeMethods.CreateCompatibleBitmap(hdcWindow, desktopWidth, desktopHeight);
                if (bitmap == IntPtr.Zero)
                {
                    return false;
                }

                try
                {
                    IntPtr previous = NativeMethods.SelectObject(hdcMemory, bitmap);
                    bool printed;
                    try
                    {
                        printed = NativeMethods.PrintWindow(progman, hdcMemory, PwRenderFullContent);
                    }
                    finally
                    {
                        NativeMethods.SelectObject(hdcMemory, previous);
                    }

                    if (!printed)
                    {
                        return false;
                    }

                    BITMAPINFO info = new()
                    {
                        bmiHeader = new BITMAPINFOHEADER
                        {
                            biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                            biWidth = desktopWidth,
                            biHeight = -desktopHeight, // 负值 = 自顶向下，行序与屏幕一致
                            biPlanes = 1,
                            biBitCount = 32,
                            biCompression = BiRgb,
                        },
                    };

                    byte[] full = new byte[desktopWidth * 4 * desktopHeight];
                    if (NativeMethods.GetDIBits(hdcMemory, bitmap, 0, (uint)desktopHeight, full, ref info, 0) != desktopHeight)
                    {
                        return false;
                    }

                    // 整幅里裁出挂件区域（含四周模糊余量）
                    int cropStride = width * 4;
                    byte[] crop = new byte[cropStride * height];
                    int sourceStart = ((top - desktop.Top) * desktopWidth + (left - desktop.Left)) * 4;
                    for (int row = 0; row < height; row++)
                    {
                        Buffer.BlockCopy(full, sourceStart + (row * desktopWidth * 4), crop, row * cropStride, cropStride);
                    }

                    BitmapSource result = BitmapSource.Create(
                        width,
                        height,
                        96,
                        96,
                        PixelFormats.Bgr32,
                        null,
                        crop,
                        cropStride);

                    result.Freeze();
                    frame = result;
                    return true;
                }
                finally
                {
                    NativeMethods.DeleteObject(bitmap);
                }
            }
            finally
            {
                NativeMethods.DeleteDC(hdcMemory);
            }
        }
        finally
        {
            NativeMethods.ReleaseDC(progman, hdcWindow);
        }
    }
}
