// 【宿主桥接】Yuandl.DevTools/Bridge/system/NativeBridge.Handles.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Common.Bridge;
using Yuandl.Services.SystemInfo;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— 进程句柄查看（#51）。
/// </summary>
/// <remarks>
/// 三个方法都是**秒级**操作（全系统句柄表动辄三十万条），一律
/// <see cref="Task.Run(Action)"/>：
/// <list type="bullet">
/// <item><description><see cref="HandlesOverview"/>：只读句柄表计数，最快（&lt;1s）。</description></item>
/// <item><description><see cref="HandlesListProcess"/>：单进程逐个复制句柄问路径。</description></item>
/// <item><description><see cref="HandlesFindByPath"/>：全系统扫描，最慢（可达二十秒）。</description></item>
/// </list>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 句柄概览（总数 / 进程分布 / 权限状况）。
    /// </summary>
    /// <param name="topText">按句柄数排行的进程条数（1~100，默认 20）。</param>
    /// <returns><see cref="HandleOverviewResult"/> 的 JSON。</returns>
    public async Task<string> HandlesOverview(string topText)
    {
        try
        {
            int top = int.TryParse(topText, out int parsed) ? parsed : 20;
            HandleOverviewResult result = await Task.Run(() => HandleInspectService.Overview(top));
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("HandlesOverviewFailed", ex);
        }
    }

    /// <summary>
    /// 列出某进程打开的文件（按路径归并）。
    /// </summary>
    /// <param name="pidText">进程 Id。</param>
    /// <returns><see cref="HandleProcessResult"/> 的 JSON。</returns>
    public async Task<string> HandlesListProcess(string pidText)
    {
        try
        {
            if (!int.TryParse(pidText, out int pid) || pid <= 0)
            {
                return BridgeResult.FailJson("InvalidParams", pidText ?? string.Empty);
            }

            HandleProcessResult result = await Task.Run(() => HandleInspectService.ListProcessFiles(pid));
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("HandlesListProcessFailed", ex);
        }
    }

    /// <summary>
    /// 全系统搜索打开某文件/目录的句柄。
    /// </summary>
    /// <param name="path">文件或目录绝对路径。</param>
    /// <param name="timeoutText">超时毫秒（0 = 默认 20 秒）。</param>
    /// <returns><see cref="HandlePathSearchResult"/> 的 JSON。</returns>
    public async Task<string> HandlesFindByPath(string path, string timeoutText)
    {
        try
        {
            int timeout = int.TryParse(timeoutText, out int parsed) ? parsed : 0;
            HandlePathSearchResult result =
                await Task.Run(() => HandleInspectService.FindByPath(path ?? string.Empty, timeout));
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("HandlesFindByPathFailed", ex);
        }
    }
}
