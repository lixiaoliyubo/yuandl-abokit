// 【宿主桥接】Yuandl.DevTools/Bridge/files/NativeBridge.SecretScan.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Common.Bridge;
using Yuandl.Services.FileSystem;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— 敏感信息扫描（#54）。
/// </summary>
/// <remarks>
/// 一个仓库几千个文本文件，正则逐行扫是**秒级**操作（熵检测更慢），
/// 因此整体放 <see cref="Task.Run(Action)"/> 里，不占桥接调用线程。
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 扫描目录或单个文件里的敏感信息。
    /// </summary>
    /// <param name="requestJson"><see cref="SecretScanRequest"/> 的 JSON。</param>
    /// <returns><see cref="SecretScanResult"/> 的 JSON（🔴 只含掩码，不含明文）。</returns>
    public async Task<string> SecretScanRun(string requestJson)
    {
        try
        {
            SecretScanRequest? request = BridgeJson.Deserialize<SecretScanRequest>(requestJson ?? string.Empty);
            if (request is null)
            {
                return BridgeResult.FailJson("InvalidParams", "requestJson is required");
            }

            // 同一域同时只允许一个扫描；「停止」按钮走 SecretScanStop
            CancellationToken token = CancelableJobs.Begin("secret-scan");
            try
            {
                SecretScanResult result = await Task.Run(() => SecretScanService.Scan(request, token));
                return BridgeResult.OkJson(result);
            }
            finally
            {
                CancelableJobs.Complete("secret-scan");
            }
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("SecretScanFailed", ex);
        }
    }

    /// <summary>
    /// 停止当前正在进行的敏感信息扫描（前端「停止」按钮）。
    /// </summary>
    /// <returns>含 <c>cancelled</c> 的 JSON，表示是否真的取消了在跑的任务；无任务在跑时 <c>cancelled</c> 为 <c>false</c> 且仍算成功。</returns>
    /// <remarks>
    /// 幂等：没有任务在跑时也返回成功。取消后服务层返回
    /// <c>canceled=true</c> 的部分结果，已扫到的命中保留。
    /// </remarks>
    public string SecretScanStop()
    {
        bool cancelled = CancelableJobs.Cancel("secret-scan");
        return BridgeResult.OkJson(new { cancelled });
    }

    /// <summary>
    /// 取规则清单（前端展示「扫了哪些规则」）。
    /// </summary>
    /// <returns><see cref="SecretRuleMeta"/> 数组的 JSON。</returns>
    public string SecretScanRules()
    {
        try
        {
            return BridgeResult.OkJson(SecretScanService.RuleCatalog());
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("SecretScanRulesFailed", ex);
        }
    }
}
