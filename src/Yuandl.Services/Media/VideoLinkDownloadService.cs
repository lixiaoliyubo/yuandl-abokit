// 【模块】src/Yuandl.Services/Media/VideoLinkDownloadService.cs
// 【性质】业务服务层（视频直链解析页的「下载」：https 直链流式落盘 + m3u8/DASH/分离流回落 yt-dlp，进度经桥接事件回推）
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Yuandl.Common.Bridge;

namespace Yuandl.Services.Media;

/// <summary>
/// 视频直链下载 —— 把解析出的直链落盘到用户「下载」目录，进度经 <see cref="IBridgeEventPublisher"/> 实时回推。
/// </summary>
/// <remarks>
/// <para>
/// <b>两条下载路径</b>：单文件直链（抖音 / B 站 flv 等，protocol=https 且音视频合一）
/// 走 <see cref="HttpFileDownloader"/> 流式写盘（支持续传）；m3u8 / DASH 分离流
/// （纯视频轨或 HLS 切片）HttpClient 直接下会得到坏文件，回落 yt-dlp 子进程
/// （<c>-f &lt;formatId&gt;</c> 自动挑配对音轨并调 ffmpeg 合并）。
/// </para>
/// <para>
/// <b>进度</b>：直链路径按字节回调（200ms 节流）；yt-dlp 路径解析
/// <c>[download]  45.6%</c> 行。终态（Completed/Canceled/Failed）由桥接层负责发布。
/// </para>
/// </remarks>
public static class VideoLinkDownloadService
{
    /// <summary>
    /// 直链路径进度回推的最小间隔（毫秒）—— 高频回调会淹没桥接消息通道。
    /// </summary>
    private const int ProgressThrottleMs = 200;

    /// <summary>
    /// 文件名最大长度（截断标题，防超长路径）。
    /// </summary>
    private const int MaxFileNameLength = 80;

    /// <summary>
    /// <see cref="DownloadAsync"/> 的入参。
    /// </summary>
    /// <param name="Url">媒体直链（有时效性）。</param>
    /// <param name="Ext">容器扩展名（mp4 / webm / m4a …）。</param>
    /// <param name="Title">视频标题（用于命名保存文件）。</param>
    /// <param name="FormatNote">清晰度标签（拼进文件名，可空）。</param>
    /// <param name="WebpageUrl">视频页面地址（yt-dlp 回落路径必需）。</param>
    /// <param name="FormatId">yt-dlp 格式 Id（yt-dlp 回落路径必需）。</param>
    /// <param name="Mode">下载模式：<c>direct</c> = 直链流式；<c>ytdlp</c> = yt-dlp 子进程。</param>
    /// <param name="YtDlpPath">用户自填的 yt-dlp.exe 路径（空则走配置 / 依赖注册表）。</param>
    public sealed record DownloadInput(
        string Url,
        string Ext,
        string Title,
        string? FormatNote,
        string? WebpageUrl,
        string? FormatId,
        string Mode,
        string? YtDlpPath);

    /// <summary>
    /// 计算保存路径（「下载」目录 + 净化后的标题 + 清晰度 + 扩展名）。
    /// </summary>
    /// <param name="input">下载入参。</param>
    /// <returns>目标文件绝对路径（不含 .part 后缀）。</returns>
    public static string SuggestSavePath(DownloadInput input)
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads");
        Directory.CreateDirectory(dir);

        string stem = SanitizeFileName(input.Title);
        if (!string.IsNullOrWhiteSpace(input.FormatNote))
        {
            stem = $"{stem}_{SanitizeFileName(input.FormatNote)}";
        }

