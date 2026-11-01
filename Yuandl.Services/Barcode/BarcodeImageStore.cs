// 【模块】Yuandl.Services/Barcode/BarcodeImageStore.cs
// 【前端入口】经宿主桥接 NativeBridge.Barcode 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Yuandl.Services.Barcode;

/// <summary>
/// 二维码 / 条形码图片的本地仓库（§6.54）。
/// </summary>
/// <remarks>
/// <para>
/// <b>它存在的原因</b>：把整张 PNG 的 <b>Base64 直接写进 <c>BarCode_Info.ImgSource</c> 不可行</b>
/// —— 该列是 <c>varchar(255)</c>，一张 240×240 的二维码 Base64 少则数百、多则数千字符，
/// 在远程库 <c>STRICT_TRANS_TABLES</c> 下必然抛 1406（Data too long）。
/// </para>
/// <para>
/// <b>处置</b>：图落本地盘，<c>ImgSource</c> 只存**相对路径**。
/// </para>
/// <para>
/// <b>为什么存相对路径而不是绝对路径</b>：远程库是<b>多机共享</b>的。
/// 存绝对路径的话，A 机写入的 <c>C:\Users\Alice\AppData\...</c> 在 B 机上会指向另一个用户的目录 ——
/// 那个路径**有可能真的存在**（于是显示出一张不相干的图）。存相对路径则最多是"文件不存在"，
/// 前端可以据此干净地回退到"按参数重生成缩略图"。安全性上也更可控（见 <see cref="TryResolve"/> 的越界检查）。
/// </para>
/// <para>
/// <b>命名用内容哈希而不是行 id</b>：用行 id 就得「先插库拿 id → 再写图 → 再 UPDATE 回填路径」，
/// 三次跨进程往返里有两次是数据库写。用 PNG 字节的 SHA-256 前 128 位做文件名则只需一次写库，
/// 且天然去重（同一张码重复生成只占一个文件）。副作用是删历史行不会删文件 ——
/// 单张 PNG 只有几 KB，且去重后总量很小，属已知取舍。
/// </para>
/// </remarks>
internal static class BarcodeImageStore
{
    /// <summary>
    /// 相对路径的前缀（入库值形如 <c>BarCode\ab12….png</c>）。
    /// </summary>
    public const string RelativePrefix = "BarCode";

    /// <summary>
    /// 入库相对路径的**基准目录**：<c>%LOCALAPPDATA%\Yuandl.DevTools</c>。
    /// </summary>
    /// <remarks>
    /// 🔴 它必须与 <see cref="Root"/> 分开：入库值自带 <c>BarCode\</c> 前缀，
    /// 所以「入库值 → 绝对路径」的基准是<b>上一层</b>目录。早期版本直接拿
    /// <see cref="Root"/> 去拼，结果解析出 <c>…\Yuandl.DevTools\BarCode\BarCode\x.png</c>
    /// —— 路径里 <c>BarCode</c> 重复，<see cref="ReadBase64"/> / <see cref="Delete"/>
    /// 对自家 <see cref="Save"/> 产出的路径<b>永远失败</b>（缩略图全部退化成"重新生成"、
    /// 删行不删文件）。由 <c>tools/verify-qrcode.mjs</c> 的「读回再存幂等」用例抓到。
    /// </remarks>
    public static string BaseDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Yuandl.DevTools");

    /// <summary>
    /// 仓库根目录：<c>%LOCALAPPDATA%\Yuandl.DevTools\BarCode</c>。
    /// </summary>
    /// <remarks>
    /// 与 WebView2 用户数据目录同级（<c>%LOCALAPPDATA%\Yuandl.DevTools\</c>，见 <c>WebViewEnvironmentProvider</c>）。
    /// </remarks>
    public static string Root { get; } = Path.Combine(BaseDir, RelativePrefix);

