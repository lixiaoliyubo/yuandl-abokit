using System.Security;
using Yuandl.Services.SystemLogs;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— Windows 事件日志查看器（§2.2）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么在宿主</b>：事件日志读取是原生 API（<c>System.Diagnostics.EventLog</c>），
/// 网页侧既拿不到也过不了权限（Security 日志需管理员）。
/// </para>
/// <para>
/// 🔴 <b>不静默降级</b>：Security 日志非管理员打开时返回稳定错误码
/// <c>accessDenied</c>，前端明确提示需要管理员运行 —— 方案风险项「失败时回明确
/// messageKey」的落地。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 事件日志服务（无状态）。
    /// </summary>
    private static readonly EventLogService EventLogServiceInstance = new();

    /// <summary>事件日志分页上限（防一次取爆桥接响应）。</summary>
    private const int EventLogMaxPageSize = 200;

    /// <summary>
    /// 探测日志可读性（Security 需管理员；不可用时回稳定原因码）。
    /// </summary>
    /// <param name="logsJson">
    /// 日志名数组 JSON，如 <c>["Application","System","Security"]</c>；空 = 默认三个。
    /// </param>
    public Task<string> EventLogProbe(string logsJson)
    {
        try
        {
            List<string> logs = BridgeJson.Deserialize<List<string>>(logsJson ?? string.Empty) ?? [.. EventLogService.DefaultLogs];
            var results = new List<object>();
            foreach (string logName in logs)
            {
                (bool ok, string reason) = EventLogServiceInstance.Probe(logName);
                results.Add(new { logName, ok, reason });
            }

            return Task.FromResult(BridgeResult.OkJson(new { logs = results }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("EventLogProbeFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 过滤 + 分页取事件条目（时间倒序）。
    /// </summary>
    /// <param name="queryJson">
    /// 查询参数 JSON：<c>logName / levels[] / source / keywords / since / page / pageSize</c>。
    /// </param>
    public Task<string> EventLogQuery(string queryJson)
    {
        try
        {
            var request = BridgeJson.Deserialize<EventLogQueryRequest>(queryJson ?? string.Empty)
                ?? new EventLogQueryRequest("Application", null, string.Empty, string.Empty, string.Empty, 1, 50);
            int pageSize = Math.Clamp(request.PageSize <= 0 ? 50 : request.PageSize, 1, EventLogMaxPageSize);
            try
            {
                EventLogPage result = EventLogServiceInstance.Query(
                    string.IsNullOrWhiteSpace(request.LogName) ? "Application" : request.LogName,
                    request.Levels ?? [],
                    request.Source ?? string.Empty,
                    request.Keywords ?? string.Empty,
                    request.Since ?? string.Empty,
                    Math.Max(1, request.Page),
                    pageSize);
                return Task.FromResult(BridgeResult.OkJson(new
                {
                    logName = result.LogName,
                    totalHits = result.TotalHits,
                    page = result.Page,
                    totalPages = result.TotalPages,
                    items = result.Items,
                }));
            }
            catch (SecurityException ex)
            {
                return Task.FromResult(BridgeResult.FailJson("accessDenied", ex.Message, "pages.eventLog.errAccessDenied", new { log = request.LogName }));
            }
            catch (UnauthorizedAccessException ex)
            {
                return Task.FromResult(BridgeResult.FailJson("accessDenied", ex.Message, "pages.eventLog.errAccessDenied", new { log = request.LogName }));
            }
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("EventLogQueryFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 事件日志查询请求（桥接入参，camelCase 反序列化）。
    /// </summary>
    private sealed record EventLogQueryRequest(
        string LogName,
        string[]? Levels,
        string Source,
        string Keywords,
        string Since,
        int Page,
        int PageSize);
}
