using System.Drawing;
using Yuandl.Common.Helper;
using ZXing;
using ZXing.Common;
using ZXing.QrCode.Internal;
using ZXing.Windows.Compatibility;

namespace Yuandl.DevTools.Services.Barcode;

/// <summary>
/// 二维码 / 条形码生成与识别。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么这一层在宿主而不在前端</b>：生成要控制到「像素级宽高 / 边距 / 前景背景色 / Logo 居中合成」，
/// ZXing 的 JS 版给不到 <c>System.Drawing.Bitmap</c> 这种级别的绘制控制；识别同理。
/// 更重要的是<b>一致性</b>：出图的字节序列已被 <c>tools/oracle-qrcode</c> 固化成基准，
/// 端到端可做「SHA256 逐字节比对」。
/// </para>
/// </remarks>
internal static class BarcodeHelper
{
    /// <summary>
    /// 用 ZXing 生成二维码或条形码，返回 <b>PNG 的 Base64</b>；内容为空时返回空串。
    /// </summary>
    /// <param name="content">
    /// 二维码或条形码内容。
    /// </param>
    /// <param name="format">
    /// 条码格式（QR_CODE / CODE_128 / EAN_13 …）。
    /// </param>
    /// <param name="foreground">
    /// 前景色。
    /// </param>
    /// <param name="background">
    /// 背景色。
    /// </param>
    /// <param name="width">
    /// 图片宽度，默认 240 像素。
    /// </param>
    /// <param name="height">
    /// 图片高度，默认 240 像素。
    /// </param>
    /// <param name="margin">
    /// 静区边距，默认 0。
    /// </param>
    /// <param name="level">
    /// 纠错级别；<see langword="null"/> 时不写该 Hint。
    /// </param>
    /// <param name="logoPath">
    /// Logo 图片路径；空则不带 Logo。
    /// </param>
    /// <returns>
    /// PNG 的 Base64 字符串；内容为空时为空串。
    /// </returns>
    public static string GenerateQRCode(
        string content,
        BarcodeFormat format,
        Color foreground,
        Color background,
        int width = 240,
        int height = 240,
        int margin = 0,
        ErrorCorrectionLevel? level = null,
        string? logoPath = "")
    {
        using Bitmap? image = CreateBitmap(content, format, foreground, background, width, height, margin, level, logoPath);
        return image is null ? string.Empty : BarcodeImageCodec.ToPngBase64(image);
    }

    /// <summary>
    /// 生成位图本体（<see cref="GenerateQRCode"/> 的核心）；内容为空时返回 <see langword="null"/>。
    /// </summary>
    /// <param name="content">
    /// 二维码或条形码内容。
    /// </param>
    /// <param name="format">
    /// 条码格式。
    /// </param>
    /// <param name="foreground">
    /// 前景色。
    /// </param>
    /// <param name="background">
    /// 背景色。
    /// </param>
    /// <param name="width">
    /// 图片宽度。
    /// </param>
    /// <param name="height">
    /// 图片高度。
    /// </param>
    /// <param name="margin">
    /// 静区边距。
    /// </param>
    /// <param name="level">
    /// 纠错级别；<see langword="null"/> 时不写该 Hint。
    /// </param>
    /// <param name="logoPath">
    /// Logo 图片路径。
    /// </param>
    /// <returns>
    /// 新位图（调用方负责释放）；内容为空时为 <see langword="null"/>。
    /// </returns>
    /// <remarks>
    /// <b>为什么拆出这一层</b>：宿主既要把图编码成 Base64 回给页面，又要拿到<b>实际像素尺寸</b>
    /// （ZXing 的 PLESSEY 等格式会无视请求宽度自行加宽）。若只暴露 Base64 版，
    /// 调用方就得"编码 → 再解码回来量尺寸"，1024 像素的图上这是一次实打实的浪费。
    /// <see cref="GenerateQRCode"/> 与本入口产出的字节完全一致。
    /// <para>
    /// 🔴 <b>两个已知坑</b>：
    /// <list type="number">
    /// <item><c>level != null</c> 才写 <c>ERROR_CORRECTION</c> Hint —— 这正是
    ///       <b>AZTEC 格式传纠错等级必抛 <c>InvalidCastException</c></b> 的成因
    ///       （AZTEC 编码器不接受该 Hint 的值类型），只有不传才成功。</item>
    /// <item><c>logoSize = (int)(width * 0.2)</c> 用的是<b>实际出图宽度</b>而非请求宽度，
    ///       所以下面那句"按实际出图宽算"的注释不是笔误，是真实的取值口径。</item>
    /// </list>
    /// </para>
    /// </remarks>
    public static Bitmap? CreateBitmap(
        string content,
        BarcodeFormat format,
        Color foreground,
        Color background,
        int width = 240,
        int height = 240,
        int margin = 0,
        ErrorCorrectionLevel? level = null,
        string? logoPath = "")
    {
        if (content.IsNullOrEmpty())
        {
            return null;
        }

        BarcodeWriter<Bitmap> barCodeWriter = new()
        {
            Format = format,
        };
        barCodeWriter.Options.Hints.Add(EncodeHintType.CHARACTER_SET, "UTF-8");
        if (level is not null)
        {
            barCodeWriter.Options.Hints.Add(EncodeHintType.ERROR_CORRECTION, level);
        }

        barCodeWriter.Options.Height = height;
        barCodeWriter.Options.Width = width;
        barCodeWriter.Options.Margin = margin;
        barCodeWriter.Renderer = new BitmapRenderer
        {
            Background = background,
            Foreground = foreground,
        };

        Bitmap qrCodeImage = barCodeWriter.Write(content);

        if (!string.IsNullOrEmpty(logoPath))
        {
            // 添加 Logo：20% 边长、居中绘制（含上面备注的"按实际出图宽算"怪癖）
            using Bitmap logo = new(logoPath);
            int logoSize = (int)(qrCodeImage.Width * 0.2);
            int logoX = (qrCodeImage.Width - logoSize) / 2;
            int logoY = (qrCodeImage.Height - logoSize) / 2;

            using Graphics qrGraphics = Graphics.FromImage(qrCodeImage);
            qrGraphics.DrawImage(logo, new Rectangle(logoX, logoY, logoSize, logoSize));
        }

        return qrCodeImage;
    }

    /// <summary>
    /// 解析二维码 / 条形码图片，识别不出时返回 <see langword="null"/>。
    /// </summary>
    /// <param name="image">
    /// 要解析的图像（调用方拥有所有权，本方法不释放）。
    /// </param>
    /// <returns>
    /// 识别结果；失败为 <see langword="null"/>。
    /// </returns>
    /// <remarks>
    /// 用 <c>BitmapLuminanceSource</c> 构造 <c>BarcodeReader</c>，
    /// 不加任何 <c>Options</c>（例如 <c>TryHarder</c>）。
    /// 已知限制：EAN_13 / UPC_A / UPC_E / MSI / 全透明二维码识别不出；
    /// 若日后要提升识别率，须作为独立改进项处理。
    /// </remarks>
    public static Result? ParseBarCode(Bitmap image)
    {
        var reader = new BarcodeReader<Bitmap>(bitmap => new BitmapLuminanceSource(bitmap));
        return reader.Decode(image);
    }
}
