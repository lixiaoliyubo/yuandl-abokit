using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace Yuandl.Services.Camera;

/// <summary>
/// 摄像头预览帧编码。
/// </summary>
/// <remarks>
/// <para>
/// 从宿主 <c>BarcodeImageCodec.ToJpegBase64</c> 抽出来单独成类：
/// 那个类同时引入 WPF 编码器（<c>System.Windows.Media.Imaging</c>），而本类库是**无 WPF** 的，
/// 直接把整类搬过来会违反方案 19.1 的框架约束；预览帧这条链路只需要 GDI+ 的 JPEG 编码。
/// </para>
/// </remarks>
internal static class CameraFrameEncoder
{
    /// <summary>
    /// 把位图编码为 <b>JPEG</b> 的 Base64（实时预览帧专用）。
    /// </summary>
    /// <param name="bitmap">
    /// 源位图（本方法不释放它）。
    /// </param>
    /// <returns>
    /// JPEG 的 Base64 字符串。
    /// </returns>
    /// <remarks>
    /// <para>
    /// 🔴 <b>预览帧用 JPEG 而不是 PNG，理由是可量化的</b>：
    /// 每一帧都要 Base64 过 WebView2 消息通道，而 400×400 的<b>PNG</b>照片级画面
    /// 约 200–400 KB，Base64 再 ×1.33，按 5 fps 的节奏就是约 2.5 MB/s 的字符串在
    /// 渲染进程里反复分配 —— 这个量级会造成明显的 GC 压力与预览卡顿。
    /// 同一帧用 JPEG 只有约 1/10 大小，肉眼在 400 像素的实时预览上分辨不出差别。
    /// </para>
    /// <para>
    /// 只在<b>预览帧</b>上用 JPEG。生成、识别、落盘、另存四条路仍走
    /// <c>BarcodeImageCodec.ToPngBase64</c> —— 那些路径要与 <c>tools/oracle-qrcode</c>
    /// 的基准做 SHA256 逐字节比对，必须无损。
    /// </para>
    /// </remarks>
    public static string ToJpegBase64(Bitmap bitmap)
    {
        try
        {
            // 直接在内存流里编码，避免落临时文件
            using MemoryStream memoryStream = new();
            bitmap.Save(memoryStream, ImageFormat.Jpeg);
            return Convert.ToBase64String(memoryStream.ToArray());
        }
        catch (Exception ex)
        {
            // 编码失败（位图已被释放 / GDI+ 内部错误）时返回空串：
            // 预览帧丢一帧不影响采集循环，但必须留下日志
            AppLog.Warn(ex, $"[摄像头] 预览帧编码失败：{ex.Message}");
            return string.Empty;
        }
    }
}
