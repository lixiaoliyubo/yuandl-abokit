// 【宿主桥接】Yuandl.DevTools/Bridge/system/NativeBridge.Dependency.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Diagnostics;
using Yuandl.Common.Bridge;
using Yuandl.Services.SystemInfo;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— 外部依赖的统一探测与安装引导（#12）。
/// </summary>
/// <remarks>
/// <para>
/// <b>交互形态：安装是「发起 + 事件回推」</b>。<see cref="DependencyInstall"/> 校验后
/// 启动后台任务立刻返回 <c>taskId</c>；日志走 <see cref="HostMessageNames.DependencyLog"/>、
/// 终态走 <see cref="HostMessageNames.DependencyDone"/>（winget 下载可能几十 MB，
/// 不能让 <c>await</c> 挂 20 分钟）。
/// </para>
/// <para>
/// <b>安装必须由用户在前端明确确认</b>（弹窗按钮）才会走到 <see cref="DependencyInstall"/>；
/// 宿主不提供任何静默装包入口。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    private readonly object _dependencyGate = new();
    private CancellationTokenSource? _dependencyInstallCts;
    private string _dependencyInstallTaskId = string.Empty;

    /// <summary>
    /// 探测依赖（可传 id 子集；不传 = 全量）。
    /// </summary>
    /// <param name="idsJson">JSON 数组字符串，如 <c>["node","pnpm"]</c>；空串 / 非法 JSON = 全量探测。</param>
    /// <returns><see cref="DependencyProbeResult"/> 的 JSON。</returns>
    public Task<string> DependencyProbe(string idsJson)
    {
        try
        {
            List<string>? ids = ParseIds(idsJson);
            DependencyProbeResult result = ids is null || ids.Count == 0
                ? DependencyRegistry.ProbeAll()
                : ProbeSubset(ids);
            return Task.FromResult(BridgeResult.OkJson(result));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("DependencyProbeFailed", ex));
        }
    }

    /// <summary>
    /// 打开某依赖的官网下载页（winget 不可用 / 用户选择「只给官网链接」时的兜底）。
    /// </summary>
    /// <param name="id">依赖标识。</param>
    /// <returns>成功与否的 JSON。</returns>
    public Task<string> DependencyOpenDownload(string id)
    {
        DependencySpec? spec = DependencyRegistry.Specs.FirstOrDefault(item => item.Id == id);
        if (spec is null)
        {
            return Task.FromResult(BridgeResult.FailJson("DependencyUnknown", id, "pages.host.errors.DependencyUnknown", new { id }));
        }

        try
        {
            // UseShellExecute=true 才会用默认浏览器打开 URL
            Process.Start(new ProcessStartInfo(spec.DownloadUrl) { UseShellExecute = true });
            return Task.FromResult(BridgeResult.OkJson(new { ok = true }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson(
                "DependencyOpenFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 发起 winget 一键安装（后台执行，立刻返回 taskId）。
    /// </summary>
    /// <param name="id">依赖标识。</param>
    /// <returns><c>{ taskId }</c>；校验失败为业务失败 JSON。</returns>
    public Task<string> DependencyInstall(string id)
    {
        DependencySpec? spec = DependencyRegistry.Specs.FirstOrDefault(item => item.Id == id);
        if (spec is null)
        {
            return Task.FromResult(BridgeResult.FailJson("DependencyUnknown", id, "pages.host.errors.DependencyUnknown", new { id }));
        }

        if (spec.WingetId is null)
        {
            return Task.FromResult(BridgeResult.FailJson(
                "DependencyNoWinget", id, "pages.host.errors.DependencyNoWinget", new { id = spec.DisplayName }));
        }

        string taskId = Guid.NewGuid().ToString("N");
        var cts = new CancellationTokenSource();

        lock (_dependencyGate)
        {
            // 同一时间只保留一个安装任务（服务层还有信号量兜底）；新任务覆盖旧的引用
            _dependencyInstallCts?.Cancel();
            _dependencyInstallCts = cts;
            _dependencyInstallTaskId = taskId;
        }

        _ = Task.Run(async () =>
        {
            var hub = _eventHub;
            bool ok;
            try
            {
                ok = await DependencyRegistry
                    .InstallAsync(
                        id,
                        (line, level) => hub.Publish(HostMessageNames.DependencyLog, new
                        {
                            taskId,
                            line,
                            level = level ?? "info",
                        }),
                        cts.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                PublishDependencyDone(hub, taskId, ok: false, canceled: true, status: null);
                return;
            }
            catch (Exception ex)
            {
                hub.Publish(HostMessageNames.DependencyLog, new
                {
                    taskId,
                    line = ex.Message,
                    level = "error",
                });
                PublishDependencyDone(hub, taskId, ok: false, canceled: false, status: null);
                return;
            }

            // 成功时把重新探测到的状态一并回推（前端可直接刷新，无需二次探测）
            DependencyStatus? status = ok ? DependencyRegistry.ProbeOne(spec) : null;
            PublishDependencyDone(hub, taskId, ok, canceled: false, status);
        }, CancellationToken.None);

        return Task.FromResult(BridgeResult.OkJson(new { taskId }));
    }

    /// <summary>
    /// 取消进行中的安装（杀 winget 进程树）。
    /// </summary>
    /// <param name="taskId">安装任务 id（空 = 当前任务）。</param>
    /// <returns>是否发出了取消。</returns>
    public Task<string> DependencyInstallCancel(string taskId)
    {
        lock (_dependencyGate)
        {
            if (_dependencyInstallCts is null
                || (taskId.Length > 0 && taskId != _dependencyInstallTaskId))
            {
                return Task.FromResult(BridgeResult.OkJson(new { ok = false }));
            }

            _dependencyInstallCts.Cancel();
            return Task.FromResult(BridgeResult.OkJson(new { ok = true }));
        }
    }

    /// <summary>
    /// 推送安装终态事件。
    /// </summary>
    /// <param name="hub">宿主事件通道，用于向前端广播。</param>
    /// <param name="taskId">本次安装任务 Id，前端据此回收进度条。</param>
    /// <param name="ok">是否安装成功。</param>
    /// <param name="canceled">是否由用户取消（与失败区分，取消不报错）。</param>
    /// <param name="status">安装后的依赖状态快照；<c>null</c> 表示失败/取消时无可用状态。</param>
    private static void PublishDependencyDone(
        HostEventHub hub,
        string taskId,
        bool ok,
        bool canceled,
        DependencyStatus? status)
    {
        hub.Publish(HostMessageNames.DependencyDone, new
        {
            taskId,
            ok,
            canceled,
            status,
        });
    }

    /// <summary>
    /// 解析 id 子集参数。
    /// </summary>
    /// <param name="idsJson">JSON 数组字符串。</param>
    /// <returns>id 列表；参数为空或非法返回 <see langword="null"/>（= 全量）。</returns>
    private static List<string>? ParseIds(string idsJson)
    {
        if (string.IsNullOrWhiteSpace(idsJson))
        {
            return null;
        }

        try
        {
            return BridgeJson.Deserialize<List<string>>(idsJson);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 探测 id 子集（保持 <see cref="DependencyRegistry.Specs"/> 里的展示顺序）。
    /// </summary>
    /// <param name="ids">请求的 id 集合。</param>
    /// <returns>探测结果。</returns>
    private static DependencyProbeResult ProbeSubset(List<string> ids)
    {
        var wanted = new HashSet<string>(ids, StringComparer.Ordinal);
        List<DependencyStatus> items = DependencyRegistry.Specs
            .Where(spec => wanted.Contains(spec.Id))
            .Select(DependencyRegistry.ProbeOne)
            .ToList();

        // 子集探测也要知道 winget 可不可用（决定弹窗按钮）
        bool wingetAvailable = DependencyRegistry.IsWingetAvailable();
        return new DependencyProbeResult(items, wingetAvailable);
    }
}
