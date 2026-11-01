// 【宿主桥接】Yuandl.DevTools/Bridge/files/NativeBridge.LicenseList.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Common.Bridge;
using Yuandl.Services.FileSystem;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— 依赖许可证清单（#32）。
/// </summary>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 扫描依赖许可证（Node node_modules 或 .NET packages.lock.json 自动识别）。
    /// </summary>
    /// <param name="optionsJson"><c>{ "folder": "D:\\path\\to\\project" }</c></param>
    /// <returns><see cref="DependencyLicenseService.Scan"/> 的结果 JSON。</returns>
    public async Task<string> LicenseListScan(string optionsJson)
    {
        try
        {
            LicenseScanOptions options = BridgeJson.Deserialize<LicenseScanOptions>(optionsJson ?? string.Empty)
                ?? throw new ArgumentException("optionsJson is required");

            LicenseScanResult result = await Task.Run(() => DependencyLicenseService.Scan(options.Folder));
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("LicenseListScanFailed", ex.Message);
        }
    }
}
