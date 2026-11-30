// 【模块】src/Yuandl.Services/HtmlVideo/FFmpegEncoderProbe.cs
// 【前端入口】经宿主桥接 NativeBridge.HtmlVideo 暴露 —— 前端 hostApi.htmlVideo.probe（Yuandl.Web/src/api/host.ts）
// 【调用链】页面 .vue → hostApi.htmlVideo.probe → 本文件执行 `ffmpeg -encoders` 解析可用视频编码器
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Yuandl.Services.HtmlVideo;

/// <summary>
/// 探测 ffmpeg 可用的视频编码器，并给出该机器上的推荐值。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么必须探测</b>：不同来源的 ffmpeg 编译选项差异极大。官方 essentials 构建带 <c>libx264</c>；
/// 剪映、剪映类工具自带的精简版会裁掉 <c>libx264</c>，只剩 <c>h264_mf</c>（MediaFoundation）与硬件编码器。
/// 把编码器名写死会在换机器时直接失败，且报错信息（<c>Unknown encoder</c>）对用户毫无指导意义。
/// </para>
/// <para>
/// <b>优先级</b>：<c>libx264</c>（纯 CPU、质量与兼容性最好）→ <c>h264_mf</c>（系统自带、不挑硬件）→
/// <c>h264_nvenc</c> / <c>h264_qsv</c>（依赖对应硬件，可能初始化失败）。VP9 只认 <c>libvpx-vp9</c>。
/// </para>
/// <para>
/// 结果按 ffmpeg 路径缓存：编码器列表在进程生命周期内不会变，而 <c>-encoders</c> 要起一次进程（约 100~300ms）。
/// </para>
/// </remarks>
internal static class FFmpegEncoderProbe
{
    /// <summary>
    /// 允许的 H.264 编码器，按推荐顺序排列。
    /// </summary>
    private static readonly string[] H264Order =
    [
        "libx264",
        "h264_mf",
        "h264_nvenc",
        "h264_qsv",
    ];

    /// <summary>
    /// 探测结果缓存（键为 ffmpeg 绝对路径，大小写不敏感）。
    /// </summary>
    private static readonly Dictionary<string, FFmpegVideoCapability> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 保护 <see cref="Cache"/> 的互斥锁（多任务并发探测同一路径时不重复起进程）。
    /// </summary>
    private static readonly object CacheGate = new();

    /// <summary>
    /// 探测指定 ffmpeg 的视频编码能力。
    /// </summary>
    /// <param name="ffmpegPath">ffmpeg 可执行文件绝对路径。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>编码能力快照；执行失败时返回不含任何编码器的空能力对象。</returns>
    public static async Task<FFmpegVideoCapability> ProbeAsync(string ffmpegPath, CancellationToken cancellationToken)
    {
        lock (CacheGate)
        {
            if (Cache.TryGetValue(ffmpegPath, out FFmpegVideoCapability? cached))
            {
                return cached;
            }
        }

        IReadOnlyCollection<string> all = await ListEncodersAsync(ffmpegPath, cancellationToken).ConfigureAwait(false);
        var capability = new FFmpegVideoCapability(
            H264: H264Order.Where(name => all.Contains(name, StringComparer.Ordinal)).ToArray(),
            HasVp9: all.Contains("libvpx-vp9", StringComparer.Ordinal));

        lock (CacheGate)
        {
            Cache[ffmpegPath] = capability;
        }

        return capability;
    }

    /// <summary>
    /// 执行 <c>ffmpeg -encoders</c> 并解析出全部视频编码器名。
    /// </summary>
    /// <param name="ffmpegPath">ffmpeg 可执行文件绝对路径。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>编码器名集合；进程启动失败或超时时返回空集合。</returns>
    private static async Task<IReadOnlyCollection<string>> ListEncodersAsync(
        string ffmpegPath,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            Arguments = "-hide_banner -encoders",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
        };

        var names = new HashSet<string>(StringComparer.Ordinal);

        try
        {
            using var process = new Process { StartInfo = psi };
            process.Start();

            string output = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

            foreach (string rawLine in output.Split('\n'))
            {
                string? name = ParseEncoderName(rawLine);
                if (name is not null)
                {
                    names.Add(name);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 探测失败不阻断流程：交给调用方按"无可用编码器"走错误提示
            AppLog.Warn($"[HtmlVideo] 探测 ffmpeg 编码器失败：{ex.Message}");
        }

        return names;
    }

    /// <summary>
    /// 从 <c>-encoders</c> 的一行输出中提取视频编码器名。
    /// </summary>
    /// <remarks>
    /// 行格式固定为「空格 + 6 字符标志位 + 空格 + 编码器名 + 空格 + 描述」，
    /// 标志位首字符 <c>V</c> 表示视频编码器、<c>A</c> 表示音频、<c>S</c> 表示字幕。
    /// 表头与分隔线因长度不足被判为无效行。
    /// </remarks>
    /// <param name="line">输出的一行原始文本。</param>
    /// <returns>视频编码器名；非视频编码器行返回 <see langword="null"/>。</returns>
    private static string? ParseEncoderName(string line)
    {
        string trimmed = line.Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith("Encoders:", StringComparison.Ordinal))
        {
            return null;
        }

        string[] parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || parts[0].Length != 6 || parts[0][0] != 'V')
        {
            return null;
        }

        return parts[1];
    }
}

/// <summary>
/// 一台机器上 ffmpeg 的视频编码能力快照。
/// </summary>
/// <param name="H264">可用的 H.264 编码器，按推荐顺序排列（首项即默认值）。</param>
/// <param name="HasVp9">是否带 <c>libvpx-vp9</c>（决定 WebM 输出是否可选）。</param>
internal sealed record FFmpegVideoCapability(IReadOnlyList<string> H264, bool HasVp9)
{
    /// <summary>
    /// 是否存在任何可用的 H.264 编码器。
    /// </summary>
    public bool HasH264 => H264.Count > 0;

    /// <summary>
    /// 该机器上推荐的 H.264 编码器。
    /// </summary>
    public string PreferredH264 => H264.Count > 0 ? H264[0] : string.Empty;
}
