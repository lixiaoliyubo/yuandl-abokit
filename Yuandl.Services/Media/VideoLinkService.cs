// 【模块】Yuandl.Services/Media/VideoLinkService.cs
// 【前端入口】经宿主桥接 NativeBridge.Video 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.IO;
using System.Text.Json;
using Yuandl.Services.Common;
using Yuandl.Services.SystemInfo;

namespace Yuandl.Services.Media;

/// <summary>
/// 一条可播放/下载的直链格式（yt-dlp <c>formats[]</c> 条目的精简投影）。
/// </summary>
/// <param name="FormatId">yt-dlp 的格式 id（如 <c>137</c> / <c>bv*+ba</c>）。</param>
/// <param name="Ext">容器扩展名（mp4 / webm / m4a …）。</param>
/// <param name="Url">直链（有时效性，几小时到几天不等）。</param>
/// <param name="Width">视频宽（纯音频为空）。</param>
/// <param name="Height">视频高（纯音频为空；常作为「清晰度」排序键）。</param>
/// <param name="Fps">帧率（空或 0 表示不适用）。</param>
/// <param name="Vcodec">视频编码（<c>none</c> 表示纯音频）。</param>
/// <param name="Acodec">音频编码（<c>none</c> 表示纯视频）。</param>
/// <param name="Filesize">精确字节数（平台未报为空）。</param>
/// <param name="FilesizeApprox">估算字节数（精确值缺失时的候选）。</param>
/// <param name="Tbr">总码率 kbps。</param>
/// <param name="FormatNote">平台自述清晰度（如 <c>1080p</c> / <c>hd720</c>）。</param>
/// <param name="Protocol">传输协议（https / m3u8_native / dash …）。</param>
public sealed record VideoLinkFormat(
    string FormatId,
    string Ext,
    string Url,
    int? Width,
    int? Height,
    double? Fps,
    string Vcodec,
    string Acodec,
    long? Filesize,
    long? FilesizeApprox,
    double? Tbr,
    string FormatNote,
    string Protocol);

/// <summary>
/// 一次视频直链解析的完整结果（yt-dlp <c>--dump-json</c> 顶层字段的精简投影）。
/// </summary>
/// <param name="RequestedUrl">用户输入的原始链接。</param>
/// <param name="WebpageUrl">规范化的页面地址。</param>
/// <param name="Title">视频标题。</param>
/// <param name="Uploader">上传者 / 频道名（可能为空）。</param>
/// <param name="DurationSeconds">时长秒（直播为空）。</param>
/// <param name="Thumbnail">封面图直链。</param>
/// <param name="Extractor">来源引擎标识（如 <c>bilibili</c> / <c>youtube</c>）。</param>
/// <param name="IsLive">是否直播流（直播无固定时长与大小）。</param>
/// <param name="Formats">全部可用格式（未过滤，前端排序展示）。</param>
/// <param name="ElapsedMs">解析耗时（含 yt-dlp 进程启动与网络请求）。</param>
public sealed record VideoLinkInfo(
    string RequestedUrl,
    string WebpageUrl,
    string Title,
    string Uploader,
    double? DurationSeconds,
    string Thumbnail,
    string Extractor,
    bool IsLive,
    IReadOnlyList<VideoLinkFormat> Formats,
    long ElapsedMs);

/// <summary>
/// 全平台视频直链解析（#8 方案 C）—— 只解析直链展示，**不提供任何下载能力**。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么不自己写各平台的解析器</b>：参考仓库走的是逆向私有加密接口（密钥硬编码），
/// 合规与稳定性都不可接受（详见方案 2.8）；yt-dlp 是公开维护的解析器集合，
/// <c>--dump-json</c> 只读元数据与直链，零上传、零下载。
/// </para>
/// <para>
/// <b>进程模型</b>：一次解析 = 一个 yt-dlp 子进程（<c>--dump-json --no-playlist</c>），
/// stdout 是单行 JSON（最大按 32MB 截断）。取消令牌触发时
/// <see cref="System.Diagnostics.Process.Kill(bool)"/> 杀整棵进程树
/// （yt-dlp 可能 spawn ffmpeg 探测合并格式）。
/// </para>
/// </remarks>
public static class VideoLinkService
{
    /// <summary>
    /// stdout 读取上限（32MB）—— dump-json 正常在几 MB 内，超限视为异常输出。
    /// </summary>
    private const int MaxStdoutBytes = 32 * 1024 * 1024;

