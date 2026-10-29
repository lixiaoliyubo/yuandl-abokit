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

            // 目录枚举可能上万文件，放线程池避免卡 UI
            BundleScanResult result = await Task.Run(() => BundleStatsService.Scan(options.Folder));
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("BundleStatsScanFailed", ex.Message);
        }
    }
}
