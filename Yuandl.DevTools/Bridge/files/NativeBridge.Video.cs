// 【宿主桥接】Yuandl.DevTools/Bridge/files/NativeBridge.Video.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Common.Bridge;
using Yuandl.Services.Media;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— 视频直链解析（#8 方案 C：只解析不下载）。
/// </summary>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 解析视频链接的全部可用直链（yt-dlp <c>--dump-json</c>，只读元数据）。
    /// </summary>
    /// <param name="optionsJson"><c>{ "url": "...", "ytDlpPath": "可选自填路径" }</c></param>
    /// <returns><see cref="VideoLinkInfo"/> 的结果 JSON；被取消时 <c>{ "canceled": true }</c>。</returns>
    public async Task<string> VideoParse(string optionsJson)
    {
        try
        {
            var options = BridgeJson.Deserialize<VideoParseOptions>(optionsJson ?? string.Empty)
                ?? throw new ArgumentException("optionsJson is required");
            if (string.IsNullOrWhiteSpace(options.Url))
            {
                throw new ArgumentException("url is required");
            }

            // 解析可能跑几十秒（慢站网络），放线程池避免卡 UI；「停止」按钮走 VideoParseStop
            CancellationToken token = CancelableJobs.Begin("video-link");
            try
            {
                VideoLinkInfo info = await Task.Run(
                    () => VideoLinkService.ParseAsync(options.Url, options.YtDlpPath, token));
                return BridgeResult.OkJson(info);
            }
            catch (OperationCanceledException)
            {
                // 用户取消：统一约定返回 canceled=true（不抛错给前端弹错误）
                return BridgeResult.OkJson(new { canceled = true });
            }
            finally
            {
                CancelableJobs.Complete("video-link");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return BridgeResult.FailJson("VideoParseFailed", ex.Message);
        }
    }

    /// <summary>
    /// 停止当前正在进行的视频解析（前端「停止」按钮，杀 yt-dlp 进程树）。
    /// </summary>
    /// <remarks>
    /// 幂等：没有任务在跑时也返回成功。
    /// </remarks>
    /// <returns>JSON 文本 <c>{ cancelled }</c>：<c>false</c> 表示当时没有解析在跑。</returns>
    public string VideoParseStop()
    {
        bool cancelled = CancelableJobs.Cancel("video-link");
        return BridgeResult.OkJson(new { cancelled });
    }
}

/// <summary>
/// 视频解析入参。
/// </summary>
/// <param name="Url">视频页面链接（http/https）。</param>
/// <param name="YtDlpPath">用户自填的 yt-dlp.exe 完整路径（空则走依赖注册表）。</param>
public sealed record VideoParseOptions(string Url, string? YtDlpPath);