    /// <summary>
    /// 单次解析硬超时（毫秒）—— 大站慢链路放宽到 150s，超时强杀进程树。
    /// </summary>
    private const int ParseTimeoutMs = 150_000;

    /// <summary>
    /// 返回给前端的格式条数上限（长列表截断，防止表格卡顿）。
    /// </summary>
    private const int MaxFormats = 300;

    /// <summary>
    /// 抖音原生解析整体重试次数（含首次）—— 覆盖 ttwid 注册瞬态失败与分享页反爬空壳。
    /// </summary>
    private const int DouyinRetryCount = 3;

    /// <summary>
    /// 抖音原生解析两次重试之间的间隔（毫秒）—— 给注册接口与反爬判定留恢复窗口。
    /// </summary>
    private const int DouyinRetryDelayMs = 1_200;

    /// <summary>
    /// 解析一条视频链接的全部可用直链（yt-dlp <c>--dump-json</c>，只读元数据）。
    /// </summary>
    /// <param name="url">视频页面链接（http/https）。</param>
    /// <param name="ytDlpPathOverride">用户自填的 yt-dlp.exe 完整路径（空则走依赖注册表解析）。</param>
    /// <param name="token">取消令牌（域内单任务，见 <see cref="CancelableJobRegistry"/>）。</param>
    /// <returns>标题 / 封面 / 全部格式直链。</returns>
    /// <exception cref="InvalidOperationException">yt-dlp 未安装、链接非法、解析失败或超时。</exception>
    public static async Task<VideoLinkInfo> ParseAsync(string url, string? ytDlpPathOverride, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != "http" && uri.Scheme != "https"))
        {
            throw new InvalidOperationException("链接格式不正确：需要 http/https 开头的完整地址");
        }

        // 抖音系优先走原生分享页解析：yt-dlp 的抖音提取器固定要求「新鲜 cookie」，
        // 而浏览器 cookie 抽取在新版 Chrome（App-Bound 加密）与运行中的 Edge（库被占用）上
        // 基本拿不到，直接跑 yt-dlp 只会稳定失败。原生路径失败时才回落 yt-dlp。
        // 🔴 原生链路有瞬态失败（ttwid 注册接口偶发不回 Cookie、分享页偶发反爬空壳、
        //    冷连接首请求偶发超时——2026-11-14 用户实测「第一次解析必失败，第二次才成功」），
        //    必须整体重试后再判定，不能一次异常就放弃。
        string? douyinError = null;
        if (DouyinLinkService.IsDouyinUrl(url))
        {
            Exception? lastDouyinError = null;
            for (int attempt = 1; attempt <= DouyinRetryCount; attempt++)
            {
                try
                {
                    return await DouyinLinkService.ParseAsync(url.Trim(), token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lastDouyinError = ex;
                    if (attempt < DouyinRetryCount)
                    {
                        await Task.Delay(DouyinRetryDelayMs, token).ConfigureAwait(false);
                    }
                }
            }

            douyinError = lastDouyinError?.Message;
        }

        try
        {
            return await ParseWithYtDlpAsync(url, ytDlpPathOverride, token).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex) when (douyinError is not null)
        {
            throw new InvalidOperationException(
                $"抖音解析失败：{douyinError}；yt-dlp 兜底也失败：{ex.Message}",
                ex);
        }
    }

    /// <summary>
    /// 用 yt-dlp 子进程解析（非抖音站点的通用路径，也是抖音原生解析失败后的兜底）。
    /// </summary>
    /// <param name="url">已校验过的视频页面链接。</param>
    /// <param name="ytDlpPathOverride">用户自填的 yt-dlp.exe 完整路径（空则走依赖注册表）。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>标题 / 封面 / 全部格式直链。</returns>
    /// <exception cref="InvalidOperationException">yt-dlp 未安装、解析失败或超时。</exception>
    private static async Task<VideoLinkInfo> ParseWithYtDlpAsync(string url, string? ytDlpPathOverride, CancellationToken token)
    {
        string exePath = ResolveExe(ytDlpPathOverride);

        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = exePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        // ArgumentList 逐项传参：url 里的 & ? 等不再需要外壳转义
        psi.ArgumentList.Add("--dump-json");
        psi.ArgumentList.Add("--no-playlist");
        psi.ArgumentList.Add("--no-warnings");
        psi.ArgumentList.Add("--no-progress");
        psi.ArgumentList.Add(url.Trim());

        long start = Environment.TickCount64;
        using var process = new System.Diagnostics.Process { StartInfo = psi };
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeoutCts.CancelAfter(ParseTimeoutMs);

        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"无法启动 yt-dlp（{exePath}）：{ex.Message}", ex);
        }

        // stdout / stderr 并行读：不并行会因管道写满互相卡死
        Task<string> stdoutTask = ReadStreamAsync(process.StandardOutput.BaseStream, token);
        Task<string> stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);

        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            string stdout = await stdoutTask.ConfigureAwait(false);
            string stderr = (await stderrTask.ConfigureAwait(false)).Trim();

            token.ThrowIfCancellationRequested();

            if (process.ExitCode != 0)
            {
                // yt-dlp 的错误信息在 stderr；取末尾几行足够定位（ERROR: ...）
                string tail = string.Join("\n", stderr.Split('\n').Where(l => l.Length > 0).TakeLast(6));
                throw new InvalidOperationException(string.IsNullOrEmpty(tail)
                    ? $"yt-dlp 退出码 {process.ExitCode}，无错误输出"
                    : tail);
            }

            VideoLinkInfo info = ParseDumpJson(stdout, url);
            return info with { ElapsedMs = Environment.TickCount64 - start };
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new InvalidOperationException($"解析超时（{ParseTimeoutMs / 1000}s），已终止 yt-dlp 进程");
        }
        finally
        {
            // 超时 / 取消路径：进程树可能还活着（yt-dlp 会 spawn ffmpeg），必须强杀
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); } catch { /* 已退出则忽略 */ }
            }
        }
    }

    /// <summary>
    /// 解析 yt-dlp 的 <c>--dump-json</c> 单行 JSON 为精简 DTO。
    /// </summary>
    /// <param name="stdout">进程标准输出（单行 JSON；多行时取最后一行非空行）。</param>
    /// <param name="requestedUrl">用户原始输入（用于回显）。</param>
    /// <returns>精简结果（格式按高度降序、无高度按码率降序）。</returns>
    private static VideoLinkInfo ParseDumpJson(string stdout, string requestedUrl)
    {
        // 某些版本会先打少量进度行；--dump-json 的 JSON 恒为最后一行非空输出
        string json = stdout.Split('\n').LastOrDefault(l => l.Trim().StartsWith('{'))?.Trim() ?? string.Empty;
        if (json.Length == 0)
        {
            throw new InvalidOperationException("yt-dlp 未返回解析结果（输出为空）");
        }

        using JsonDocument doc = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
        });
        JsonElement root = doc.RootElement;

        List<VideoLinkFormat> formats = [];
        if (root.TryGetProperty("formats", out JsonElement fmts) && fmts.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement f in fmts.EnumerateArray())
            {
                // 无 url 的格式（如合并占位条目 bv*+ba）不进列表
                if (!TryGetString(f, "url", out string? fmtUrl) || string.IsNullOrEmpty(fmtUrl))
                {
                    continue;
                }

                formats.Add(new VideoLinkFormat(
                    TryGetString(f, "format_id", out string? fid) ? fid ?? string.Empty : string.Empty,
                    TryGetString(f, "ext", out string? ext) ? ext ?? string.Empty : string.Empty,
                    fmtUrl,
                    TryGetInt(f, "width"),
                    TryGetInt(f, "height"),
                    TryGetDouble(f, "fps"),
                    TryGetString(f, "vcodec", out string? v) ? v ?? string.Empty : string.Empty,
                    TryGetString(f, "acodec", out string? a) ? a ?? string.Empty : string.Empty,
                    TryGetLong(f, "filesize") ?? TryGetLong(f, "filesize_approx"),
                    TryGetLong(f, "filesize_approx"),
                    TryGetDouble(f, "tbr"),
                    TryGetString(f, "format_note", out string? note) ? note ?? string.Empty : string.Empty,
                    TryGetString(f, "protocol", out string? proto) ? proto ?? string.Empty : string.Empty));
                if (formats.Count >= MaxFormats)
                {
                    break;
                }
            }
        }

        // 单直链站点（无 formats[]）：顶层 url 就是唯一的直链
        if (formats.Count == 0 && TryGetString(root, "url", out string? topUrl) && !string.IsNullOrEmpty(topUrl))
        {
            formats.Add(new VideoLinkFormat(
                "default",
                TryGetString(root, "ext", out string? ext) ? ext ?? string.Empty : "mp4",
                topUrl, null, null, null,
                TryGetString(root, "vcodec", out string? v) ? v ?? string.Empty : string.Empty,
                TryGetString(root, "acodec", out string? a) ? a ?? string.Empty : string.Empty,
                TryGetLong(root, "filesize"), TryGetLong(root, "filesize_approx"),
                TryGetDouble(root, "tbr"), string.Empty, "https"));
        }

        // 清晰度降序（无高度按码率），同清晰度码率高的在前
        formats.Sort((x, y) =>
        {
            int byHeight = (y.Height ?? 0).CompareTo(x.Height ?? 0);
            if (byHeight != 0)
            {
                return byHeight;
            }

            return (y.Tbr ?? 0).CompareTo(x.Tbr ?? 0);
        });

        string webpageUrl = TryGetString(root, "webpage_url", out string? wp) ? wp ?? requestedUrl : requestedUrl;
        return new VideoLinkInfo(
            requestedUrl,
            webpageUrl,
            TryGetString(root, "title", out string? title) ? title ?? string.Empty : string.Empty,
            TryGetString(root, "uploader", out string? up) ? up ?? string.Empty : string.Empty,
            TryGetDouble(root, "duration"),
            TryGetString(root, "thumbnail", out string? th) ? th ?? string.Empty : string.Empty,
            TryGetString(root, "extractor_key", out string? ex)
                ? ex ?? string.Empty
                : TryGetString(root, "extractor", out string? ex2) ? ex2 ?? string.Empty : string.Empty,
            TryGetBool(root, "is_live"),
            formats,
            0);
    }

    /// <summary>
    /// 解析 yt-dlp 可执行文件路径：配置页「工具路径」（<c>YtDlp</c> 段）优先，
    /// 其次用户调用方自填（须存在），最后走依赖注册表（PATH + 已知目录）。
    /// </summary>
    /// <param name="overridePath">调用方自填路径（可空）。</param>
    /// <returns>完整路径。</returns>
    /// <exception cref="InvalidOperationException">配置 / 自填路径不存在或依赖未安装。</exception>
    private static string ResolveExe(string? overridePath)
    {
        string? configured = ReadConfiguredPath();
        if (!string.IsNullOrWhiteSpace(configured))
        {
            if (!File.Exists(configured))
            {
                throw new InvalidOperationException($"设置页配置的 yt-dlp 路径不存在：{configured}");
            }

            return configured;
        }

        string trimmed = overridePath?.Trim() ?? string.Empty;
        if (trimmed.Length > 0)
        {
            if (!File.Exists(trimmed))
            {
                throw new InvalidOperationException($"自填的 yt-dlp 路径不存在：{trimmed}");
            }

            return trimmed;
        }

        string? resolved = DependencyRegistry.ResolveExecutablePath("yt-dlp");
        return resolved
            ?? throw new InvalidOperationException("未找到 yt-dlp：请在设置页「工具路径」配置，或通过依赖引导安装");
    }

    /// <summary>
    /// 从用户配置读 <c>YtDlp</c> 段的路径（兼容 <c>{ "Path": … }</c> 与裸字符串两种写法）。
    /// </summary>
    /// <returns>路径原文；段缺失为 <see langword="null"/>。</returns>
    private static string? ReadConfiguredPath()
    {
        System.Text.Json.Nodes.JsonNode? raw =
            Yuandl.Services.Config.AppSettingsStore.ReadTree()["YtDlp"];
        System.Text.Json.Nodes.JsonObject? obj = raw as System.Text.Json.Nodes.JsonObject;
        return obj?["Path"]?.ToString() ?? (raw as System.Text.Json.Nodes.JsonValue)?.ToString();
    }

    /// <summary>
    /// 给兄弟服务（<see cref="VideoLinkDownloadService"/> 的 yt-dlp 回落下载）复用的 yt-dlp 路径解析。
    /// </summary>
    /// <param name="overridePath">用户自填路径（可空）。</param>
    /// <returns>完整路径。</returns>
    /// <exception cref="InvalidOperationException">路径不存在或依赖未安装。</exception>
    internal static string ResolveYtDlpPath(string? overridePath) => ResolveExe(overridePath);

    /// <summary>
    /// 流式读取流内容（UTF-8），带 32MB 上限与取消支持。
    /// </summary>
    /// <param name="stream">目标流。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>全文文本。</returns>
    private static async Task<string> ReadStreamAsync(Stream stream, CancellationToken token)
    {
        using var ms = new MemoryStream();
        byte[] buffer = new byte[64 * 1024];
        while (await stream.ReadAsync(buffer, token).ConfigureAwait(false) is int read && read > 0)
        {
            ms.Write(buffer, 0, read);
            if (ms.Length > MaxStdoutBytes)
            {
                throw new InvalidOperationException("yt-dlp 输出超过 32MB 上限，已中止");
            }
        }

        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>
    /// 安全取字符串属性（缺失 / 类型不符返回 false）。
    /// </summary>
    /// <param name="e">源 JSON 元素。</param>
    /// <param name="name">属性名。</param>
    /// <param name="value">取到的字符串；失败时为 <c>null</c>。</param>
    /// <returns>属性存在且为字符串时为 <c>true</c>。</returns>
    private static bool TryGetString(JsonElement e, string name, out string? value)
    {
        value = null;
        return e.TryGetProperty(name, out JsonElement p)
            && p.ValueKind == JsonValueKind.String
            && (value = p.GetString()) is not null;
    }

    /// <summary>
    /// 安全取 int? 属性（JSON 数字统一按 double 取再截断）。
    /// </summary>
    /// <param name="e">源 JSON 元素。</param>
    /// <param name="name">属性名。</param>
    /// <returns>截断后的整数；属性缺失或非数字时为 <c>null</c>。</returns>
    private static int? TryGetInt(JsonElement e, string name) =>
        TryGetDouble(e, name) is double d ? (int)d : null;

    /// <summary>
    /// 安全取 long? 属性（超界视为缺失）。
    /// </summary>
    /// <param name="e">源 JSON 元素。</param>
    /// <param name="name">属性名。</param>
    /// <returns>长整数值；属性缺失、非数字或超出范围时为 <c>null</c>。</returns>
    private static long? TryGetLong(JsonElement e, string name) =>
        TryGetDouble(e, name) is double d && d is >= long.MinValue and <= long.MaxValue ? (long)d : null;

    /// <summary>
    /// 安全取 double? 属性（缺失 / null / 类型不符返回 null）。
    /// </summary>
    /// <param name="e">源 JSON 元素。</param>
    /// <param name="name">属性名。</param>
    /// <returns>浮点值；属性缺失或非数字时为 <c>null</c>。</returns>
    private static double? TryGetDouble(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out JsonElement p) || p.ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        return p.TryGetDouble(out double d) ? d : null;
    }

    /// <summary>
    /// 安全取 bool 属性（缺失返回 false）。
    /// </summary>
    /// <param name="e">源 JSON 元素。</param>
    /// <param name="name">属性名。</param>
    /// <returns>属性存在且为 <c>true</c> 时为 <c>true</c>，其余情况为 <c>false</c>。</returns>
    private static bool TryGetBool(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement p) && p.ValueKind == JsonValueKind.True;
}
