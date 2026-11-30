// 【模块】src/Yuandl.Services/Media/HttpFileDownloader.cs
// 【性质】业务服务层（视频直链「下载」与「链接转文案」共用的流式落盘下载器：Range 续传 + 进度回调）
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace Yuandl.Services.Media;

/// <summary>
/// HTTP 文件流式落盘下载器 —— <see cref="VideoLinkDownloadService"/>（保存到本机）与
/// <see cref="VideoTranscript.WhisperTranscribeSession"/>（临时文件转文案）共用的底层。
/// </summary>
/// <remarks>
/// <para>
/// <b>续传</b>：目标文件已存在时先发 <c>Range: bytes=已有长度-</c>；服务端回 206 则追加写入，
/// 回 200（不支持 Range）或 416（起点越界，服务端文件已变）则从头重下。
/// </para>
/// <para>
/// <b>Referer</b>：抖音 CDN 部分链路校验 Referer，这里按宿主域名内置启发式 ——
/// URL 含 <c>douyin</c> 时补 <c>https://www.douyin.com/</c>，其余不带（YouTube/B 站直链均不需要）。
/// </para>
/// </remarks>
internal static class HttpFileDownloader
{
    /// <summary>
    /// 进程级共享 HttpClient（连接复用；超时按请求用取消令牌单独控制）。
    /// </summary>
    private static readonly HttpClient Http = CreateClient();

    /// <summary>
    /// 下载一个 URL 到目标文件（支持续传），全程回调进度。
    /// </summary>
    /// <param name="url">媒体直链。</param>
    /// <param name="destPath">落盘目标路径（续传时以既有内容为基础追加）。</param>
    /// <param name="onProgress">进度回调（已收字节 / 总字节；总字节未知时为 -1），可为 <see langword="null"/>。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>落盘后的文件总字节数。</returns>
    /// <exception cref="InvalidOperationException">HTTP 状态非成功（含 403/404 等直链失效）。</exception>
    public static async Task<long> DownloadAsync(string url, string destPath, Action<long, long>? onProgress, CancellationToken token)
    {
        long existing = File.Exists(destPath) ? new FileInfo(destPath).Length : 0;
        (bool resume, long total, Stream content) = await OpenAsync(url, existing, token).ConfigureAwait(false);
        try
        {
            if (!resume && existing > 0)
            {
                // 服务端不支持 Range 或续传起点越界：从头重下
                existing = 0;
                File.Delete(destPath);
            }

            await using var target = new FileStream(destPath, FileMode.Append, FileAccess.Write, FileShare.None, 256 * 1024, useAsync: true);
            var buffer = new byte[256 * 1024];
            long received = existing;
            while (await content.ReadAsync(buffer, token).ConfigureAwait(false) is int read && read > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                received += read;
                onProgress?.Invoke(received, total);
            }

            return received;
        }
        finally
        {
            await content.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 发起一次带续传语义的下载请求，解析总字节数并拿到内容流。
    /// </summary>
    /// <param name="url">媒体直链。</param>
    /// <param name="existing">本地已有字节数（0 表示全新下载）。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>（是否续传成功 / 总字节数（未知 -1）/ 内容流）。</returns>
    private static async Task<(bool Resume, long Total, Stream Content)> OpenAsync(string url, long existing, CancellationToken token)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            bool withRange = existing > 0 && attempt == 0;
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (url.Contains("douyin", StringComparison.OrdinalIgnoreCase))
            {
                request.Headers.TryAddWithoutValidation("Referer", "https://www.douyin.com/");
            }

            if (withRange)
            {
                request.Headers.Range = new RangeHeaderValue(existing, null);
            }

            // 🔴 不能 using response：方法返回后 response.Dispose 会连带关掉内容流，
            //    调用方将读到 0 字节。内容流的生命周期由 DownloadAsync 的 finally 兜底。
            var response = await Http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && attempt == 0)
            {
                // 续传起点越界（服务端文件已变或本地已完整）→ 丢弃响应，改发全新请求重下
                response.Dispose();
                continue;
            }

            if (!response.IsSuccessStatusCode)
            {
                string reason = $"HTTP {(int)response.StatusCode}（直链可能已过期，请重新解析）";
                response.Dispose();
                throw new InvalidOperationException($"下载失败：{reason}");
            }

            bool resume = response.StatusCode == HttpStatusCode.PartialContent && withRange;
            long total = resume
                ? response.Content.Headers.ContentRange?.Length ?? -1
                : response.Content.Headers.ContentLength ?? -1;
            Stream content = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            return (resume, total, content);
        }

        throw new InvalidOperationException("下载失败：续传请求两次均被拒绝");
    }

    /// <summary>
    /// 构造共享 HttpClient（自动解压、跟随跳转、5 分钟整体兜底超时）。
    /// </summary>
    /// <returns>进程级共享的 <see cref="HttpClient"/>。</returns>
    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.None,
            AllowAutoRedirect = true,
            UseCookies = false,
        };
        return new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMinutes(5),
        };
    }
}
