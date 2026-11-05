// 【宿主桥接】Yuandl.DevTools/Bridge/system/NativeBridge.EventLog.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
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

    /// <summary>
    /// 事件日志分页上限（防一次取爆桥接响应）。
    /// </summary>
    private const int EventLogMaxPageSize = 200;

    /// <summary>
    /// 探测日志可读性（Security 需管理员；不可用时回稳定原因码）。
    /// </summary>
    /// <param name="logsJson">日志名数组 JSON，如 <c>["Application","System","Security"]</c>；空 = 默认三个。</param>
    /// <returns>成功时返回 <c>{ logs:[{ logName, ok, reason }] }</c>，<c>reason</c> 为稳定原因码。</returns>
    public Task<string> EventLogProbe(string logsJson) => Task.Run(() => EventLogProbeCore(logsJson));

    /// <summary>
    /// <see cref="EventLogProbe"/> 的实际工作（线程池执行）。
    /// </summary>
    /// <param name="logsJson">日志名数组 JSON。</param>
    /// <returns>探测结果的桥接 JSON。</returns>
    private Task<string> EventLogProbeCore(string logsJson)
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
    /// <param name="queryJson">查询参数 JSON：<c>logName / levels[] / source / keywords / since / page / pageSize</c>。</param>
    /// <returns>成功时返回 <c>{ logName, totalHits, page, totalPages, items }</c>；无权限返回 <c>accessDenied</c>。</returns>
    public Task<string> EventLogQuery(string queryJson) => Task.Run(() => EventLogQueryCore(queryJson));

    /// <summary>
    /// <see cref="EventLogQuery"/> 的实际工作（线程池执行）。
    /// </summary>
    /// <param name="queryJson">查询参数 JSON。</param>
    /// <returns>查询结果的桥接 JSON。</returns>
    /// <remarks>
    /// 🔴 必须在线程池跑：<c>EventLogReader</c> 的 XPath 过滤是逐条扫描，
    /// 几百 MB 的 System 日志能占住 UI 线程好几秒 —— 那正是「切页面卡住」的来源。
    /// </remarks>
    private Task<string> EventLogQueryCore(string queryJson)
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
    /// <param name="LogName">日志名（Application / System / Security）。</param>
    /// <param name="Levels">级别过滤（如 Error / Warning）；<c>null</c> 表示不限。</param>
    /// <param name="Source">来源名称过滤，空串表示不限。</param>
    /// <param name="Keywords">关键字过滤，空串表示不限。</param>
    /// <param name="Since">起始时间（ISO 8601 文本），空串表示不限。</param>
    /// <param name="Page">页码，从 1 开始。</param>
    /// <param name="PageSize">每页条数（上限 200）。</param>
    private sealed record EventLogQueryRequest(
        string LogName,
        string[]? Levels,
        string Source,
        string Keywords,
        string Since,
        int Page,
        int PageSize);
}
