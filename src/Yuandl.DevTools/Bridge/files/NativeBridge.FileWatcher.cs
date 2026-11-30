// 【宿主桥接】Yuandl.DevTools/Bridge/files/NativeBridge.FileWatcher.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.fileWatcher.*
// 【调用链】页面 .vue → hostApi.fileWatcher.<方法> → invokeDomain → 本文件方法 → Yuandl.Services.FileSystem.FileWatcherService
using Yuandl.Services.FileSystem;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— 文件 / 文件夹变更监控。
/// </summary>
/// <remarks>
/// <para>
/// <b>事件流</b>：服务端攒批后经 <see cref="HostEventHub"/> 推 <c>file-watcher.events</c>，
/// 前端用 <c>onHostEvent</c> 订阅。会话是应用级的：页面卸载**必须**调 <see cref="FileWatcherStop"/>
/// （否则 watch 句柄与推送持续存在）。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 启动监控（已有会话会先停掉）。
    /// </summary>
    /// <param name="requestJson"><c>{ "path": "D:\\logs", "includeSubdirs": true, "watchCreated": true, "watchChanged": true, "watchDeleted": true, "watchRenamed": true, "pattern": "*.log", "batchMs": 800 }</c>。</param>
    /// <returns>返回 <c>{ sessionId }</c>；目录不存在回 <c>InvalidPath</c>，启动失败回 <c>FileWatcherStartFailed</c>。</returns>
    public Task<string> FileWatcherStart(string requestJson)
    {
        FileWatcherStartRequest? request;
        try
        {
            request = BridgeJson.Deserialize<FileWatcherStartRequest>(requestJson ?? string.Empty);
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", ex.Message));
        }

        if (request is null || string.IsNullOrWhiteSpace(request.Path))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidPath", string.Empty, "pages.host.errors.InvalidPath"));
        }

        (string sessionId, string? error) = FileWatcherService.Start(request, _eventHub);
        if (sessionId.Length == 0)
        {
            return Task.FromResult(BridgeResult.FailJson("FileWatcherStartFailed", error ?? "start failed"));
        }

        return Task.FromResult(BridgeResult.OkJson(new { sessionId }));
    }

    /// <summary>
    /// 停止监控（幂等）。
    /// </summary>
    /// <returns>返回 <c>{ stopped }</c>；失败回 <c>FileWatcherStopFailed</c>。</returns>
    public Task<string> FileWatcherStop()
    {
        try
        {
            return Task.FromResult(BridgeResult.OkJson(new { stopped = FileWatcherService.Stop() }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("FileWatcherStopFailed", ex.Message));
        }
    }

    /// <summary>
    /// 查询监控状态（页面切换回来时对账）。
    /// </summary>
    /// <returns>返回 <c>{ running }</c>。</returns>
    public Task<string> FileWatcherStatus()
    {
        return Task.FromResult(BridgeResult.OkJson(new { running = FileWatcherService.IsRunning }));
    }
}
