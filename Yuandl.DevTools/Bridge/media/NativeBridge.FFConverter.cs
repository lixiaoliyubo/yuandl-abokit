// 【宿主桥接】Yuandl.DevTools/Bridge/media/NativeBridge.FFConverter.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Services.FFConverter;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 媒体格式转换（FFConverter 页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么全在宿主</b>：转码是「启动外部 <c>ffmpeg.exe</c> 子进程 + 解析其 stderr 进度流 +
/// 写本地文件 + 进程级并行」，浏览器沙箱一件都做不到。
/// </para>
/// <para>
/// <b>交互形态：一次发起 + 消息回推</b>。一批文件可能转几分钟，<see cref="FFConverterStart"/>
/// **立刻返回** <c>{ taskId, jobs[], maxParallel }</c>（<c>taskId</c> 是会话 Id），
/// 每行进度走 <see cref="HostMessageNames.FFConverterProgress"/>、每行终态走
/// <see cref="HostMessageNames.FFConverterDone"/>、日志走 <see cref="HostMessageNames.FFConverterLog"/>。
/// </para>
/// <para>
/// 🔴 <b>行为要点（登记在 README §6.62）</b>：不截断前 30 秒、按目标格式类别分流参数、
/// 可配并发度、以 <c>TaskId</c> 精确对行。详见 <see cref="FFmpegConvertSession"/> 的备注。
/// </para>
/// <para>
/// ⚠️ <b>会话是窗口级的</b>：同一时刻只保留一个在跑的批次（页面上「开始转换」在运行时就是「停止转换」）。
/// 页面卸载调 <see cref="FFConverterReset"/> 掐掉所有在跑的进程。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 当前转换会话；页面未发起过批次时为 <c>null</c>。
    /// </summary>
    private FFmpegConvertSession? _ffConverterSession;

    /// <summary>
    /// 保护会话创建、取消与释放的互斥锁。
    /// </summary>
    private readonly object _ffConverterGate = new();

    /// <summary>
    /// 当前可用的 <c>ffmpeg.exe</c> 路径（空串表示未找到）。
    /// </summary>
    /// <remarks>
    /// 页面挂载时调一次，用于在顶部提示"未检测到 ffmpeg"并禁用「开始转换」。
    /// 探测顺序见 <see cref="FFmpegLocator"/>（环境变量 → 配置 → exe 目录 → 工作目录 → PATH）。
    /// </remarks>
    /// <returns>桥接 JSON：<c>{ available, ffmpegPath }</c>；异常时为 <c>ok:false</c>。</returns>
    public Task<string> FFConverterProbe()
    {
        try
        {
            string? path = FFmpegLocator.Resolve();
            return Task.FromResult(BridgeResult.OkJson(new
            {
                available = path is not null,
                ffmpegPath = path ?? string.Empty,
            }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("FFConverterProbeFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 取支持的目标格式列表（页面下拉用）。
    /// </summary>
    /// <returns>桥接 JSON：<c>{ formats }</c>，共 25 项。</returns>
    public Task<string> FFConverterFormats() =>
        Task.FromResult(BridgeResult.OkJson(new { formats = FFmpegConvertSession.OutFormats }));

    /// <summary>
    /// 启动一批转换。
    /// </summary>
    /// <remarks>
    /// 入参 JSON：<c>{ inputs:[...], outputFolder, format, maxParallel }</c>。
    /// 校验失败（格式为空 / 不支持的格式 / 输出目录不存在 / 无有效源文件）回 <c>ok:false</c>，
    /// 只带 <c>code + messageKey + messageParams</c>，界面文案由前端按当前语言渲染。
    /// </remarks>
    /// <param name="batchJson">批次参数 JSON。</param>
    /// <returns>桥接 JSON：成功为 <c>{ jobs, maxParallel }</c>，失败为 <c>ok:false</c> + 词条键。</returns>
    public Task<string> FFConverterStart(string batchJson)
    {
        try
        {
            string? ffmpegPath = FFmpegLocator.Resolve();
            if (ffmpegPath is null)
            {
                return Task.FromResult(BridgeResult.FailJson("FFConverterNoFfmpeg", string.Empty, "pages.host.errors.FFConverterNoFfmpeg"));
            }

            lock (_ffConverterGate)
            {
                if (_ffConverterSession is { IsRunning: true })
                {
                    return Task.FromResult(BridgeResult.FailJson("FFConverterBusy", string.Empty, "pages.host.errors.FFConverterBusy"));
                }

                _ffConverterSession = new FFmpegConvertSession(ffmpegPath);
                FFmpegConvertSession.StartBatchResult result = _ffConverterSession.StartBatch(batchJson, _eventHub);

                return Task.FromResult(BridgeResult.OkJson(new
                {
                    jobs = result.Jobs,
                    maxParallel = result.MaxParallel,
                }));
            }
        }
        catch (ArgumentException ex)
        {
            // 入参校验失败：服务层已给词条键，界面文案由前端渲染
            return Task.FromResult(BridgeResult.FailJsonFromException("FFConverterInvalid", ex));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("FFConverterStartFailed", ex));
        }
    }

    /// <summary>
    /// 停止全部在跑的转换（「停止转换」按钮）。
    /// </summary>
    /// <remarks>
    /// 被掐掉的每个任务都会回推一条 <c>ffconverter.done</c>（<c>status=Canceled</c>），
    /// 页面据此把行标成「已取消」。
    /// </remarks>
    /// <returns>桥接 JSON：<c>{ killed }</c>，为被强制结束的进程数。</returns>
    public Task<string> FFConverterCancel()
    {
        try
        {
            int killed;
            lock (_ffConverterGate)
            {
                killed = _ffConverterSession?.CancelAll() ?? 0;
            }

            return Task.FromResult(BridgeResult.OkJson(new { killed }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("FFConverterCancelFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 页面卸载时释放：掐掉所有在跑的进程并丢弃会话。
    /// </summary>
    /// <returns>桥接 JSON：<c>{ killed }</c>，为被强制结束的进程数。</returns>
    public Task<string> FFConverterReset()
    {
        try
        {
            int killed;
            lock (_ffConverterGate)
            {
                killed = _ffConverterSession?.Reset() ?? 0;
                _ffConverterSession = null;
            }

            return Task.FromResult(BridgeResult.OkJson(new { killed }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("FFConverterResetFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }
}
