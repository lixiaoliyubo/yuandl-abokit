// 【模块】src/Yuandl.Services/Icons/FileIconExtractor.cs
// 【前端入口】经宿主桥接 NativeBridge、NativeBridge.Icons 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Yuandl.Platform.Interop;

namespace Yuandl.Services.Icons;

/// <summary>
/// 文件 / 目录 / 进程 / 已安装软件 的图标提取。
/// </summary>
/// <remarks>
/// <para>
/// 三级提取兜底：按扩展名分派（图片直读 / <c>.ico</c> 转位图 /
/// <c>.exe</c> 取关联图标），取不到时落到兜底图。
/// </para>
/// <para>
/// 🔴 <b>为什么不返回磁盘上的 PNG 路径</b>：WebView2 页面运行在
/// <c>appassets.local</c> 虚拟主机下，<b>读不到任意本地路径</b>。故这里统一产出
/// <c>data:image/png;base64,…</c>，前端 <c>&lt;img :src&gt;</c> 直接可用。
/// </para>
/// <para>
/// <b>缓存语义</b>：按**规范化后的源路径**缓存（忽略大小写）。<b>失败结果也进缓存</b>
/// （缓存成默认图标）——进程页每次刷新都会重问同一批路径，若不缓存失败，每轮刷新都要对
/// 同一批坏路径（系统进程、已被卸载的残留路径）重走一遍 GDI+ 提取，行数一多就会明显卡。
/// </para>
/// <para>
/// <b>尺寸</b>：统一 32×32（<c>ExtractAssociatedIcon</c> / <c>SHGFI_LARGEICON</c> 的自然尺寸），
/// 页面侧按需缩放。
/// </para>
/// <para>
/// <b>线程</b>：无状态、线程安全（GDI+ 对象一次调用一次创建并释放），
/// 可从线程池并行调用（<see cref="Prefetch"/> 就是这么用的）。
/// </para>
/// </remarks>
internal static class FileIconExtractor
{
    /// <summary>
    /// 图片类扩展名——这些直接读原文件，不做重编码。
    /// </summary>
    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".gif"];

    /// <summary>
    /// 单张图标的字节上限。32×32 PNG 正常 1–4KB，超过说明源是张大图，不值得塞进桥接。
    /// </summary>
    private const int MaxIconBytes = 256 * 1024;

    /// <summary>
    /// 兜底图标：浅底 + 描边的空方格（32×32），像素级对齐前端 CSS 占位块的观感。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>为什么不是"一张真图标"</b>：试过用 <c>SHGetFileInfo + SHGFI_USEFILEATTRIBUTES</c>
    /// 取 shell 给 <c>.exe</c> 类型配的默认图标（即 Explorer 给无嵌入图标 exe 显示的那张），
    /// **实测拿不到** —— <c>hIcon</c> 为空，最终总落到手绘占位。既然如此不如直接画，
    /// 省一次必然失败的 P/Invoke，也让"提取失败"和"真取到了通用图标"在视觉上可区分
    /// （svchost / ctfmon 这类系统 exe 没有嵌入图标，Explorer 里显示的通用应用图标
    /// 会经由第三级 <see cref="FromShell"/> 正常取到，不受此影响）。
    /// <para>
    /// 🔴 不内嵌预生成的 PNG 兜底图：实测渲染出来近乎全白，用户会以为是"图挂了"。
    /// </para>
    /// <para>
    /// 实际几乎不可见：本机进程页 350 行 / 软件页 39 行，落到兜底图的都是 0 行
    /// （无图标来源的软件行走的是前端 CSS 占位块，不走这张图）。
    /// </para>
    /// </remarks>
    internal static readonly string DefaultDataUri = DrawPlaceholderDataUri();

    /// <summary>
    /// 最后的兜底：浅底 + 描边的空方格，与前端 CSS 占位块同一套观感。
    /// </summary>
    /// <returns>32×32 PNG 的 data URI；编码失败时返回空字符串。</returns>
    private static string DrawPlaceholderDataUri()
    {
        const int size = 32;
        using var bitmap = new Bitmap(size, size);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.FromArgb(255, 245, 245, 245));
            using var pen = new Pen(Color.FromArgb(255, 210, 210, 210), 1);
            graphics.DrawRectangle(pen, 1, 1, size - 3, size - 3);
        }

        return EncodePng(bitmap) ?? string.Empty;
    }

    /// <summary>
    /// 规范化路径 → 图标 data URI 的进程级缓存（键比较不区分大小写，失败结果同样缓存）。
    /// </summary>
    private static readonly ConcurrentDictionary<string, string> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 把注册表 / 进程给出的"图标来源串"规范成磁盘路径。
    /// </summary>
    /// <param name="source">原始图标来源串，可为 <c>null</c>。</param>
    /// <returns>去掉引号 / 索引后缀并展开环境变量后的路径；输入为空时返回空字符串。</returns>
    /// <remarks>
    /// 处理的三种脏写法（都来自 <c>DisplayIcon</c> / <c>ProductIcon</c>）：
    /// 带引号 <c>"C:\Program Files\A\a.exe",0</c>、裸索引 <c>C:\…\a.exe,0</c>、
    /// 带环境变量 <c>%ProgramFiles%\A\a.exe</c>。
    /// <para>
    /// 🔴 <b>不能直接 <c>Split(',')[0]</c></b>：那会把
    /// <c>C:\Program Files\Foo, Inc\app.exe</c> 这种**带逗号的目录名**截坏。
    /// 这里只在该后缀确实是一个整数索引时才截断。
    /// </para>
    /// </remarks>
    internal static string Resolve(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return string.Empty;
        }

        string path = source.Trim();

        if (path.StartsWith('"'))
        {
            int endQuote = path.IndexOf('"', 1);
            path = endQuote > 0 ? path[1..endQuote] : path.Trim('"');
        }

        int comma = path.LastIndexOf(',');
        if (comma > 0)
        {
            string tail = path[(comma + 1)..].Trim();
            if (tail.Length > 0 &&
                int.TryParse(tail, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
            {
                path = path[..comma];
            }
        }

        path = path.Trim();

        try
        {
            path = Environment.ExpandEnvironmentVariables(path);
        }
        catch
        {
            // 变量展开失败就用原串继续，交给 File.Exists 判否
        }

        return path;
    }

    /// <summary>
    /// 取图标的 data URI；任何失败都回退到 <see cref="DefaultDataUri"/>（不抛异常）。
    /// </summary>
    /// <param name="source">图标来源串（文件、目录或带索引的 <c>DisplayIcon</c> 值）。</param>
    /// <returns><c>data:image/*;base64,…</c> 字符串；无法解析或提取失败时返回兜底图。</returns>
    internal static string ToDataUri(string? source)
    {
        string path = Resolve(source);
        if (path.Length == 0)
        {
            return DefaultDataUri;
        }

        return Cache.GetOrAdd(path, static p => Extract(p));
    }

    /// <summary>
    /// 并行预热一批路径的缓存，供随后的 <see cref="ToDataUri"/> 命中。
    /// </summary>
    /// <remarks>
    /// 为什么要并行：单张图标的提取是 <c>ExtractAssociatedIcon</c>（读 PE 资源）+ 位图复制
    /// + PNG 编码，单线程约 3–6ms；进程页一次要 ~150 个，串行就是几百毫秒的空等。
    /// 并行度取 6 —— 再高收益递减，而每个并行任务都在做 GDI+ 分配。
    /// </remarks>
    /// <param name="normalizedPaths">已规范化的路径集合，空串会被忽略。</param>
    /// <param name="maxDegreeOfParallelism">并行度，默认 6。</param>
    internal static void Prefetch(IEnumerable<string> normalizedPaths, int maxDegreeOfParallelism = 6)
    {
        List<string> todo = normalizedPaths
            .Where(p => p.Length > 0 && !Cache.ContainsKey(p))
            .ToList();

        if (todo.Count == 0)
        {
            return;
        }

        Parallel.ForEach(
            todo,
            new ParallelOptions { MaxDegreeOfParallelism = maxDegreeOfParallelism },
            path => Cache.GetOrAdd(path, static p => Extract(p)));
    }

    /// <summary>
    /// 按扩展名分派提取图标；任何异常都兜底，不向外抛。
    /// </summary>
    /// <param name="path">已规范化的文件或目录绝对路径。</param>
    /// <returns>图标 data URI；文件不存在或提取失败时返回 <see cref="DefaultDataUri"/>。</returns>
    private static string Extract(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (ImageExtensions.Contains(ext))
                {
                    byte[] bytes = File.ReadAllBytes(path);
                    return bytes.Length is > 0 and <= MaxIconBytes
                        ? $"data:{MimeOf(ext)};base64,{Convert.ToBase64String(bytes)}"
                        : DefaultDataUri;
                }

                using Bitmap? bitmap = ExtractBitmap(path);
                string? encoded = bitmap is null ? null : EncodePng(bitmap);
                return encoded ?? DefaultDataUri;
            }

            // 目录没有"嵌入图标"，但 shell 关联里有
            if (Directory.Exists(path))
            {
                using Bitmap? bitmap = FromShell(path);
                string? encoded = bitmap is null ? null : EncodePng(bitmap);
                return encoded ?? DefaultDataUri;
            }

            return DefaultDataUri;
        }
        catch
        {
            // 权限不足 / PE 损坏 / GDI+ 异常 —— 一律兜底图，绝不往外抛（列表页不能因一个图标崩）
            return DefaultDataUri;
        }
    }

    /// <summary>
    /// 三级提取：关联图标 → 嵌入图标 → shell 关联图标。
    /// </summary>
    /// <param name="path">可执行文件绝对路径。</param>
    /// <returns>提取到的位图，由调用方释放；三级全部失败返回 <c>null</c>。</returns>
    private static Bitmap? ExtractBitmap(string path)
    {
        // 一级：ExtractAssociatedIcon —— 拿的是 shell 认可的主图标
        try
        {
            using Icon? associated = Icon.ExtractAssociatedIcon(path);
            if (associated is not null)
            {
                return associated.ToBitmap();
            }
        }
        catch
        {
            // 落到下一级
        }

        // 二级：ExtractIconEx —— 读 PE 里嵌入的图标资源
        try
        {
            uint count = NativeMethods.ExtractIconEx(path, 0, out IntPtr large, out IntPtr small, 1);
            if (count > 0)
            {
                // 🔴 两个句柄都要还：ExtractIconEx 一次调用会同时产出 large/small，
                // 不用哪个也必须 DestroyIcon，否则每行泄漏一个 GDI 对象。
                if (large == IntPtr.Zero)
                {
                    return FromHIcon(small, ownsHandle: true);
                }

                if (small != IntPtr.Zero)
                {
                    NativeMethods.DestroyIcon(small);
                }

                return FromHIcon(large, ownsHandle: true);
            }
        }
        catch
        {
            // 落到下一级
        }

        // 三级：SHGetFileInfo —— 走 shell 关联，覆盖 .lnk / 目录 / 无扩展名
        return FromShell(path);
    }

    /// <summary>
    /// 走 shell 文件关联取大图标（覆盖 .lnk / 目录 / 无扩展名）。
    /// </summary>
    /// <param name="path">文件或目录绝对路径。</param>
    /// <returns>位图，由调用方释放；shell 未返回图标时返回 <c>null</c>。</returns>
    private static Bitmap? FromShell(string path)
    {
        var info = new NativeMethods.SHFILEINFO();
        IntPtr result = NativeMethods.SHGetFileInfo(
            path,
            0,
            ref info,
            (uint)Marshal.SizeOf<NativeMethods.SHFILEINFO>(),
            NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_LARGEICON);

        return result == IntPtr.Zero || info.hIcon == IntPtr.Zero
            ? null
            : FromHIcon(info.hIcon, ownsHandle: true);
    }

    /// <summary>
    /// HICON → <see cref="Bitmap"/>（像素被复制出来，句柄按 <paramref name="ownsHandle"/> 归还）。
    /// </summary>
    /// <remarks>
    /// 🔴 <c>Icon.FromHandle</c> <b>不接管所有权</b>：包装对象被 Dispose 也不会销毁 HICON。
    /// 所以这里必须显式 <c>DestroyIcon</c>，且必须在 <c>ToBitmap()</c> 之后 —— 否则取到空位图。
    /// </remarks>
    /// <param name="hIcon">图标句柄。</param>
    /// <param name="ownsHandle">为 <c>true</c> 时在复制像素后销毁句柄。</param>
    /// <returns>复制出的位图，由调用方释放；句柄为空或转换失败返回 <c>null</c>。</returns>
    private static Bitmap? FromHIcon(IntPtr hIcon, bool ownsHandle)
    {
        if (hIcon == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            using Icon icon = Icon.FromHandle(hIcon);
            return icon.ToBitmap();
        }
        catch
        {
            return null;
        }
        finally
        {
            if (ownsHandle)
            {
                NativeMethods.DestroyIcon(hIcon);
            }
        }
    }

    /// <summary>
    /// 位图 → PNG data URI；编码失败或体积超限时返回 <c>null</c>（由调用方决定兜底）。
    /// </summary>
    /// <remarks>
    /// 🔴 故意返回可空而不是"失败时给 <see cref="DefaultDataUri"/>"：
    /// <see cref="DefaultDataUri"/> 自己也走这条编码（见 <c>LoadDefaultDataUri</c>），
    /// 在这里引用它会形成静态初始化递归。
    /// </remarks>
    /// <param name="bitmap">待编码的位图。</param>
    /// <returns>PNG 的 data URI；编码失败或超过 <see cref="MaxIconBytes"/> 时返回 <c>null</c>。</returns>
    private static string? EncodePng(Bitmap bitmap)
    {
        try
        {
            using var stream = new MemoryStream();
            bitmap.Save(stream, ImageFormat.Png);
            if (stream.Length is 0 or > MaxIconBytes)
            {
                return null;
            }

            // GetBuffer + 显式长度：省掉 ToArray() 的一次整块复制（图标虽小，但这是每行一次的路径）
            return "data:image/png;base64," +
                Convert.ToBase64String(stream.GetBuffer(), 0, (int)stream.Length);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 按扩展名给出图片的 MIME 类型。
    /// </summary>
    /// <param name="extension">带点的小写扩展名，如 <c>.png</c>。</param>
    /// <returns>对应 MIME 类型；未知扩展名按 <c>image/png</c> 处理。</returns>
    private static string MimeOf(string extension) => extension switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".bmp" => "image/bmp",
        ".gif" => "image/gif",
        _ => "image/png",
    };
}
