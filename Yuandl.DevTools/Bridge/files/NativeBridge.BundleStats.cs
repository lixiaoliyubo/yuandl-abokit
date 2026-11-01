// 【宿主桥接】Yuandl.DevTools/Bridge/files/NativeBridge.BundleStats.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Common.Bridge;
using Yuandl.Services.FileSystem;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— Bundle 体积分析（#26）。
/// </summary>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 扫描目录统计全部文件体积（Bundle 分析器的数据源）。
    /// </summary>
    /// <param name="optionsJson"><c>{ "folder": "D:\\path\\to\\dist" }</c></param>
    /// <returns><see cref="BundleStatsService.Scan"/> 的结果 JSON。</returns>
    public async Task<string> BundleStatsScan(string optionsJson)
    {
        try
        {
            BundleScanOptions options = BridgeJson.Deserialize<BundleScanOptions>(optionsJson ?? string.Empty)
                ?? throw new ArgumentException("optionsJson is required");

            // 目录枚举可能上万文件，放线程池避免卡 UI；「停止」按钮走 BundleStatsStop
            CancellationToken token = CancelableJobs.Begin("bundle-stats");
            try
            {
                BundleScanResult result = await Task.Run(() => BundleStatsService.Scan(options.Folder, token));
                return BridgeResult.OkJson(result);
            }
            finally
            {
                CancelableJobs.Complete("bundle-stats");
            }
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("BundleStatsScanFailed", ex.Message);
        }
    }

    /// <summary>
    /// 停止当前正在进行的包体积扫描（前端「停止」按钮）。
    /// </summary>
    /// <returns><c>{ cancelled }</c> 的 JSON，<c>cancelled</c> 表示是否确有任务被取消。</returns>
    /// <remarks>
    /// 幂等：没有任务在跑时也返回成功。取消后服务层返回
    /// <c>canceled=true</c> 的部分结果，已收集的清单保留。
    /// </remarks>
    public string BundleStatsStop()
    {
        bool cancelled = CancelableJobs.Cancel("bundle-stats");
        return BridgeResult.OkJson(new { cancelled });
    }
}
