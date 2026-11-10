// 【宿主桥接】Yuandl.DevTools/Bridge/media/NativeBridge.HtmlVideo.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.htmlVideo.*
// 【调用链】页面 .vue → hostApi.htmlVideo.<方法> → invokeDomain → 本文件 → Yuandl.Services.HtmlVideo
using Yuandl.Services.FFConverter;
using Yuandl.Services.HtmlVideo;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— HTML 转视频（HtmlVideo 页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么全在宿主</b>：需要起一个独立的无头浏览器进程、连 CDP 逐帧收图、把上千张 JPEG 写盘、
/// 再起 ffmpeg 编码 —— 浏览器沙箱一件都做不到。
/// </para>
/// <para>
/// <b>交互形态：一次提交 + 消息回推</b>。<see cref="HtmlVideoStart"/> 立刻返回任务列表
/// （含 <c>taskId</c>），随后逐行进度走 <see cref="Common.Bridge.HostMessageNames.HtmlVideoProgress"/>、
/// 逐行终态走 <see cref="Common.Bridge.HostMessageNames.HtmlVideoDone"/>、
/// 日志走 <see cref="Common.Bridge.HostMessageNames.HtmlVideoLog"/>。
/// </para>
/// <para>
/// ⚠️ <b>同一时刻只跑一批</b>：正在跑时再提交会返回 <c>Busy</c>。
/// 页面在「全部完成」后会自动释放，用户也可点「停止全部」立即释放。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 当前 HTML 转视频会话；页面未提交过任务时为 <see langword="null"/>。
    /// </summary>
    private HtmlVideoSession? _htmlVideoSession;

    /// <summary>
    /// 保护会话创建、取消与释放的互斥锁。
    /// </summary>
    private readonly object _htmlVideoGate = new();

    /// <summary>
    /// 探测本机环境：有没有可用的浏览器、ffmpeg 能出哪些编码器。
    /// </summary>
    /// <remarks>
    /// 页面挂载时调一次。任一依赖缺失就禁用「开始导出」并给出针对性提示 ——
    /// 否则用户点下去只会在几十秒后收到一条看不懂的 <c>Unknown encoder</c>。
    /// </remarks>
    /// <returns>桥接 JSON：<c>{ browserAvailable, browserPath, ffmpegAvailable, ffmpegPath, h264Encoders, preferredEncoder, vp9 }</c>。</returns>
    public async Task<string> HtmlVideoProbe()
    {
        try
        {
            bool hasBrowser = BrowserLocator.TryResolve(out string browserPath);
            string? ffmpegPath = FFmpegLocator.Resolve();

            FFmpegVideoCapability? capability = null;
            if (ffmpegPath is not null)
            {
                capability = await FFmpegEncoderProbe.ProbeAsync(ffmpegPath, CancellationToken.None).ConfigureAwait(false);
            }

            return BridgeResult.OkJson(new
            {
                browserAvailable = hasBrowser,
                browserPath,
                ffmpegAvailable = ffmpegPath is not null,
                ffmpegPath = ffmpegPath ?? string.Empty,
                h264Encoders = capability?.H264 ?? Array.Empty<string>(),
                preferredEncoder = capability?.PreferredH264 ?? string.Empty,
                vp9 = capability?.HasVp9 ?? false,
            });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson(
                "HtmlVideoProbeFailed",
                ex.Message,
                "pages.host.detail.failed",
                new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 提交一批导出任务。
    /// </summary>
    /// <remarks>
    /// 入参 JSON：<c>{ jobs:[...], outputFolder, maxParallel }</c>，字段见 <c>HtmlVideoJobInput</c>。
    /// 校验失败（无任务 / 输出目录不存在 / 尺寸或时长越界 / 编码器不可用）回 <c>ok:false</c> +
    /// 词条键，界面文案由前端按当前语言渲染。
    /// </remarks>
    /// <param name="batchJson">批次参数 JSON。</param>
    /// <returns>桥接 JSON：成功为 <c>{ jobs, maxParallel }</c>，失败为 <c>ok:false</c> + 词条键。</returns>
    public async Task<string> HtmlVideoStart(string batchJson)
    {
        try
        {
            if (!BrowserLocator.TryResolve(out string browserPath))
            {
                return BridgeResult.FailJson("HtmlVideoNoBrowser", string.Empty, "pages.htmlVideo.errors.noBrowser");
            }

            string? ffmpegPath = FFmpegLocator.Resolve();
            if (ffmpegPath is null)
            {
                return BridgeResult.FailJson("HtmlVideoNoFfmpeg", string.Empty, "pages.htmlVideo.errors.noFfmpeg");
            }

            FFmpegVideoCapability capability = await FFmpegEncoderProbe
                .ProbeAsync(ffmpegPath, CancellationToken.None)
                .ConfigureAwait(false);

            if (!capability.HasH264)
            {
                return BridgeResult.FailJson("HtmlVideoNoEncoder", string.Empty, "pages.htmlVideo.errors.noEncoder");
            }

            lock (_htmlVideoGate)
            {
                if (_htmlVideoSession is { IsRunning: true })
                {
                    return BridgeResult.FailJson("HtmlVideoBusy", string.Empty, "pages.htmlVideo.errors.busy");
                }

                _htmlVideoSession = new HtmlVideoSession(browserPath, ffmpegPath, capability);
                HtmlVideoStartResult result = _htmlVideoSession.StartBatch(batchJson, _eventHub);

                return BridgeResult.OkJson(new
                {
                    jobs = result.Jobs,
                    maxParallel = result.MaxParallel,
                });
            }
        }
        catch (ArgumentException ex)
        {
            // 入参校验失败：服务层已给词条键
            return BridgeResult.FailJsonFromException("HtmlVideoInvalid", ex);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("HtmlVideoStartFailed", ex);
        }
    }

    /// <summary>
    /// 停止全部任务（「停止全部」按钮）。
    /// </summary>
    /// <remarks>
    /// 会同时结束无头浏览器与 ffmpeg 进程，并删除未完成的帧序列目录。
    /// 每个被结束的任务都会回推一条 <c>htmlvideo.done</c>（<c>status=Canceled</c>）。
    /// </remarks>
    /// <returns>桥接 JSON：<c>{ killed }</c>，为被强制结束的进程数。</returns>
    public Task<string> HtmlVideoCancel()
    {
        try
        {
            int killed;
            lock (_htmlVideoGate)
            {
                killed = _htmlVideoSession?.CancelAll() ?? 0;
            }

            return Task.FromResult(BridgeResult.OkJson(new { killed }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson(
                "HtmlVideoCancelFailed",
                ex.Message,
                "pages.host.detail.failed",
                new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 清空已结束的任务行。
    /// </summary>
    /// <returns>桥接 JSON：<c>{ removed }</c>，为被移除的条目数。</returns>
    public Task<string> HtmlVideoRemoveFinished()
    {
        try
        {
            int removed;
            lock (_htmlVideoGate)
            {
                removed = _htmlVideoSession?.RemoveFinished() ?? 0;
            }

            return Task.FromResult(BridgeResult.OkJson(new { removed }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson(
                "HtmlVideoRemoveFailed",
                ex.Message,
                "pages.host.detail.failed",
                new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 页面卸载时释放：掐掉所有在跑的任务并丢弃会话。
    /// </summary>
    /// <returns>桥接 JSON：<c>{ killed }</c>，为被强制结束的进程数。</returns>
    public Task<string> HtmlVideoReset()
    {
        try
        {
            int killed;
            lock (_htmlVideoGate)
            {
                killed = _htmlVideoSession?.Reset() ?? 0;
                _htmlVideoSession = null;
            }

            return Task.FromResult(BridgeResult.OkJson(new { killed }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson(
                "HtmlVideoResetFailed",
                ex.Message,
                "pages.host.detail.failed",
                new { detail = ex.Message }));
        }
    }
}