        string ext = SanitizeExt(input.Ext);
        string candidate = Path.Combine(dir, $"{stem}.{ext}");
        // 同名文件不覆盖：追加序号
        int index = 1;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(dir, $"{stem} ({index++}).{ext}");
        }

        return candidate;
    }

    /// <summary>
    /// 执行一次下载（长耗时，桥接层放后台线程；进度/终态全部走消息回推）。
    /// </summary>
    /// <param name="input">下载入参。</param>
    /// <param name="eventHub">消息通道（进度回推）。</param>
    /// <param name="taskId">任务 Id（与终态消息对行）。</param>
    /// <param name="token">取消令牌（<see cref="Yuandl.Services.Common.CancelableJobRegistry"/> 域）。</param>
    /// <returns>最终文件绝对路径。</returns>
    /// <exception cref="InvalidOperationException">直链失效 / yt-dlp 未装 / 下载失败。</exception>
    public static async Task<string> DownloadAsync(DownloadInput input, IBridgeEventPublisher eventHub, string taskId, CancellationToken token)
    {
        if (string.Equals(input.Mode, "ytdlp", StringComparison.OrdinalIgnoreCase))
        {
            return await DownloadWithYtDlpAsync(input, eventHub, taskId, token).ConfigureAwait(false);
        }

        return await DownloadDirectAsync(input, eventHub, taskId, token).ConfigureAwait(false);
    }

    /// <summary>
    /// 直链流式下载（HttpClient + Range 续传），进度按字节回推。
    /// </summary>
    /// <param name="input">下载入参。</param>
    /// <param name="eventHub">消息通道。</param>
    /// <param name="taskId">任务 Id。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>最终文件绝对路径。</returns>
    private static async Task<string> DownloadDirectAsync(DownloadInput input, IBridgeEventPublisher eventHub, string taskId, CancellationToken token)
    {
        string savePath = SuggestSavePath(input);
        string partPath = savePath + ".part";

        PublishProgress(eventHub, taskId, 0, 0, -1, 0);
        long lastPublishTick = Environment.TickCount64;
        long lastReceived = 0;

        await HttpFileDownloader.DownloadAsync(
            input.Url,
            partPath,
            (received, total) =>
            {
                long now = Environment.TickCount64;
                bool totalKnown = total > 0;
                bool reachedEnd = totalKnown && received >= total;
                // 收尾一帧必须发（把进度顶满），其余按 200ms 节流
                if (now - lastPublishTick < ProgressThrottleMs && !reachedEnd)
                {
                    return;
                }

                long tickSpan = Math.Max(now - lastPublishTick, 1);
                double speed = (received - lastReceived) * 1000.0 / tickSpan;
                lastPublishTick = now;
                lastReceived = received;
                PublishProgress(eventHub, taskId, received, total, speed, total > 0 ? (int)(received * 100 / total) : 0);
            },
            token).ConfigureAwait(false);

        File.Move(partPath, savePath, overwrite: true);
        return savePath;
    }

    /// <summary>
    /// yt-dlp 回落下载（m3u8 / DASH / 分离流），解析 <c>[download]</c> 行回推进度。
    /// </summary>
    /// <param name="input">下载入参（须有 WebpageUrl + FormatId）。</param>
    /// <param name="eventHub">消息通道。</param>
    /// <param name="taskId">任务 Id。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>最终文件绝对路径（按输出名模式匹配得到）。</returns>
    /// <exception cref="InvalidOperationException">WebpageUrl/FormatId 缺失、yt-dlp 未装或下载失败。</exception>
    private static async Task<string> DownloadWithYtDlpAsync(DownloadInput input, IBridgeEventPublisher eventHub, string taskId, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(input.WebpageUrl) || string.IsNullOrWhiteSpace(input.FormatId))
        {
            throw new InvalidOperationException("该格式需要 yt-dlp 下载，但缺少页面地址或格式 Id，请重新解析后再试");
        }

        string exePath = VideoLinkService.ResolveYtDlpPath(input.YtDlpPath);
        string savePath = SuggestSavePath(input);
        string stem = Path.GetFileNameWithoutExtension(savePath);
        string dir = Path.GetDirectoryName(savePath)!;
        // yt-dlp 按模板挑容器扩展（合并后可能是 mkv），交给 %(ext)s 决定
        string outputPattern = Path.Combine(dir, stem + ".%(ext)s");

        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        psi.ArgumentList.Add("--newline");
        psi.ArgumentList.Add("--no-playlist");
        psi.ArgumentList.Add("--no-warnings");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add(input.FormatId);
        psi.ArgumentList.Add("-o");
        psi.ArgumentList.Add(outputPattern);
        psi.ArgumentList.Add(input.WebpageUrl);

        using var process = new Process { StartInfo = psi };
        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"无法启动 yt-dlp（{exePath}）：{ex.Message}", ex);
        }

        _ = PumpStdoutAsync(process, taskId, eventHub, token);
        Task<string> stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);

        try
        {
            await process.WaitForExitAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
            {
                string tail = string.Join("\n", (await stderrTask.ConfigureAwait(false))
                    .Split('\n').Where(l => l.Length > 0).TakeLast(4));
                throw new InvalidOperationException(
                    string.IsNullOrEmpty(tail) ? $"yt-dlp 退出码 {process.ExitCode}" : tail);
            }

            string? finalPath = Directory.GetFiles(dir, stem + ".*")
                .FirstOrDefault(f => !f.EndsWith(".part", StringComparison.Ordinal));
            return finalPath ?? savePath;
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); } catch { /* 已退出则忽略 */ }
            }
        }
    }

    /// <summary>
    /// 后台泵 yt-dlp 的 stdout，解析 <c>[download]  45.6%</c> 进度行并回推。
    /// </summary>
    /// <param name="process">yt-dlp 进程。</param>
    /// <param name="taskId">任务 Id。</param>
    /// <param name="eventHub">消息通道。</param>
    /// <param name="token">取消令牌。</param>
    private static async Task PumpStdoutAsync(Process process, string taskId, IBridgeEventPublisher eventHub, CancellationToken token)
    {
        try
        {
            var buffer = new char[512];
            var pending = new System.Text.StringBuilder();
            while (!token.IsCancellationRequested)
            {
                int read = await process.StandardOutput.ReadAsync(buffer, token).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                pending.Append(buffer, 0, read);
                // --newline 模式进度行以 \r 或 \n 结尾；逐行抠 [download] 百分比
                string text = pending.ToString();
                int cut;
                while ((cut = text.IndexOfAny(['\r', '\n'])) >= 0)
                {
                    string line = text[..cut].Trim();
                    text = text[(cut + 1)..];
                    Match match = Regex.Match(line, @"\[download\]\s+([\d.]+)%");
                    if (match.Success && double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double percent))
                    {
                        PublishProgress(eventHub, taskId, 0, -1, 0, Math.Clamp((int)percent, 0, 99));
                    }
                }

                pending.Clear();
                pending.Append(text);
            }
        }
        catch (OperationCanceledException)
        {
            // 取消（进程同时会被桥接层/外层掐掉）—— 静默收尾
        }
        catch (Exception)
        {
            // stdout 泵异常不影响主流程（终态以退出码为准）
        }
    }

    /// <summary>
    /// 发布一条下载进度消息。
    /// </summary>
    /// <param name="eventHub">消息通道。</param>
    /// <param name="taskId">任务 Id。</param>
    /// <param name="received">已收字节（yt-dlp 路径未知时 0）。</param>
    /// <param name="total">总字节（未知 -1）。</param>
    /// <param name="speed">字节 / 秒（未知 0）。</param>
    /// <param name="percent">0~99 百分比。</param>
    private static void PublishProgress(IBridgeEventPublisher eventHub, string taskId, long received, long total, double speed, int percent)
    {
        eventHub.Publish(HostMessageNames.VideoLinkDownloadProgress, new
        {
            taskId,
            percent = Math.Clamp(percent, 0, 99),
            bytesDone = received,
            bytesTotal = total,
            speedBytesPerSec = speed,
        });
    }

    /// <summary>
    /// 净化文件名词干：去非法字符与控制符、压空白、限长。
    /// </summary>
    /// <param name="raw">原始标题 / 标签。</param>
    /// <returns>可用词干（空输入回退 <c>video</c>）。</returns>
    private static string SanitizeFileName(string? raw)
    {
        string cleaned = new((raw ?? string.Empty)
            .Where(c => !Path.GetInvalidFileNameChars().Contains(c) && !char.IsControl(c))
            .ToArray());
        cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"\s+", " ").Trim().TrimEnd('.');
        if (cleaned.Length == 0)
        {
            return "video";
        }

        return cleaned.Length > MaxFileNameLength ? cleaned[..MaxFileNameLength].Trim() : cleaned;
    }

    /// <summary>
    /// 净化扩展名（只留 1~5 位字母数字，防路径注入；异常输入回退 mp4）。
    /// </summary>
    /// <param name="raw">原始扩展名。</param>
    /// <returns>净化后的扩展名（不带点）。</returns>
    private static string SanitizeExt(string? raw)
    {
        string ext = (raw ?? string.Empty).Trim().TrimStart('.');
        return System.Text.RegularExpressions.Regex.IsMatch(ext, "^[a-zA-Z0-9]{1,5}$") ? ext : "mp4";
    }
}
