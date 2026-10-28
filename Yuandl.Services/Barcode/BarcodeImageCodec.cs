using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace Yuandl.Services.Barcode;

/// <summary>
/// 位图编解码（GDI+ 部分，零 WPF 依赖）。
/// </summary>
/// <remarks>
/// <para>
/// 方案第 19 条批 3：原先 <c>BarcodeImageCodec</c> 里同时混着 GDI+ 与 WPF 编码器，
/// 迁入无 WPF 的 <c>Yuandl.Services</c> 必须切开 ——
/// 本类只保留 <see cref="Bitmap"/> 相关能力（ZXing 生成/识别、本地图片仓库、摄像头预览共用）；
/// WPF 侧的 <c>BitmapSource</c> 编解码留在宿主 <c>BarcodeWpfCodec</c>。
/// </para>
/// <para>
/// 两边的 <c>data:image/...;base64,</c> 前缀剥离逻辑同源，故 <see cref="StripDataUriPrefix"/>
/// 放在这里并开放给宿主（<c>InternalsVisibleTo(Yuandl.DevTools)</c>），避免重复实现。
/// </para>
/// </remarks>
internal static class BarcodeImageCodec
{
    /// <summary>
    /// 把位图编码为 <b>PNG</b> 的 Base64。
    /// </summary>
    /// <param name="bitmap">
    /// 源位图（本方法不释放它）。
    /// </param>
    /// <returns>
    /// PNG 的 Base64 字符串。
    /// </returns>
    /// <remarks>
    /// PNG 是**无损**的：这是端到端「出图 SHA256 逐字节比对」能成立的前提。
    /// 若这里改成 JPEG，同一张二维码每次编码都会因量化表而略有差异，基准就失效了。
    /// </remarks>
    public static string ToPngBase64(Bitmap bitmap)
    {
        try
        {
            // 内存流编码，避免落临时文件
            using MemoryStream memoryStream = new();
            bitmap.Save(memoryStream, ImageFormat.Png);
            return Convert.ToBase64String(memoryStream.ToArray());
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, $"[条码] PNG 编码失败：{ex.Message}");
            throw;
        }
    }

    /// <summary>
    /// 把 PNG 的 Base64 解码回位图（识别路径用）。
    /// </summary>
    /// <param name="base64">
    /// Base64（容许带 <c>data:image/...;base64,</c> 前缀，前端页面常这么传）。
    /// </param>
    /// <returns>
    /// 解码出的位图；调用方负责释放。
    /// </returns>
    /// <remarks>
    /// 与宿主 WPF 侧解码的区别：这里产出 <see cref="Bitmap"/>（GDI+），
    /// ZXing 的解码器只吃这一种；WPF 那侧属于显示层，不进识别链路。
    /// </remarks>
    public static Bitmap FromBase64(string base64)
    {
        try
        {
            string payload = StripDataUriPrefix(base64);
            byte[] bytes = Convert.FromBase64String(payload);
            using MemoryStream stream = new(bytes);
            // 用「从流复制」而不是直接包住 stream：Bitmap 构造完成后不再依赖流，
            // 这样可以立刻释放 MemoryStream（否则大图会在 LOH 上多留一份直到 GC）。
            using Bitmap decoded = new(stream);
            return new Bitmap(decoded);
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, $"[条码] Base64 解码失败：{ex.Message}");
            throw;
        }
    }

    /// <summary>
    /// 把位图存成 PNG 文件（本地图片仓库用；目录须已存在）。
    /// </summary>
    /// <param name="bitmap">
    /// 源位图。
    /// </param>
    /// <param name="filePath">
    /// 目标文件路径（调用方保证以 <c>.png</c> 结尾）。
    /// </param>
    /// <remarks>
    /// 直接走 <see cref="Bitmap.Save(string, ImageFormat)"/>，**不经过** WPF 编码器 ——
    /// 因为这里的目标格式已经由调用方确定是 PNG，没必要承担「按扩展名猜格式」的怪癖。
    /// </remarks>
    public static void SaveBitmapToPngFile(Bitmap bitmap, string filePath)
    {
        try
        {
            // 目标目录可能还没建（首次落盘）
            string? directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            bitmap.Save(filePath, ImageFormat.Png);
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, $"[条码] 保存 PNG 失败：{filePath}，{ex.Message}");
            throw;
        }
    }

    /// <summary>
    /// 去掉 <c>data:image/png;base64,</c> 这类前缀（没有前缀时原样返回）。
    /// </summary>
    /// <param name="value">
    /// 可能是 Data URI 的字符串。
    /// </param>
    /// <returns>
    /// 纯 Base64 载荷。
    /// </returns>
    /// <remarks>
    /// 前端页面常把裸 Base64 交给宿主，但**不排除**有页面顺手带上前缀，
    /// 故在入口处统一容错 —— 成本是一次 <c>IndexOf</c>，收益是不会因为一个前缀整页报错。
    /// </remarks>
    internal static string StripDataUriPrefix(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        int comma = value.IndexOf(',');
        return value.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 0
            ? value[(comma + 1)..]
            : value;
    }
}
