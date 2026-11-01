// 【宿主桥接】Yuandl.DevTools/Bridge/system/NativeBridge.Runtimes.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Common.Bridge;
using Yuandl.Services.SystemInfo;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— .NET / Node 运行时盘点（#42）。
/// </summary>
/// <remarks>
/// 采集要起 4 个子进程（<c>dotnet --list-sdks</c> / <c>--list-runtimes</c> / <c>--version</c> /
/// <c>node -v</c>），首次调用可能上秒级，因此放 <c>Task.Run</c> 里，
/// 不占桥接调用线程。
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 盘点本机 .NET SDK / 运行时与 Node 环境。
    /// </summary>
    /// <returns><see cref="RuntimeInfoResult"/> 的 JSON。</returns>
    public async Task<string> RuntimesCollect()
    {
        try
        {
            RuntimeInfoResult result = await Task.Run(RuntimeInfoService.Collect);
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("RuntimesCollectFailed", ex);
        }
    }
}
