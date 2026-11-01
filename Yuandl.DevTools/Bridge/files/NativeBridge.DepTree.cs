// 【宿主桥接】Yuandl.DevTools/Bridge/files/NativeBridge.DepTree.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Common.Bridge;
using Yuandl.Services.FileSystem;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— 依赖树与锁文件审计（#52）。
/// </summary>
/// <remarks>
/// 十万级条目的锁文件解析在亚秒级，但仍放 <see cref="Task.Run(Action)"/> 里：
/// 桥接调用线程是 WebView2 的消息线程，卡住会连带界面一起卡。
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 审计项目锁文件。
    /// </summary>
    /// <param name="path">项目目录（或目录内任意文件）。</param>
    /// <param name="maxDuplicatesText">重复包最多列几条（空 = 60）。</param>
    /// <returns><see cref="DependencyTreeResult"/> 的 JSON。</returns>
    public async Task<string> DepTreeInspect(string path, string maxDuplicatesText)
    {
        try
        {
            int maxDuplicates = int.TryParse(maxDuplicatesText, out int parsed) ? parsed : 60;
            DependencyTreeResult result = await Task.Run(() => DependencyTreeService.Inspect(path ?? string.Empty, maxDuplicates));
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("DepTreeInspectFailed", ex);
        }
    }

    /// <summary>
    /// 反查包的全部引入链。
    /// </summary>
    /// <param name="path">项目目录。</param>
    /// <param name="packageName">包名。</param>
    /// <returns><see cref="DependencyExplainResult"/> 的 JSON。</returns>
    public async Task<string> DepTreeExplain(string path, string packageName)
    {
        try
        {
            DependencyExplainResult result = await Task.Run(() => DependencyTreeService.Explain(path ?? string.Empty, packageName ?? string.Empty));
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("DepTreeExplainFailed", ex);
        }
    }
}
