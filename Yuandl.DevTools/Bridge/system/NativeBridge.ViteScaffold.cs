// 【宿主桥接】Yuandl.DevTools/Bridge/system/NativeBridge.ViteScaffold.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Common.Bridge;
using Yuandl.Services.SystemInfo;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— Vite 项目一键搭建（#60）。
/// </summary>
/// <remarks>
/// <para>
/// <b>交互形态：一次发起 + 事件回推</b>。<see cref="ViteScaffoldStart"/> 只做参数校验
/// 并启动后台任务，立刻返回 <c>taskId</c>；日志走
/// <see cref="HostMessageNames.ViteScaffoldLog"/>、终态走
/// <see cref="HostMessageNames.ViteScaffoldDone"/>。
/// </para>
/// <para>
/// <b>参数校验留在同步路径上</b>：目录不存在、目录非空、名称非法这类问题必须让
/// <c>await</c> 直接失败（前端弹提示），而不是先返回 taskId 再推一条错误日志 ——
/// 否则用户看到的是"点了没反应，日志里冒红字"。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    private ViteScaffoldSession? _viteScaffoldSession;

    private readonly object _viteScaffoldGate = new();

    /// <summary>
    /// 取（或创建）搭建会话。会话持有取消令牌与当前子进程，必须复用同一个实例。
    /// </summary>
    /// <returns>搭建会话。</returns>
    private ViteScaffoldSession GetViteScaffoldSession()
    {
        lock (_viteScaffoldGate)
        {
            return _viteScaffoldSession ??= new ViteScaffoldSession(_eventHub);
        }
    }

    /// <summary>
    /// 探测本机 Node 与包管理器。
    /// </summary>
    /// <returns><see cref="ViteScaffoldEnvResult"/> 的 JSON。</returns>
    public Task<string> ViteScaffoldDetect()
    {
        try
        {
            return Task.FromResult(BridgeResult.OkJson(ViteScaffoldSession.Detect()));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("ViteScaffoldDetectFailed", ex));
        }
    }

    /// <summary>
    /// 开始搭建。
    /// </summary>
    /// <param name="requestJson"><see cref="ViteScaffoldRequest"/> 的 JSON。</param>
    /// <returns><c>{ taskId }</c>；参数非法时返回失败 JSON（含 <c>messageKey</c>）。</returns>
    public Task<string> ViteScaffoldStart(string requestJson)
    {
        try
        {
            ViteScaffoldRequest? request = BridgeJson.Deserialize<ViteScaffoldRequest>(requestJson ?? string.Empty);
            if (request is null)
            {
                return Task.FromResult(BridgeResult.FailJson(
                    "ViteScaffoldInvalid",
                    string.Empty,
                    "pages.viteScaffold.errors.invalidRequest"));
            }

            string taskId = GetViteScaffoldSession().Start(request);
            return Task.FromResult(BridgeResult.OkJson(new { taskId }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("ViteScaffoldStartFailed", ex));
        }
    }

    /// <summary>
    /// 取消进行中的搭建（结束子进程树后回滚已建目录）。
    /// </summary>
    /// <returns><c>{ ok: true }</c>。</returns>
    public Task<string> ViteScaffoldCancel()
    {
        try
        {
            GetViteScaffoldSession().Cancel();
            return Task.FromResult(BridgeResult.OkJson(new { ok = true }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("ViteScaffoldCancelFailed", ex));
        }
    }
}
