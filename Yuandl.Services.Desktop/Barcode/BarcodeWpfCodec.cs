using System.IO;
using System.Windows.Media.Imaging;
using Yuandl.Services.Barcode;

namespace Yuandl.Services.Desktop.Barcode;

/// <summary>
/// 位图编解码（WPF 部分）。
/// </summary>
/// <remarks>
/// <para>
/// 方案第 19 条批 3：原 <c>BarcodeImageCodec</c> 同时混着 GDI+ 与 WPF 编码器，
/// 无 WPF 的那一半（<c>ToPngBase64</c> / <c>FromBase64</c> / <c>SaveBitmapToPngFile</c>）
/// 已随条码服务迁入 <c>Yuandl.Services.Barcode</c>；
/// 本类只保留 <see cref="BitmapSource"/> 相关能力（另存为图片、把 Base64 送上界面）。
/// </para>
/// <para>
/// 🔴 只引 <c>System.Windows.Media.Imaging</c>：再引 <c>System.Windows.Media</c>
/// 会出现 <c>PixelFormat</c> 二义（CS0104）。
/// </para>
/// </remarks>
internal static class BarcodeWpfCodec
{
    /// <summary>
    /// 把 Base64 转为 WPF 位图源。
    /// </summary>
    /// <param name="base64">
    /// Base64 图像数据。
    /// </param>
    /// <returns>
    /// 已冻结（可跨线程使用）的位图源。
    /// </returns>
    /// <remarks>
    /// <c>CacheOption = OnLoad</c> + <c>Freeze()</c> 两处都不能去掉：前者保证流可被释放，
    /// 后者让这个对象能跨线程用（宿主方法在线程池线程上被调用）。
    /// </remarks>
    public static BitmapSource Base64ToBitmapSource(string base64)
    {
        try
        {
            // 容忍前端顺手带上的 data URI 前缀（与 GIF/条码解码同一入口规则）
            byte[] imageBytes = Convert.FromBase64String(BarcodeImageCodec.StripDataUriPrefix(base64));
            using MemoryStream memoryStream = new(imageBytes);

            BitmapImage bitmapImage = new();
            bitmapImage.BeginInit();
            bitmapImage.StreamSource = memoryStream;
            bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
            bitmapImage.EndInit();
            bitmapImage.Freeze();

            return bitmapImage;
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, $"[条码] Base64 转 WPF 位图失败：{ex.Message}");
            throw;
        }
    }

    /// <summary>
    /// 把 WPF 位图源保存到文件。
    /// </summary>
    /// <param name="image">
    /// WPF 位图源。
    /// </param>
    /// <param name="filePath">
    /// 目标路径（**扩展名决定编码格式**）。
    /// </param>
    /// <remarks>
    /// 🔴 <b>编码器怪癖</b>：只有 <c>.png</c> 走 PNG，<b>其余一切扩展名（含 <c>.bmp</c>）都落成 JPEG</b>。
    /// 已验证的后果：另存为 <c>a.bmp</c> 得到的其实是 JPEG 字节（magic <c>ffd8ffe0</c>），
    /// 用图片查看器能打开、但按扩展名判格式的工具会认错。
    /// </remarks>
    public static void SaveImageToFile(BitmapSource image, string filePath)
    {
        try
        {
            BitmapEncoder encoder = GetBitmapEncoder(filePath);
            encoder.Frames.Add(BitmapFrame.Create(image));

            using FileStream stream = new(filePath, FileMode.Create);
            encoder.Save(stream);
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, $"[条码] 保存图片失败：{filePath}，{ex.Message}");
            throw;
        }
    }

    /// <summary>
    /// 按扩展名挑编码器（<b>怪癖见调用方备注</b>）。
    /// </summary>
    /// <param name="filePath">
    /// 文件路径。
    /// </param>
    /// <returns>
    /// 对应的编码器实例。
    /// </returns>
    private static BitmapEncoder GetBitmapEncoder(string filePath)
    {
        string extName = Path.GetExtension(filePath).ToLowerInvariant();
        return extName.Equals(".png")
            ? new PngBitmapEncoder()
            : new JpegBitmapEncoder();
    }
}
