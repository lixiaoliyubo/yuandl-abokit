// 【模块】Yuandl.Services.Desktop/ScreenCut/ScreenCutCapture.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace Yuandl.Services.Desktop.ScreenCut;

/// <summary>
/// 屏幕像素原语（截图工具 §6.61）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么走 <see cref="System.Drawing.Graphics.CopyFromScreen(int, int, int, int, System.Drawing.Size)"/> 而不是 BitBlt</b>：
/// 它内部同样是桌面 DC 上的一次 BitBlt，
/// 但把「建位图 + 拷贝」一并做了；<see cref="Bitmap"/>（System.Drawing.Common 8.0.10）
/// 是既有依赖，无需新引包。
/// </para>
/// <para>
/// 🔴 <b>为什么「完成」时直接抓屏而不是重绘位图</b>：成品 = 覆盖层此刻**屏幕上
/// 显示的内容**（冻结快照 + 标注）经 <c>CopyFromScreen</c> 拷回 —— 因为覆盖层是
/// 置顶的分层窗口、选区内只有快照与标注，抓回来的就是"所见"。只要覆盖层还显示着，
/// 这条路就是自洽的（用户看到的与拿到的一致）。
/// </para>
/// <para>
/// <b>坐标</b>：一律物理屏幕像素。DIP 换算只在覆盖层窗口内做（<c>PointToScreen</c>）。
/// </para>
/// </remarks>
internal static class ScreenCutCapture
{
    /// <summary>
    /// 抓取以 (<paramref name="left"/>, <paramref name="top"/>) 为左上角的
    /// <c>width × height</c> 物理像素区域。
    /// </summary>
    /// <param name="left">区域左上角的屏幕 X 坐标（物理像素，可为负，多屏时常见）。</param>
    /// <param name="top">区域左上角的屏幕 Y 坐标（物理像素，可为负）。</param>
    /// <param name="width">区域宽度（物理像素）；小于 1 时按 1 处理。</param>
    /// <param name="height">区域高度（物理像素）；小于 1 时按 1 处理。</param>
    /// <returns>新分配的 32 位 ARGB 位图，调用方负责释放。</returns>
    public static Bitmap GrabRegion(int left, int top, int width, int height)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);

        Bitmap bitmap = new(width, height);
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(
                left,
                top,
                0,
                0,
                new System.Drawing.Size(width, height),
                CopyPixelOperation.SourceCopy);
            graphics.Flush();
        }

        return bitmap;
    }

    /// <summary>
    /// 抓取整块虚拟桌面（覆盖层弹出**之前**的冻结快照）。
    /// </summary>
    /// <param name="physical">要抓取的物理矩形（虚拟桌面坐标，单位像素）。</param>
    /// <returns>已冻结、可跨线程使用的位图源；中间位图已释放，GDI 句柄不泄漏。</returns>
    public static BitmapSource Snapshot(Rect physical)
    {
        using Bitmap bitmap = GrabRegion(
            (int)Math.Round(physical.Left),
            (int)Math.Round(physical.Top),
            (int)Math.Round(physical.Width),
            (int)Math.Round(physical.Height));

        return ToBitmapSource(bitmap);
    }

    /// <summary>
    /// 把 GDI+ 位图转成可跨线程使用的 WPF 位图源。
    /// </summary>
    /// <remarks>
    /// 走 <c>Imaging.CreateBitmapSourceFromHBitmap</c> 时**必须**释放
    /// <c>GetHbitmap</c> 返回的 HBITMAP（<c>DeleteObject</c>），
    /// 否则每次调用泄漏一个 GDI 对象。
    /// </remarks>
    /// <param name="bitmap">源位图（只在转换期间读取，不被持有）。</param>
    /// <returns>已 <c>Freeze()</c> 的 <see cref="BitmapSource"/>，可在任意线程读取。</returns>
    public static BitmapSource ToBitmapSource(Bitmap bitmap)
    {
        IntPtr handle = bitmap.GetHbitmap();

        try
        {
            BitmapSource source = Imaging.CreateBitmapSourceFromHBitmap(
                handle,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            DeleteObject(handle);
        }
    }

    /// <summary>
    /// 把位图编码为 PNG 的 Base64（复用 §6.54 的位图编解码，无损）。
    /// </summary>
    /// <param name="bitmap">要编码的位图。</param>
    /// <returns>PNG 字节的 Base64 文本（不含 <c>data:</c> 前缀），可直接拼 <c>data:image/png;base64,</c> 给前端。</returns>
    public static string ToPngBase64(Bitmap bitmap) => Yuandl.Services.Barcode.BarcodeImageCodec.ToPngBase64(bitmap);

    /// <summary>
    /// 释放 GDI 位图句柄（<c>gdi32!DeleteObject</c>）。
    /// </summary>
    /// <param name="hObject">由 <c>Bitmap.GetHbitmap()</c> 返回的 HBITMAP 句柄。</param>
    /// <returns><c>true</c> = 释放成功；句柄无效时返回 <c>false</c>（调用方无需处理失败）。</returns>
    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);
}

/// <summary>
/// 一次截图会话的终态。
/// </summary>
/// <param name="Canceled">用户取消（Esc / 右键 / 工具条「退出」）。</param>
/// <param name="SavedPath">走「保存」按钮时的落盘路径（此时不回填页面图片、不复制剪贴板）。</param>
/// <param name="PngBase64">完成时的成品（PNG Base64）；取消为 <c>null</c>。</param>
/// <param name="Width">成品宽（物理像素）。</param>
/// <param name="Height">成品高（物理像素）。</param>
/// <param name="ClipboardCopied">是否已写入系统剪贴板。</param>
/// <param name="NoticeKey">提示文案词条键后缀（前端拼 `pages.screenCut.*`；宿主只回标识）。</param>
/// <param name="NoticeParams">词条占位符参数（如异常原文、保存路径）。</param>
internal sealed record ScreenCutResult(
    bool Canceled,
    string? SavedPath,
    string? PngBase64,
    int Width,
    int Height,
    bool ClipboardCopied,
    string? NoticeKey = null,
    object? NoticeParams = null);
