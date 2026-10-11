using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Media.Imaging;

namespace Yuandl.DevTools.Services.Barcode;

/// <summary>
/// 位图编解码（§6.54，搬运旧 <c>Yuandl.Extensions.ImageHelper</c> 中本页用到的成员）。
/// </summary>
/// <remarks>
/// <para>
/// 旧 <c>ImageHelper</c> 是一个 277 行的"什么都有"工具类（含截屏、区域抓取、WPF 位图互转等），
/// 本页实际只用到 4 个成员：<c>BitmapToBase64</c> / <c>Base64ToBitmapSource</c> /
/// <c>SaveImageToFile</c> / <c>GetBitmapEncoder</c>。按搬运判据，只搬这 4 个 + 一个本页新增的
/// 「按 PNG 落盘」——其余成员各自的真实调用方在别的页面，届时由那些页面自己搬，避免造出一个
/// 谁都不用的大工具类。
/// </para>
/// <para>
/// 🔴 <b>同时引入 <c>System.Drawing</c> 与 <c>System.Windows.Media.Imaging</c></b>：
/// 前者给 ZXing 用（<see cref="Bitmap"/>），后者给 WPF 编码器用（<see cref="BitmapSource"/>）。
/// 所幸两个命名空间没有同名类型，可以直接双 <c>using</c>；日后若有人再引
/// <c>System.Windows.Media</c> 就会出现 <c>PixelFormat</c> 二义（CS0104），故此处不加。
/// </para>
/// </remarks>
internal static class BarcodeImageCodec
{
    /// <summary>把位图编码为 <b>PNG</b> 的 Base64（搬运旧 <c>ImageHelper.BitmapToBase64</c>）。</summary>
    /// <param name="bitmap">源位图（本方法不释放它）。</param>
    /// <returns>PNG 的 Base64 字符串。</returns>
    /// <remarks>
    /// PNG 是**无损**的：这是端到端「出图 SHA256 逐字节比对」能成立的前提。
    /// 若这里改成 JPEG，同一张二维码每次编码都会因量化表而略有差异，基准就失效了。
    /// </remarks>
    public static string ToPngBase64(Bitmap bitmap)
    {
        using MemoryStream memoryStream = new();
        bitmap.Save(memoryStream, ImageFormat.Png);
        return Convert.ToBase64String(memoryStream.ToArray());
    }

    /// <summary>
    /// 把位图编码为 <b>JPEG</b> 的 Base64（摄像头实时预览帧专用）。
    /// </summary>
    /// <param name="bitmap">源位图（本方法不释放它）。</param>
    /// <returns>JPEG 的 Base64 字符串。</returns>
    /// <remarks>
    /// <para>
    /// 🔴 <b>这里是唯一一处故意偏离"无损"的地方，理由是可量化的</b>：
    /// 旧版摄像头预览走的是进程内 <c>Bitmap → BitmapImage</c>（无损、零序列化）。
    /// 新架构下每一帧都要 Base64 过 WebView2 消息通道，而 400×400 的<b>PNG</b>照片级画面
    /// 约 200–400 KB，Base64 再 ×1.33，按旧版 5 fps 的节奏就是约 2.5 MB/s 的字符串在
    /// 渲染进程里反复分配 —— 这个量级会造成明显的 GC 压力与预览卡顿，反而比旧版更差。
    /// 同一帧用 JPEG 只有约 1/10 大小，肉眼在 400 像素的实时预览上分辨不出差别。
    /// </para>
    /// <para>
    /// 只在<b>预览帧</b>上用 JPEG。生成、识别、落盘、另存四条路仍走
    /// <see cref="ToPngBase64"/> —— 那些路径要与 <c>tools/oracle-qrcode</c> 的基准做
    /// SHA256 逐字节比对，必须无损。
    /// </para>
    /// </remarks>
    public static string ToJpegBase64(Bitmap bitmap)
    {
        using MemoryStream memoryStream = new();
        bitmap.Save(memoryStream, ImageFormat.Jpeg);
        return Convert.ToBase64String(memoryStream.ToArray());
    }

    /// <summary>
    /// 把 PNG 的 Base64 解码回位图（识别路径用；对应旧代码里的 <c>new Bitmap(path)</c>）。
    /// </summary>
    /// <param name="base64">Base64（容许带 <c>data:image/...;base64,</c> 前缀，前端页面常这么传）。</param>
    /// <returns>解码出的位图；调用方负责释放。</returns>
    /// <remarks>
    /// 与 <see cref="Base64ToBitmapSource"/> 的区别：这里产出 <see cref="Bitmap"/>（GDI+），
    /// ZXing 的解码器只吃这一种；WPF 那侧属于显示层，不进识别链路。
    /// </remarks>
    public static Bitmap FromBase64(string base64)
    {
        string payload = StripDataUriPrefix(base64);
        byte[] bytes = Convert.FromBase64String(payload);
        using MemoryStream stream = new(bytes);
        // 用「从流复制」而不是直接包住 stream：Bitmap 构造完成后不再依赖流，
        // 这样可以立刻释放 MemoryStream（否则大图会在 LOH 上多留一份直到 GC）。
        using Bitmap decoded = new(stream);
        return new Bitmap(decoded);
    }

