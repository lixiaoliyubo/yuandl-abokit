// 【宿主桥接】Yuandl.DevTools/Bridge/ai/NativeBridge.Ai.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Yuandl.Common.Bridge;
using Yuandl.Common.Logging;
using Yuandl.Services.Ai;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— AI 工具（代码审查 / 正则生成 / 报错诊断 / SQL 优化 / 代码解释）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么整块调用都在宿主</b>：与「AI 助手」同理 —— 密钥不能下发到渲染进程，
/// 且页面源 <c>app.yuandl</c> 调第三方接口会被 CORS 拦死。
/// </para>
/// <para>
/// <b>为什么走「先回 taskId、结果经消息通道回推」</b>：一次回答要流十几秒到几十秒，
/// 同步等待会把一次跨 COM 调用占满，也没法做「停止」按钮。
/// 5 个工具共用这一条通道，页面只换输入面板与结果渲染（方案 §5）。
/// </para>
/// <para>
/// 🔴 <b>取消必须能到</b>：页面卸载 / 切换时调 <see cref="AiReset"/>；否则连接会读到结束，
/// 增量继续推给一个已经不存在的页面（白耗流量与主线程）。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 在飞的 AI 工具任务（任务 Id → 取消源）。
    /// </summary>
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _aiTasks = new(StringComparer.Ordinal);

    /// <summary>
    /// 发起一次 AI 工具调用。
    /// </summary>
    /// <remarks>
    /// 立即返回 <c>{ taskId }</c>；增量经 <see cref="HostMessageNames.AiStream"/>、
    /// 正常结束（含取消）经 <see cref="HostMessageNames.AiDone"/>、
    /// 失败经 <see cref="HostMessageNames.AiFailed"/> 回推。
    /// 只有「JSON 都读不出来 / 工具名不认识」才同步回失败 —— 那是调用方姿势错误。
    /// </remarks>
    /// <param name="json">请求包 JSON（见 <see cref="AiToolInput"/>）。</param>
    /// <returns>成功为 <c>{ taskId }</c> 的 JSON；请求不可解析或工具名未知时为失败 JSON。</returns>
    public Task<string> AiStart(string json)
    {
        AiToolInput? input;
        try
        {
            input = BridgeJson.Deserialize<AiToolInput>(json ?? string.Empty);
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("AiInvalidPayload", ex.Message));
        }

        if (input is null || !AiToolPrompts.TryParse(input.Tool, out AiToolKind kind))
        {
            return Task.FromResult(BridgeResult.FailJson("AiInvalidPayload", "unknown tool"));
        }

        string taskId = Guid.NewGuid().ToString("N");
        var cts = new CancellationTokenSource();
        _aiTasks[taskId] = cts;
        _ = RunAiAsync(taskId, input, kind, cts);
        return Task.FromResult(BridgeResult.OkJson(new { taskId }));
    }

    /// <summary>
    /// 取消一次在飞的 AI 工具调用（「停止」按钮）。
    /// </summary>
    /// <remarks>
    /// 取消后**仍会**回推一条 <c>ai.done</c>（<c>canceled=true</c>），带着已经流出的部分正文。
    /// 幂等：未知 / 已结束的 taskId 回 <c>ok:true, canceled:false</c>。
    /// </remarks>
    /// <param name="taskId">任务 Id。</param>
    /// <returns><c>{ canceled }</c> 的 JSON：<c>true</c> 表示确实发出过取消，未知或已结束的任务为 <c>false</c>。</returns>
    public Task<string> AiCancel(string taskId)
    {
        if (string.IsNullOrWhiteSpace(taskId) || !_aiTasks.TryGetValue(taskId, out CancellationTokenSource? cts))
        {
            return Task.FromResult(BridgeResult.OkJson(new { canceled = false }));
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 恰好在同一瞬间自然结束，取消本身已无意义
        }

        return Task.FromResult(BridgeResult.OkJson(new { canceled = true }));
    }

    /// <summary>
    /// 释放本窗口全部在飞 AI 任务（页面卸载 / 切换工具页）。
    /// </summary>
    /// <returns><c>{ canceled }</c> 的 JSON，<c>canceled</c> 为本次被取消的任务数（0 表示没有在飞任务）。</returns>
    public Task<string> AiReset()
    {
        int canceled = 0;
        foreach (string key in _aiTasks.Keys.ToArray())
        {
            if (_aiTasks.TryRemove(key, out CancellationTokenSource? cts))
            {
                try
                {
                    cts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // 已自然结束
                }

                canceled++;
            }
        }

        return Task.FromResult(BridgeResult.OkJson(new { canceled }));
    }

    /// <summary>
    /// 执行一次 AI 工具调用，并把增量与收尾结果经消息通道回推。
    /// </summary>
    /// <param name="taskId">任务 Id。</param>
    /// <param name="input">请求包。</param>
    /// <param name="kind">工具种类。</param>
    /// <param name="cts">取消源（本方法负责释放）。</param>
    private async Task RunAiAsync(string taskId, AiToolInput input, AiToolKind kind, CancellationTokenSource cts)
    {
        var stopwatch = Stopwatch.StartNew();
        var service = new AiToolService();
        var builder = new StringBuilder();
        string? errorCode = null;
        string? errorDetail = null;
        bool canceled = false;
        AiToolPrepared? prepared = null;

        try
        {
            prepared = service.Prepare(input, kind);
            if (prepared is null)
            {
                errorCode = service.ErrorCode ?? "ai.invalidPayload";
                errorDetail = service.ErrorDetail ?? string.Empty;
            }
            else
            {
                await foreach (string delta in service.StreamAsync(prepared, cts.Token).ConfigureAwait(false))
                {
                    builder.Append(delta);
                    _eventHub.Publish(HostMessageNames.AiStream, new AiStreamPayload
                    {
                        TaskId = taskId,
                        Content = delta,
                    });
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 用户点「停止」：不算失败，已流出的部分照常回给页面
        }
        catch (Exception ex)
        {
            errorCode = "ai.upstreamError";
            errorDetail = ex.Message;
            AppLog.Warn(ex, $"[Ai] {taskId} 调用异常（tool={kind}）");
        }
        finally
        {
            // 服务层在流结束的 finally 里归类上游错误（限流 / 其它），这里补读一次
            errorCode ??= service.ErrorCode;
            errorDetail ??= service.ErrorDetail;

            // 🔴 取消态必须在 Dispose 之前读：令牌可能落在不感知取消的读取上（不抛异常），
            // 所以不能靠"有没有异常"判断用户是否点过「停止」。
            canceled = cts.IsCancellationRequested;
            _aiTasks.TryRemove(taskId, out _);
            cts.Dispose();
            stopwatch.Stop();
        }

        if (prepared is not null)
        {
            AiToolService.LogUsage(prepared, stopwatch.Elapsed, builder.Length);
        }

        if (errorCode is not null && !canceled)
        {
            _eventHub.Publish(HostMessageNames.AiFailed, new AiFailedPayload
            {
                TaskId = taskId,
                Code = errorCode,
                MessageKey = MessageKeyFor(errorCode),
                Detail = errorDetail ?? string.Empty,
            });
            return;
        }

        _eventHub.Publish(HostMessageNames.AiDone, new AiDonePayload
        {
            TaskId = taskId,
            Canceled = canceled,
            Content = builder.ToString(),
            ElapsedMs = (long)stopwatch.Elapsed.TotalMilliseconds,
            Truncated = prepared?.Truncated ?? false,
            PromptChars = prepared?.PromptChars ?? 0,
        });
    }

    /// <summary>
    /// 错误码 → 词条键（前端优先按词条渲染，缺键时才按码兜底）。
    /// </summary>
    /// <param name="code">稳定错误码。</param>
    /// <returns>对应的词条键；未知错误码统一回落到 <c>pages.aiPanel.errors.upstreamError</c>。</returns>
    private static string MessageKeyFor(string code) => code switch
    {
        "ai.notConfigured" => "pages.aiPanel.errors.notConfigured",
        "ai.rateLimited" => "pages.aiPanel.errors.rateLimited",
        "ai.contentTooLong" => "pages.aiPanel.errors.contentTooLong",
        "ai.invalidPayload" => "pages.aiPanel.errors.invalidPayload",
        _ => "pages.aiPanel.errors.upstreamError",
    };
}
