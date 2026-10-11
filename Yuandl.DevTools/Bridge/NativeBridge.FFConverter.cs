using Yuandl.DevTools.Services.FFConverter;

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
/// 🔴 <b>与旧实现的刻意差异（登记在 README §6.62）</b>：不再截断前 30 秒、按目标格式类别分流参数、
/// 可配并发度、以 <c>TaskId</c> 精确对行。详见 <see cref="FFmpegConvertSession"/> 的备注。
/// </para>
/// <para>
/// ⚠️ <b>会话是窗口级的</b>：同一时刻只保留一个在跑的批次（页面上「开始转换」在运行时就是「停止转换」）。
/// 页面卸载调 <see cref="FFConverterReset"/> 掐掉所有在跑的进程。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    private FFmpegConvertSession? _ffConverterSession;

    private readonly object _ffConverterGate = new();

    /// <summary>
    /// 当前可用的 <c>ffmpeg.exe</c> 路径（空串表示未找到）。
    /// </summary>
    /// <remarks>
    /// 页面挂载时调一次，用于在顶部提示"未检测到 ffmpeg"并禁用「开始转换」。
    /// 探测顺序见 <see cref="FFmpegLocator"/>（环境变量 → 配置 → exe 目录 → 工作目录 → PATH）。
    /// </remarks>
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
            return Task.FromResult(BridgeResult.FailJson("FFConverterProbeFailed", ex.Message));
        }
    }

    /// <summary>取支持的目标格式列表（页面下拉用；与旧版 25 项逐字一致）。</summary>
    public Task<string> FFConverterFormats() =>
        Task.FromResult(BridgeResult.OkJson(new { formats = FFmpegConvertSession.OutFormats }));

    /// <summary>
    /// 启动一批转换。
    /// </summary>
    /// <remarks>
    /// 入参 JSON：<c>{ inputs:[...], outputFolder, format, maxParallel }</c>。
    /// 校验失败（格式为空 / 不支持的格式 / 输出目录不存在 / 无有效源文件）回 <c>ok:false</c>，
    /// <c>message</c> 用旧版原文（"要转换的格式不能为空."等），页面直接展示。
    /// </remarks>
    /// <param name="batchJson">批次参数 JSON。</param>
    public Task<string> FFConverterStart(string batchJson)
    {
        try
        {
            string? ffmpegPath = FFmpegLocator.Resolve();
            if (ffmpegPath is null)
            {
                return Task.FromResult(BridgeResult.FailJson(
                    "FFConverterNoFfmpeg",
                    "未检测到 ffmpeg.exe，请把它放到程序目录或配置 Ffmpeg:Path"));
            }

            lock (_ffConverterGate)
            {
                if (_ffConverterSession is { IsRunning: true })
                {
                    return Task.FromResult(BridgeResult.FailJson("FFConverterBusy", "已有正在进行的转换任务"));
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
            // 参数/校验类失败：message 就是给用户看的原文
            return Task.FromResult(BridgeResult.FailJson("FFConverterInvalid", ex.Message));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("FFConverterStartFailed", ex.Message));
        }
    }

    /// <summary>
    /// 停止全部在跑的转换（「停止转换」按钮）。
    /// </summary>
    /// <remarks>
    /// 被掐掉的每个任务都会回推一条 <c>ffconverter.done</c>（<c>status=Canceled</c>），
    /// 页面据此把行标成「已取消」——与旧版"停止后逐行回写"的表现一致。
    /// </remarks>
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
            return Task.FromResult(BridgeResult.FailJson("FFConverterCancelFailed", ex.Message));
        }
    }

    /// <summary>页面卸载时释放：掐掉所有在跑的进程并丢弃会话。</summary>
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
            return Task.FromResult(BridgeResult.FailJson("FFConverterResetFailed", ex.Message));
        }
    }
}