    /// <summary>把 Base64 转为 WPF 位图源（搬运旧 <c>ImageHelper.Base64ToBitmapSource</c>）。</summary>
    /// <param name="base64">Base64 图像数据。</param>
    /// <remarks>
    /// <c>CacheOption = OnLoad</c> + <c>Freeze()</c> 两处都不能去掉：前者保证流可被释放，
    /// 后者让这个对象能跨线程用（宿主方法在线程池线程上被调用）。
    /// </remarks>
    public static BitmapSource Base64ToBitmapSource(string base64)
    {
        byte[] imageBytes = Convert.FromBase64String(StripDataUriPrefix(base64));
        using MemoryStream memoryStream = new(imageBytes);

        BitmapImage bitmapImage = new();
        bitmapImage.BeginInit();
        bitmapImage.StreamSource = memoryStream;
        bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
        bitmapImage.EndInit();
        bitmapImage.Freeze();

        return bitmapImage;
    }

    /// <summary>把位图存成 PNG 文件（本地图片仓库用；目录须已存在）。</summary>
    /// <param name="bitmap">源位图。</param>
    /// <param name="filePath">目标文件路径（调用方保证以 <c>.png</c> 结尾）。</param>
    /// <remarks>
    /// 直接走 <see cref="Bitmap.Save(string, ImageFormat)"/>，**不经过** WPF 编码器 ——
    /// 因为这里的目标格式已经由调用方确定是 PNG，没必要承担
    /// <see cref="GetBitmapEncoder"/> 的"按扩展名猜格式"怪癖。
    /// </remarks>
    public static void SaveBitmapToPngFile(Bitmap bitmap, string filePath)
    {
        string? directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        bitmap.Save(filePath, ImageFormat.Png);
    }

    /// <summary>
    /// 把 WPF 位图源保存到文件（搬运旧 <c>ImageHelper.SaveImageToFile</c>）。
    /// </summary>
    /// <param name="image">WPF 位图源。</param>
    /// <param name="filePath">目标路径（**扩展名决定编码格式**）。</param>
    /// <remarks>
    /// 🔴 <b>保留旧实现的编码器怪癖</b>：只有 <c>.png</c> 走 PNG，<b>其余一切扩展名（含 <c>.bmp</c>）都落成 JPEG</b>。
    /// 已验证的后果：另存为 <c>a.bmp</c> 得到的其实是 JPEG 字节（magic <c>ffd8ffe0</c>），
    /// 用图片查看器能打开、但按扩展名判格式的工具会认错。
    /// <para>
    /// 为什么不修：这里同时暴露在<b>用户可见行为</b>上（另存为对话框的默认扩展名就是 <c>*.bmp</c>），
    /// 修掉会让"迁移前后另存同一张图得到不同字节"；按项目纪律，行为差异必须登记并由用户裁决，
    /// 不能顺手改。故本方法<b>逐字复刻</b>，怪癖在 README §6.54 差异表里挂账。
    /// </para>
    /// </remarks>
    public static void SaveImageToFile(BitmapSource image, string filePath)
    {
        BitmapEncoder encoder = GetBitmapEncoder(filePath);
        encoder.Frames.Add(BitmapFrame.Create(image));

        using FileStream stream = new(filePath, FileMode.Create);
        encoder.Save(stream);
    }

    /// <summary>
    /// 按扩展名挑编码器（搬运旧 <c>ImageHelper.GetBitmapEncoder</c>，<b>怪癖见调用方备注</b>）。
    /// </summary>
    /// <param name="filePath">文件路径。</param>
    private static BitmapEncoder GetBitmapEncoder(string filePath)
    {
        string extName = Path.GetExtension(filePath).ToLowerInvariant();
        return extName.Equals(".png")
            ? new PngBitmapEncoder()
            : new JpegBitmapEncoder();
    }

    /// <summary>去掉 <c>data:image/png;base64,</c> 这类前缀（没有前缀时原样返回）。</summary>
    /// <param name="value">可能是 Data URI 的字符串。</param>
    /// <remarks>
    /// 旧 <c>Base64ToImageConverter</c> 里也有同样的处理，只是它把结果直接交给 WPF 显示；
    /// 本工程的前端一律把裸 Base64 交给宿主，但**不排除**有页面顺手带上前缀，
    /// 故在入口处统一容错 —— 成本是一次 <c>IndexOf</c>，收益是不会因为一个前缀整页报错。
    /// </remarks>
    private static string StripDataUriPrefix(string value)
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
