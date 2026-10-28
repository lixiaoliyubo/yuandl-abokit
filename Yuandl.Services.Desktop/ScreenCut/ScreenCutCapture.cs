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
/// <b>为什么走 <see cref="System.Drawing.Graphics.CopyFromScreen"/> 而不是 BitBlt</b>：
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
    public static string ToPngBase64(Bitmap bitmap) => Yuandl.Services.Barcode.BarcodeImageCodec.ToPngBase64(bitmap);

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);
}

/// <summary>
/// 一次截图会话的终态。
/// </summary>
/// <param name="Canceled">
/// 用户取消（Esc / 右键 / 工具条「退出」）。
/// </param>
/// <param name="SavedPath">
/// 走「保存」按钮时的落盘路径（此时不回填页面图片、不复制剪贴板）。
/// </param>
/// <param name="PngBase64">
/// 完成时的成品（PNG Base64）；取消为 <c>null</c>。
/// </param>
/// <param name="Width">
/// 成品宽（物理像素）。
/// </param>
/// <param name="Height">
/// 成品高（物理像素）。
/// </param>
/// <param name="ClipboardCopied">
/// 是否已写入系统剪贴板。
/// </param>
/// <param name="NoticeKey">
/// 提示文案词条键后缀（前端拼 `pages.screenCut.*`；宿主只回标识）。
/// </param>
/// <param name="NoticeParams">
/// 词条占位符参数（如异常原文、保存路径）。
/// </param>
internal sealed record ScreenCutResult(
    bool Canceled,
    string? SavedPath,
    string? PngBase64,
    int Width,
    int Height,
    bool ClipboardCopied,
    string? NoticeKey = null,
    object? NoticeParams = null);
