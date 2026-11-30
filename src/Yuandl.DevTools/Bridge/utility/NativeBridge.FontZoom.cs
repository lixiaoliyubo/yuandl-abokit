// 【宿主桥接】Yuandl.DevTools/Bridge/utility/NativeBridge.FontZoom.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Yuandl.Platform.Interop;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 字体列表 + 屏幕放大镜（FontZoom 页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么字体列表在 C# 侧</b>：浏览器沙箱拿不到系统全量字体
/// （<c>document.fonts</c> 只含页面用到的；<c>LocalFontAccess API</c> 是 Chromium 实验特性
/// 且 WebView2 默认不开）。宿主用 <c>System.Drawing.Text.InstalledFontCollection</c>
/// 一次枚举，结果与控制面板「字体」一致。
/// </para>
/// <para>
/// <b>为什么放大镜在 C# 侧</b>：读屏幕像素（<c>BitBlt</c> 桌面 DC）是浏览器沙箱之外的能力。
/// 这里复用 <see cref="ScreenSampleSurface"/> 的 GDI 路线，但**不走取色器那套专用采样线程 +
/// 全局钩子** —— 放大镜是页面里显式开关的低频轮询（100ms 一帧），
/// 每帧一次 16×16 的 <c>BitBlt</c>（一个刷新周期 ~16.7ms，见 <see cref="DesktopSampler"/> 类注释）
/// 在后台线程跑完全没有压力。返回 PNG 的 Base64 + 每个像素的十六进制色，渲染留在前端。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 放大镜默认取样边长（像素）。前端可要 8–48，这里钳制防止恶意大图刷流量。
    /// </summary>
    private const int ZoomSizeMin = 8;
    /// <summary>
    /// 取样边长上限（像素），超出按 48 处理，防止大图刷流量。
    /// </summary>
    private const int ZoomSizeMax = 48;

    /// <summary>
    /// 列出系统已安装字体。
    /// </summary>
    /// <returns>成功时返回 <c>{ fonts:[{ name }] }</c>，与控制面板「字体」一致。</returns>
    public Task<string> ListInstalledFonts() => Task.Run(() =>
    {
        try
        {
            using var collection = new System.Drawing.Text.InstalledFontCollection();
            var fonts = collection.Families
                .Select(family => new { name = family.Name })
                .ToArray();
            return BridgeResult.OkJson(new { fonts });
        }
        catch (Exception exception)
        {
            return BridgeResult.FailJson("FontListFailed", exception.Message, "pages.host.detail.failed", new { detail = exception.Message });
        }
    });

    /// <summary>
    /// 抓取当前光标附近 <paramref name="size"/>×<paramref name="size"/> 物理像素并返回放大数据。
    /// </summary>
    /// <param name="size">取样边长（8–48，默认 16）</param>
    /// <returns>含 <c>imageBase64</c>、光标物理坐标、<c>pixels</c> 与 <c>clamped</c> 的结果 JSON。</returns>
    /// <remarks>
    /// 返回：<c>imageBase64</c>（PNG）、<c>cursorX/cursorY</c>（光标物理坐标）、
    /// <c>pixels</c>（行优先数组，<c>{x, y, hex}</c>）、<c>ok</c>。
    /// 光标贴屏幕边导致区域越界时，把区域钳回屏幕内并如实返回钳后坐标（<c>clamped</c>）。
    /// </remarks>
    public Task<string> ReadScreenZoom(string size) => Task.Run(() =>
    {
        if (!int.TryParse(size, out int edge) || edge < ZoomSizeMin)
        {
            edge = 16;
        }
        edge = Math.Min(edge, ZoomSizeMax);

        if (!NativeMethods.GetCursorPos(out POINT cursor))
        {
            return BridgeResult.FailJson("CursorUnavailable", string.Empty, "pages.host.errors.CursorUnavailable");
        }

        var bounds = GetVirtualScreenBounds();

        // 区域整体越界：把中心钳回屏幕内
        int left = cursor.X - edge / 2;
        int top = cursor.Y - edge / 2;
        bool clamped = false;
        if (left < bounds.Left || top < bounds.Top || left + edge > bounds.Right || top + edge > bounds.Bottom)
        {
            left = Math.Clamp(left, bounds.Left, Math.Max(bounds.Left, bounds.Right - edge));
            top = Math.Clamp(top, bounds.Top, Math.Max(bounds.Top, bounds.Bottom - edge));
            clamped = true;
        }

        using var surface = ScreenSampleSurface.TryCreate(edge, edge);
        if (surface is null)
        {
            return BridgeResult.FailJson("ScreenUnavailable", string.Empty, "pages.host.errors.ScreenUnavailable");
        }

        // 区域贴屏幕外时 BitBlt 会失败/部分失败；先整幅拷一次，失败再逐像素兜底
        bool captured = surface.Capture(left, top);
        if (!captured)
        {
            for (int y = 0; y < edge; y++)
            {
                for (int x = 0; x < edge; x++)
                {
                    surface.CapturePixel(left + x, top + y);
                }
            }
        }

        var pixels = new object[edge * edge];
        for (int y = 0; y < edge; y++)
        {
            for (int x = 0; x < edge; x++)
            {
                var color = surface.ReadPixel(x, y);
                pixels[(y * edge) + x] = new
                {
                    x,
                    y,
                    hex = $"#{color.R:X2}{color.G:X2}{color.B:X2}",
                };
            }
        }

        string imageBase64;
        try
        {
            imageBase64 = ToPngBase64(surface.CreateFrame(), edge);
        }
        catch (Exception exception)
        {
            return BridgeResult.FailJson("EncodeFailed", exception.Message, "pages.host.detail.failed", new { detail = exception.Message });
        }

        return BridgeResult.OkJson(new
        {
            ok = true,
            size = edge,
            imageBase64,
            cursorX = cursor.X,
            cursorY = cursor.Y,
            clamped,
            pixels,
        });
    });

    // GetSystemMetrics 的 SM_XVIRTUALSCREEN / SM_CXVIRTUALSCREEN / SM_YVIRTUALSCREEN / SM_CYVIRTUALSCREEN
    /// <summary>
    /// <c>SM_XVIRTUALSCREEN</c>：虚拟屏幕左边界。
    /// </summary>
    private const int SmXVirtualScreen = 76;
    /// <summary>
    /// <c>SM_YVIRTUALSCREEN</c>：虚拟屏幕上边界。
    /// </summary>
    private const int SmYVirtualScreen = 77;
    /// <summary>
    /// <c>SM_CXVIRTUALSCREEN</c>：虚拟屏幕宽度。
    /// </summary>
    private const int SmCxVirtualScreen = 78;
    /// <summary>
    /// <c>SM_CYVIRTUALSCREEN</c>：虚拟屏幕高度。
    /// </summary>
    private const int SmCyVirtualScreen = 79;

    /// <summary>
    /// 虚拟屏幕边界（多显示器并排时涵盖全部）
    /// </summary>
    /// <returns>虚拟屏幕的物理像素左、上、右、下边界（右下为开区间）。</returns>
    private static (int Left, int Top, int Right, int Bottom) GetVirtualScreenBounds()
    {
        int x = NativeMethods.GetSystemMetrics(SmXVirtualScreen);
        int y = NativeMethods.GetSystemMetrics(SmYVirtualScreen);
        int width = NativeMethods.GetSystemMetrics(SmCxVirtualScreen);
        int height = NativeMethods.GetSystemMetrics(SmCyVirtualScreen);
        return (x, y, x + width, y + height);
    }

    /// <summary>
    /// 把 <c>BitmapSource</c>（Bgr32）编码为 PNG Base64
    /// </summary>
    /// <param name="frame">已抓取的位图帧（Bgr32）。</param>
    /// <param name="edge">边长像素数，用于计算 stride。</param>
    /// <returns>PNG 数据的 Base64 文本（不含 data URI 前缀）。</returns>
    private static string ToPngBase64(System.Windows.Media.Imaging.BitmapSource frame, int edge)
    {
        // BitmapSource 是 WPF 类型，转 System.Drawing.Bitmap 再编码最省事：
        // 拷出 Bgr32 原始字节，手工组装 Bitmap（stride 对齐 4 字节，edge≤48 时 stride=4*edge 天然对齐）
        int stride = edge * 4;
        var bytes = new byte[stride * edge];
        frame.CopyPixels(bytes, stride, 0);

        using var bitmap = new Bitmap(edge, edge, PixelFormat.Format32bppRgb);
        var data = bitmap.LockBits(new Rectangle(0, 0, edge, edge), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        try
        {
            Marshal.Copy(bytes, 0, data.Scan0, bytes.Length);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return Convert.ToBase64String(stream.ToArray());
    }
}
