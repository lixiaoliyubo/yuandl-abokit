using Yuandl.Common.Bridge;
using Yuandl.Services.FileSystem;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— 日志时间线对齐（#55）。
/// </summary>
/// <remarks>
/// 日志动辄几百 MB，扫描是**数秒级**操作，整体放
/// <see cref="Task.Run(Func{object})"/> 里，不占桥接调用线程。
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 归并多份日志并计算时间偏移。
    /// </summary>
    /// <param name="requestJson"><see cref="LogTimelineRequest"/> 的 JSON。</param>
    /// <returns><see cref="LogTimelineResult"/> 的 JSON。</returns>
    public async Task<string> LogTimelineAnalyze(string requestJson)
    {
        try
        {
            LogTimelineRequest? request = BridgeJson.Deserialize<LogTimelineRequest>(requestJson ?? string.Empty);
            if (request is null)
            {
                return BridgeResult.FailJson("InvalidParams", "requestJson is required");
            }

            LogTimelineResult result = await Task.Run(() => LogTimelineService.Analyze(request));
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("LogTimelineFailed", ex);
        }
    }
}
