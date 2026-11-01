// 【宿主桥接】Yuandl.DevTools/Bridge/files/NativeBridge.DirectoryCompare.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Services.FileSystem;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 文件 / 目录对比（DirectoryDiff 页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么在宿主</b>：要遍历真实目录树、读文件字节算 SHA-256。WebView2 里的
/// <c>webkitdirectory</c> 只能拿到用户又手选一次的一批 <c>File</c>，既没有绝对路径、
/// 也不能"拿上次发布的目录来对" —— 而这正是本工具的用处。
/// </para>
/// <para>
/// <b>为什么同步返回而非 taskId + 消息回推</b>：常见项目几百个文件，一两秒就出结果，
/// 没有需要逐行渲染的增量（不像 ping 那样一行行刷）。条目数上限在服务里钳住，
/// 超了会明确回 <c>truncated</c>，不会静默丢数据。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 目录对比服务（无状态）
    /// </summary>
    private static readonly DirectoryCompareService DirectoryCompareServiceInstance = new();

    /// <summary>
    /// 比对两个文件或两个目录。
    /// </summary>
    /// <param name="leftPath">左侧路径（文件或目录）</param>
    /// <param name="rightPath">右侧路径（文件或目录）</param>
    /// <param name="compareContent">是否按 SHA-256 比内容（false 时大小相同即视为相同）</param>
    /// <param name="ignoreCase">路径名是否忽略大小写（Windows 习惯为 true）</param>
    /// <param name="includeSame">结果里是否带上"相同"的条目</param>
    /// <param name="excludeGlobs">排除的目录/文件名，逗号分隔（支持 * 与 ?）</param>
    /// <param name="maxEntries">最多扫描条目数，钳制在 100–500000</param>
    /// <returns>差异结果（含新增/删除/变更条目与是否因超限截断）；路径为空回 <c>InvalidPath</c>，比对失败回 <c>CompareFailed</c>。</returns>
    public async Task<string> DirCompare(
        string leftPath,
        string rightPath,
        string compareContent,
        string ignoreCase,
        string includeSame,
        string excludeGlobs,
        string maxEntries)
    {
        if (string.IsNullOrWhiteSpace(leftPath) || string.IsNullOrWhiteSpace(rightPath))
        {
            return BridgeResult.FailJson("InvalidPath", string.Empty, "pages.directoryDiff.errors.pathsRequired");
        }
        _ = int.TryParse(maxEntries, out int max);

        // 同一域同时只允许一个比对；「停止」按钮走 DirCompareStop
        CancellationToken token = CancelableJobs.Begin("dir-compare");
        try
        {
            DirectoryCompareService.DiffOutcome outcome = await DirectoryCompareServiceInstance
                .CompareAsync(
                    leftPath,
                    rightPath,
                    compareContent == "true",
                    ignoreCase != "false",
                    includeSame == "true",
                    excludeGlobs ?? "",
                    max <= 0 ? DirectoryCompareService.DefaultMaxEntries : max,
                    token)
                .ConfigureAwait(false);

            if (outcome.Failure is not null)
            {
                // 服务层只给词条键与参数，宿主不再拼中文文案
                return BridgeResult.FailJson(
                    "CompareFailed",
                    outcome.Failure.Detail ?? string.Empty,
                    outcome.Failure.MessageKey,
                    outcome.Failure.MessageParams);
            }
            return BridgeResult.OkJson(outcome);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("CompareFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
        finally
        {
            CancelableJobs.Complete("dir-compare");
        }
    }

    /// <summary>
    /// 停止当前正在进行的目录对比（前端「停止」按钮）。
    /// </summary>
    /// <returns>返回 <c>{ cancelled }</c>：确实中断了进行中的比对为 <c>true</c>，无任务在跑为 <c>false</c>。</returns>
    /// <remarks>
    /// 幂等：没有任务在跑时也返回成功。取消后服务层返回
    /// <c>canceled=true</c> 的部分结果，已比对出的差异保留。
    /// </remarks>
    public string DirCompareStop()
    {
        bool cancelled = CancelableJobs.Cancel("dir-compare");
        return BridgeResult.OkJson(new { cancelled });
    }
}
