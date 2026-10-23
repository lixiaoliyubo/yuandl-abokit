using Yuandl.DevTools.Services.FileSystem;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 磁盘空间分析（DiskUsage 页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么在宿主</b>：要递归枚举真实目录并累加文件字节。WebView2 里的文件能力
/// 只有"用户手选一批文件"，拿不到磁盘占用地图。
/// </para>
/// <para>
/// <b>为什么一次只给一层</b>：整棵树几十万节点序列化进渲染进程会直接卡死。
/// 页面按需下钻（点一个目录再请求一次），每次只回该层的直接子项与体积。
/// </para>
/// <para>
/// <b>为什么同步等</b>：单层扫描通常 &lt; 1s（大目录几秒），有明确上界
/// （<see cref="DiskUsageService"/> 内部条目上限 40 万），页面上用 loading 态兜住即可。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>磁盘占用服务（无状态）</summary>
    private static readonly DiskUsageService DiskUsageServiceInstance = new();

    /// <summary>
    /// 扫描一个目录的占用（递归统计体积，返回其直接子项）。
    /// </summary>
    /// <param name="path">目录绝对路径；传空串则返回驱动器清单</param>
    /// <param name="maxChildren">本层最多返回多少子项（超出合并为"其它"），钳制在 10–2000</param>
    public async Task<string> DiskUsageScan(string path, string maxChildren)
    {
        _ = int.TryParse(maxChildren, out int max);
        try
        {
            // 进度回推：扫 C:\ 这种大目录要几十秒，没有进度用户会以为卡死。
            // 服务端已按「400 文件 / 120ms」节流，这里直接转发即可。
            DiskUsageService.UsageOutcome outcome = await DiskUsageServiceInstance
                .ScanAsync(path ?? "", max, progress =>
                {
                    _eventHub.Publish(HostMessageNames.DiskUsageProgress, new
                    {
                        currentDir = progress.CurrentDir,
                        scannedBytes = progress.ScannedBytes,
                        scannedFiles = progress.ScannedFiles,
                        scannedDirs = progress.ScannedDirs,
                        scannedEntries = progress.ScannedEntries,
                        totalBudget = progress.TotalBudget,
                        percent = progress.Percent,
                        elapsedMs = progress.ElapsedMs,
                    });
                })
                .ConfigureAwait(false);

            if (!string.IsNullOrEmpty(outcome.Error))
            {
                return BridgeResult.FailJson("ScanFailed", outcome.Error);
            }
            return BridgeResult.OkJson(outcome);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("ScanFailed", ex.Message);
        }
    }

    /// <summary>列举驱动器容量（顶部条形图；不递归，很快）。</summary>
    public string DiskUsageDrives()
    {
        try
        {
            return BridgeResult.OkJson(new { drives = DiskUsageService.ListDrives() });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("ListDrivesFailed", ex.Message);
        }
    }
}
