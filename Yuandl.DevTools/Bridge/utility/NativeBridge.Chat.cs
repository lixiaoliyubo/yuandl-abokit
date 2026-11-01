// 【宿主桥接】Yuandl.DevTools/Bridge/utility/NativeBridge.Chat.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Collections.Concurrent;
using Yuandl.Services.Chat;
using Yuandl.DevTools.Web;
using Yuandl.Entity.Enums;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 「AI 助手」（ChatPage）的模型列表与流式对话。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么整块 AI 调用都在宿主</b>：两个硬理由。
/// <list type="number">
///   <item><b>密钥</b>：API Key 绝不能下发到渲染进程，浏览器侧的脚本能直接读到；</item>
///   <item><b>同源策略</b>：页面源是 <c>https://app.yuandl/</c>，前端 <c>fetch</c> 第三方
///         AI 接口会被 CORS 拦死 —— 各家兼容接口都不为此发 CORS 头。</item>
/// </list>
/// </para>
/// <para>
/// <b>为什么对话走「先回 taskId、增量经消息通道回推」</b>：与 API 客户端 / 清理 / Ping 等页同一约定。
/// 这里还多一条：回复是**流式**的，本来就该一片一片显示；同步等待则会把一次跨 COM 调用
/// 占住几十秒，且没法做「停止」按钮。
/// </para>
/// <para>
/// <b>持久化不在这里</b>：会话与消息落在远程库 <c>ChatSession_Info</c> / <c>ChatMessage_Info</c>，
/// 由前端经通用表桥接 <c>DataList</c> / <c>DataInsert</c> / <c>DataUpdate</c> 读写
/// （与书签 / 剪贴板历史同一条路）。宿主只负责"发出去的字节"和"收回来的字"。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 在飞的流式对话（任务 Id → 取消源）。
    /// </summary>
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _chatSends = new(StringComparer.Ordinal);

    /// <summary>
    /// 取某个平台的可用模型列表。
    /// </summary>
    /// <remarks>
    /// 失败时回 <c>ok:false</c>（<c>ChatModelsFailed</c>），由页面拼提示
    /// <c>友情提示 / 获取模型列表失败：{message}</c>。这条路径必须做异常处理，
    /// 否则异常从 <c>async void</c> 逃出去、界面毫无反应。
    /// </remarks>
    /// <param name="platform">平台名（<c>AIPlatformType</c> 成员名）。</param>
    /// <returns>含 <c>models</c> 模型 ID 数组的 JSON；平台非法或请求失败时返回失败回复。</returns>
    public async Task<string> ChatListModels(string platform)
    {
        if (!ChatAiOptions.TryParsePlatform(platform, out AIPlatformType parsed))
        {
            return BridgeResult.FailJson("ChatUnknownPlatform", string.Empty, "pages.host.errors.ChatUnknownPlatform");
        }

        try
        {
            var client = new ChatAiClient(ChatAiOptions.Resolve);
            ModelResponse? response = await client.ListModelsAsync(parsed).ConfigureAwait(false);
            if (response is null)
            {
                // 宿主自产的失败（如超时）不给文案，只回词条键；外部 API 的真实错误属数据，原样透出
                string detail = client.ErrorMsg ?? string.Empty;
                return string.IsNullOrWhiteSpace(detail)
                    ? BridgeResult.FailJson("ChatModelsFailed", string.Empty, "pages.chat.modelsTimeout")
                    : BridgeResult.FailJson("ChatModelsFailed", detail, "pages.host.detail.failed", new { detail });
            }

            // `model.Id` 直接作为下拉框项；Id 在协议上是必填，为空时退化成空串
            return BridgeResult.OkJson(new
            {
                models = response.Data.Select(model => model.Id ?? string.Empty).ToList(),
            });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("ChatModelsFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 发起一次流式对话。
    /// </summary>
    /// <remarks>
    /// 立即返回 <c>{ taskId }</c>；增量经 <see cref="HostMessageNames.ChatDelta"/>、
    /// 结束经 <see cref="HostMessageNames.ChatDone"/> 回推。
    /// </remarks>
    /// <param name="json">请求包 JSON（见 <see cref="ChatSendInput"/>）。</param>
    /// <returns>含 <c>taskId</c> 的 JSON；请求包非法时返回失败回复。</returns>
    public Task<string> ChatSendStart(string json)
    {
        ChatSendInput? input = BridgeJson.Deserialize<ChatSendInput>(json);
        if (input is null || !ChatAiOptions.TryParsePlatform(input.Platform, out AIPlatformType platform))
        {
            return Task.FromResult(
                BridgeResult.FailJson("ChatInvalidPayload", string.Empty, "pages.host.errors.ChatInvalidPayload"));
        }

        string taskId = Guid.NewGuid().ToString("N");
        var cts = new CancellationTokenSource();
        _chatSends[taskId] = cts;
        _ = RunChatStreamAsync(taskId, platform, input, cts);
        return Task.FromResult(BridgeResult.OkJson(new { taskId }));
    }

    /// <summary>
    /// 取消一次在飞的流式对话（「停止」按钮）。
    /// </summary>
    /// <remarks>
    /// 取消后**仍会**回推一条 <c>chat.done</c>（<c>canceled=true</c>），
    /// 页面据此把这条（已流出部分正文的）消息落库。
    /// 幂等：未知/已结束的 taskId 回 <c>ok:true, canceled:false</c>。
    /// </remarks>
    /// <param name="taskId">任务 Id。</param>
    /// <returns>含 <c>canceled</c> 的 JSON；任务不存在或已结束时为 <c>false</c>。</returns>
    public Task<string> ChatSendCancel(string taskId)
    {
        if (string.IsNullOrWhiteSpace(taskId) || !_chatSends.TryGetValue(taskId, out CancellationTokenSource? cts))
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
    /// 释放本窗口的全部在飞对话（页面卸载 / 窗口关闭）。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>必须调</b>：不取消的话，离开页面后连接会一直读到结束，
    /// 而且 <c>chat.delta</c> 会推给一个已经不存在的气泡（被前端丢弃，但白耗流量与主线程）。
    /// </remarks>
    /// <returns>含被取消任务数 <c>canceled</c> 的 JSON。</returns>
    public Task<string> ChatReset()
    {
        int canceled = 0;
        foreach (string key in _chatSends.Keys.ToArray())
        {
            if (_chatSends.TryRemove(key, out CancellationTokenSource? cts))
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
    /// 执行一次流式对话，并把增量与结束结果经消息通道回推。
    /// </summary>
    /// <param name="taskId">任务 Id。</param>
    /// <param name="platform">平台。</param>
    /// <param name="input">请求包。</param>
    /// <param name="cts">取消源（本方法负责释放）。</param>
    /// <returns>异步任务；流式失败或取消只经 <c>chat.done</c> 消息回推，不向调用方抛异常。</returns>
    private async Task RunChatStreamAsync(
        string taskId,
        AIPlatformType platform,
        ChatSendInput input,
        CancellationTokenSource cts)
    {
        // 每次调用新建客户端：ErrorMsg 是实例状态，共享实例在并发时会串
        var client = new ChatAiClient(ChatAiOptions.Resolve);
        bool failed = false;
        bool canceled = false;

        try
        {
            await foreach (string delta in client
                .StreamChatAsync(platform, input.Model ?? string.Empty, input.Messages, cts.Token)
                .ConfigureAwait(false))
            {
                _eventHub.Publish(HostMessageNames.ChatDelta, new ChatDeltaPayload
                {
                    TaskId = taskId,
                    Content = delta,
                });
            }
        }
        catch (OperationCanceledException)
        {
            // 「停止」恰好落在令牌感知的读取上，这条路径按取消处理
            canceled = true;
            failed = true;
        }
        catch (Exception ex)
        {
            failed = true;
            StartupDiagnostics.Write($"[Chat] {taskId} 流式对话异常：{ex}");
        }
        finally
        {
            // 🔴 两种「取消」要分开看：
            // · 令牌在**读取之间**触发时，`StreamChatAsync` 的 `while (!reader.EndOfStream && !token.IsCancellationRequested)`
            //   条件直接退出 —— **不抛异常**，`catch` 不执行、角色**保持 assistant**，
            //   已流出的部分正文照常落库（`finally` 无条件落库）。实测这是绝大多数情况，
            //   因为读线程几乎总是阻塞在不感知令牌的 `EndOfStream` 上；
            // · 令牌在**令牌感知读取期间**触发才抛 `OperationCanceledException`（上面的 catch）。
            // 所以 `canceled` 只影响界面提示，`failed` 才是"要不要把角色改成 system"的判据 ——
            // 后者才算异常：不能把"用户主动停止"也算成异常。
            canceled |= cts.IsCancellationRequested;
            _chatSends.TryRemove(taskId, out _);
            cts.Dispose();
        }

        _eventHub.Publish(HostMessageNames.ChatDone, new ChatDonePayload
        {
            TaskId = taskId,
            Canceled = canceled,
            Failed = failed,
            // 非 2xx 时的错误原文会由页面**整段替换**进消息里；这里把原文交给页面判空
            ErrorMessage = client.ErrorMsg ?? string.Empty,
        });
    }
}
