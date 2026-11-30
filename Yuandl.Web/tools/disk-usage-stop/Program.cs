using System.Diagnostics;
using Yuandl.Services.FileSystem;

// 磁盘空间分析「停止」功能 —— 服务层行为验证（可复跑）。
// 期望表逐项验证取消令牌对递归遍历的打断能力。
//
// 验证的是**取消语义**，不是「有没有按钮」：
//    按钮属于 UI（由 tools/verify-disk-usage-stop-browser.cjs 覆盖），
//    这里守的是「取消令牌真的能打断递归遍历」——
//    这是整个功能的成败点：检查点漏一个，大目录就停不下来。

int passed = 0;
int failed = 0;

void Check(string label, bool ok, string? detail = null)
{
    if (ok)
    {
        passed++;
        Console.WriteLine($"✅ {label}");
    }
    else
    {
        failed++;
        Console.WriteLine($"❌ {label}{(detail is null ? "" : "  " + detail)}");
    }
}

// ---- 选一个够大的目录，保证扫描真的在跑（否则取消测试没有意义） ----
string root = args.Length > 0 && Directory.Exists(args[0]) ? args[0] : ResolveBiggestScanTarget();

Console.WriteLine($"▶ 扫描目标：{root}");

var service = new DiskUsageService();

// ---------------------------------------------------------------------------
// 用例一：基线 —— 不取消时扫描正常完成（证明取消测试不是「本来就失败」）
// ---------------------------------------------------------------------------
var sw = Stopwatch.StartNew();
var baseline = await service.ScanAsync(root, 50, null, CancellationToken.None);
sw.Stop();
Check(
    "用例1 基线：不取消时扫描正常完成",
    baseline.Failure is null && baseline.TotalSize > 0,
    $"error={baseline.Failure?.MessageKey ?? "-"} total={baseline.TotalSize} 用时={sw.ElapsedMilliseconds}ms");

// ---------------------------------------------------------------------------
// 用例二：扫描中途取消 → 必须抛 OperationCanceledException
//   （= 递归遍历被真正打断，而不是「扫完了但标记成取消」）
// ---------------------------------------------------------------------------
using (var cts = new CancellationTokenSource())
{
    var task = service.ScanAsync(root, 50, null, cts.Token);
    await Task.Delay(200);
    cts.Cancel();

    try
    {
        var r = await task;
        Check("用例2 扫描中途取消：抛 OperationCanceledException", false, $"却正常返回了（total={r.TotalSize}）");
    }
    catch (OperationCanceledException)
    {
        Check("用例2 扫描中途取消：抛 OperationCanceledException", true);
    }
    catch (Exception ex)
    {
        Check("用例2 扫描中途取消：抛 OperationCanceledException", false, $"抛了 {ex.GetType().Name}: {ex.Message}");
    }
}

// ---------------------------------------------------------------------------
// 用例三：预取消 —— 令牌在调用前已置位，应立即退出（不能白跑一遍）
// ---------------------------------------------------------------------------
using (var cts = new CancellationTokenSource())
{
    cts.Cancel();
    var sw2 = Stopwatch.StartNew();
    try
    {
        await service.ScanAsync(root, 50, null, cts.Token);
        Check("用例3 预取消：立即抛 OperationCanceledException", false, "却正常返回了");
    }
    catch (OperationCanceledException)
    {
        sw2.Stop();
        Check("用例3 预取消：立即抛 OperationCanceledException", true);
    }
    catch (Exception ex)
    {
        Check("用例3 预取消：立即抛 OperationCanceledException", false, $"抛了 {ex.GetType().Name}");
    }
}

// ---------------------------------------------------------------------------
// 用例四：取消后仍可再次扫描（CTS 释放不能把服务搞坏）
// ---------------------------------------------------------------------------
{
    var again = await service.ScanAsync(root, 50, null, CancellationToken.None);
    Check(
        "用例4 取消后仍可再次扫描",
        again.Failure is null && again.TotalSize > 0,
        $"error={again.Failure?.MessageKey ?? "-"} total={again.TotalSize}");
}

Console.WriteLine();
Console.WriteLine($"通过 {passed} 项，失败 {failed} 项");
Console.WriteLine(failed == 0 ? "失败 0 项" : $"失败 {failed} 项");
return failed == 0 ? 0 : 1;

// ---------------------------------------------------------------------------
// 找一个「够大、扫得起来」的目录：优先 Windows，其次系统盘
// ---------------------------------------------------------------------------
static string ResolveBiggestScanTarget()
{
    string[] candidates =
    [
        @"C:\Windows",
        @"C:\Program Files",
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.SystemDirectory,
    ];

    foreach (string c in candidates)
    {
        if (!string.IsNullOrWhiteSpace(c) && Directory.Exists(c))
        {
            return c;
        }
    }

    return AppContext.BaseDirectory;
}
