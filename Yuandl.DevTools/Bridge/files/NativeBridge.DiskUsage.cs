// 【宿主桥接】Yuandl.DevTools/Bridge/files/NativeBridge.DiskUsage.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Services.FileSystem;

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
    /// <summary>
    /// 磁盘占用服务（无状态）
    /// </summary>
    private static readonly DiskUsageService DiskUsageServiceInstance = new();

    /// <summary>
    /// 当前正在进行的扫描的取消源（用于「停止」按钮）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 用 <see cref="CancellationTokenSource"/> 而不是直接取消 Task：
    /// 扫描跑在 <c>Task.Run</c> 的线程池线程上，网页侧的「停止」调用
    /// 必须能**从另一个线程**打断它 —— CTS 正是为此设计的。
    /// </para>
    /// <para>
    /// 🔴 为什么用 <c>Interlocked.Exchange</c> 换入新 CTS：
    /// 「开始扫描」与「停止扫描」可能并发（用户连点），必须保证
    /// 换入新 CTS 与取消旧 CTS 之间没有窗口 —— 交换是原子的。
    /// </para>
    /// </remarks>
    private static CancellationTokenSource? _diskUsageScanCts;

    /// <summary>
    /// 扫描一个目录的占用（递归统计体积，返回其直接子项）。
    /// </summary>
    /// <param name="path">目录绝对路径；传空串则返回驱动器清单</param>
    /// <param name="maxChildren">本层最多返回多少子项（超出合并为"其它"），钳制在 10–2000</param>
    /// <returns>成功时为该层子项与体积的 JSON（扫描过程另经事件通道推送进度）；失败或取消时为 <c>ok=false</c>，取消的错误码是 <c>ScanCancelled</c>。</returns>
    public async Task<string> DiskUsageScan(string path, string maxChildren)
    {
        _ = int.TryParse(maxChildren, out int max);

        // 🔴 取消上一次未完成的扫描，再开新的。
        //    否则用户快速切换目录时，会有多个扫描同时跑、互相抢 CPU。
        var cts = new CancellationTokenSource();
        CancellationTokenSource? previous = Interlocked.Exchange(ref _diskUsageScanCts, cts);
        if (previous is not null)
        {
            try { previous.Cancel(); } catch (ObjectDisposedException) { /* 已释放，忽略 */ }
            previous.Dispose();
        }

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
                }, cts.Token)
                .ConfigureAwait(false);

            if (outcome.Failure is not null)
            {
                // 服务层只给词条键与参数，宿主不再拼中文文案
                return BridgeResult.FailJson(
                    "ScanFailed",
                    outcome.Failure.Detail ?? string.Empty,
                    outcome.Failure.MessageKey,
                    outcome.Failure.MessageParams);
            }
            return BridgeResult.OkJson(outcome);
        }
        catch (OperationCanceledException)
        {
            // 🔴 取消不是错误：返回专门的错误码，前端据此保留已有结果、不弹错误提示。
            return BridgeResult.FailJson("ScanCancelled", string.Empty, "pages.host.errors.ScanCancelled");
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("ScanFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
        finally
        {
            // 🔴 只有当 CTS 仍是当前那一个时才清理 —— 期间可能已经开始了新扫描。
            if (Interlocked.CompareExchange(ref _diskUsageScanCts, null, cts) == cts)
            {
                cts.Dispose();
            }
        }
    }

    /// <summary>
    /// 停止当前正在进行的磁盘扫描（前端「停止」按钮）。
    /// </summary>
    /// <remarks>
    /// 没有正在进行的扫描时也返回成功 —— 用户点停止不该看到报错。
    /// </remarks>
    /// <returns>形如 <c>{ cancelled: true|false }</c> 的 JSON；无扫描在跑时 <c>cancelled=false</c>。</returns>
    public string DiskUsageCancel()
    {
        CancellationTokenSource? cts = Interlocked.Exchange(ref _diskUsageScanCts, null);
        if (cts is null)
        {
            return BridgeResult.OkJson(new { cancelled = false });
        }
        try
        {
            cts.Cancel();
            return BridgeResult.OkJson(new { cancelled = true });
        }
        catch (ObjectDisposedException)
        {
            // 扫描刚好自己结束了 —— 视为已取消，无所谓
            return BridgeResult.OkJson(new { cancelled = true });
        }
        finally
        {
            cts.Dispose();
        }
    }

    /// <summary>
    /// 列举驱动器容量（顶部条形图；不递归，很快）。
    /// </summary>
    /// <returns>形如 <c>{ drives: [...] }</c> 的 JSON，每项含盘符、总容量与剩余容量（字节）；异常时为 <c>ok=false</c>（错误码 <c>ListDrivesFailed</c>）。</returns>
    public string DiskUsageDrives()
    {
        try
        {
            return BridgeResult.OkJson(new { drives = DiskUsageService.ListDrives() });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("ListDrivesFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }
}