    /// <summary>
    /// 把 Base64（PNG）图像落盘，返回**入库用的相对路径**。
    /// </summary>
    /// <param name="imageBase64">PNG 的 Base64（可带 Data URI 前缀）。</param>
    /// <returns>形如 <c>BarCode\ab12….png</c> 的相对路径（基准目录 = <see cref="BaseDir"/>）。</returns>
    /// <exception cref="FormatException">Base64 非法。</exception>
    /// <exception cref="IOException">写盘失败（磁盘满 / 无权限）。</exception>
    /// <remarks>
    /// 名称取自**归一化后的 PNG 字节**（而不是传入的原始 Base64 字符串）：
    /// 这样"同一张图带了 / 没带 Data URI 前缀"会落到同一个文件，去重才真正生效。
    /// <para>
    /// ⚠️ 返回值自带 <see cref="RelativePrefix"/> 前缀，因此它相对的是
    /// <see cref="BaseDir"/> 而不是 <see cref="Root"/> —— 传回 <see cref="TryResolve"/>
    /// 时必须按同一基准解析（这里是早期踩过的坑，见 <see cref="BaseDir"/> 的备注）。
    /// </para>
    /// </remarks>
    public static string Save(string imageBase64)
    {
        // 借编码器完成「去前缀 → Base64 解码 → 统一转 PNG」三步，
        // 保证无论传进来的是 PNG 还是别的格式，落盘的都是同一种字节。
        using Bitmap bitmap = BarcodeImageCodec.FromBase64(imageBase64);

        byte[] pngBytes;
        using (MemoryStream buffer = new())
        {
            bitmap.Save(buffer, System.Drawing.Imaging.ImageFormat.Png);
            pngBytes = buffer.ToArray();
        }

        string name = $"{ContentHash(pngBytes)}.png";
        Directory.CreateDirectory(Root);
        string fullPath = Path.Combine(Root, name);

        // 同内容已存在就不重写：省一次盘写，也避免并发写同一文件时互相截断
        if (!File.Exists(fullPath))
        {
            using FileStream stream = new(fullPath, FileMode.Create, FileAccess.Write, FileShare.None);
            stream.Write(pngBytes, 0, pngBytes.Length);
        }

        return $"{RelativePrefix}\\{name}";
    }

    /// <summary>
    /// 把入库的相对路径解析为可读的绝对路径。
    /// </summary>
    /// <param name="stored">入库值（<c>BarCode\xxx.png</c>）。</param>
    /// <param name="fullPath">解析结果。</param>
    /// <returns>文件存在且未越界时为 <see langword="true"/>。</returns>
    /// <remarks>
    /// 🔴 <b>越界检查不能省</b>：<paramref name="stored"/> 来自数据库，而数据库是<b>共享</b>的 ——
    /// 只要有人往那一列写 <c>..\..\..\Windows\System32\config\SAM</c>，没有检查的话
    /// 这个"读图"入口就成了任意文件读取。这里要求解析后的绝对路径必须仍在 <see cref="Root"/> 之内。
    /// <para>
    /// 入参以 <see cref="BaseDir"/> 为基准解析（不是 <see cref="Root"/> —— 入库值自带
    /// <c>BarCode\</c> 前缀，见 <see cref="BaseDir"/> 的备注）；绝对路径也支持，
    /// 用于早期数据 / 手工修过库的情形，同样过越界检查。
    /// </para>
    /// </remarks>
    public static bool TryResolve(string? stored, out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(stored))
        {
            return false;
        }

        try
        {
            string candidate = Path.IsPathRooted(stored)
                ? Path.GetFullPath(stored)
                : Path.GetFullPath(Path.Combine(BaseDir, stored));

            string rootFull = Path.GetFullPath(Root);
            string rootWithSeparator = rootFull.EndsWith(Path.DirectorySeparatorChar)
                ? rootFull
                : rootFull + Path.DirectorySeparatorChar;

            if (!candidate.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!File.Exists(candidate))
            {
                return false;
            }

            fullPath = candidate;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// 按入库的相对路径读回 PNG 的 Base64；文件不存在时返回空串。
    /// </summary>
    /// <param name="stored">入库值（<c>BarCode\xxx.png</c>）。</param>
    /// <returns>PNG 的 Base64；路径非法、越界或文件不存在时返回空串。</returns>
    public static string ReadBase64(string? stored) =>
        TryResolve(stored, out string fullPath)
            ? Convert.ToBase64String(File.ReadAllBytes(fullPath))
            : string.Empty;

    /// <summary>
    /// 尽力删除一张图（历史行被删时清理；失败不抛）。
    /// </summary>
    /// <param name="stored">入库值。</param>
    /// <returns>确实删掉了为 <see langword="true"/>。</returns>
    /// <remarks>
    /// 刻意不递归、不删目录：只删 <see cref="TryResolve"/> 认可的那一个文件。
    /// </remarks>
    public static bool Delete(string? stored)
    {
        if (!TryResolve(stored, out string fullPath))
        {
            return false;
        }

        try
        {
            File.Delete(fullPath);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// 取 PNG 字节的 SHA-256 前 16 字节十六进制（32 字符文件名）。
    /// </summary>
    /// <param name="data">PNG 字节。</param>
    /// <returns>32 字符的小写十六进制哈希，用作文件名。</returns>
    /// <remarks>
    /// 取前 128 位而不是全 256 位：文件名短一半，而 128 位下随机碰撞概率可忽略
    /// （要撞需要在同一个仓库里出现约 2^64 张不同的图）。
    /// </remarks>
    private static string ContentHash(byte[] data)
    {
        byte[] hash = SHA256.HashData(data);
        var builder = new StringBuilder(32);
        for (int i = 0; i < 16; i++)
        {
            builder.Append(hash[i].ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
        }

        return builder.ToString();
    }
}
