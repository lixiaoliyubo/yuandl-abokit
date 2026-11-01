// 【宿主桥接】Yuandl.DevTools/Bridge/files/NativeBridge.GitHealth.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Common.Bridge;
using Yuandl.Services.FileSystem;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— Git 仓库体检（#50）。
/// </summary>
/// <remarks>
/// 大仓库的 pack 索引可能有几十万条对象，逐个 seek 读对象头是**秒级**操作，
/// 因此整体放 <see cref="Task.Run(Action)"/> 里，不占桥接调用线程。
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 体检指定仓库（或仓库内任意目录/文件）。
    /// </summary>
    /// <param name="path">仓库路径。</param>
    /// <param name="topCountText">大对象排行条数（1~200，默认 20）。</param>
    /// <returns><see cref="GitHealthResult"/> 的 JSON。</returns>
    public async Task<string> GitHealthInspect(string path, string topCountText)
    {
        try
        {
            int topCount = int.TryParse(topCountText, out int parsed) ? parsed : 20;
            GitHealthResult result = await Task.Run(() => GitHealthService.Inspect(path ?? string.Empty, topCount));
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("GitHealthFailed", ex);
        }
    }
}
