// 【宿主桥接】Yuandl.DevTools/Bridge/files/NativeBridge.Cleanup.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.IO;
using Yuandl.Services.Cleanup;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象——垃圾清理（JunkCleaner）部分。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么全在 C# 侧</b>：扫描要遍历文件系统与注册表、清理要删文件/删注册表键、
/// 特殊项（回收站/还原点/休眠）要调 shell32 与 vssadmin —— 全是**系统边界**操作，
/// 前端沙箱无法触达（触碰系统边界保留 C# 走桥接）。
/// </para>
/// <para>
/// <b>会话状态</b>：清理命令对象（含扫描明细与内部的扫描规则载体）**保留在宿主侧**，
/// 前端只持有 <c>{ index, name, description, selected }</c> 与扫描回推的明细，
/// 避免把规则对象跨 COM 序列化。
/// </para>
/// <para>
/// <b>异步 + 消息回推</b>：扫描/清理都可能耗时数十秒，故立即返回 <c>taskId</c>，
/// 进度经 <c>junkcleaner.progress</c> / <c>junkcleaner.item</c> / <c>junkcleaner.done</c> 回推，
/// 可经 <c>CleanupCancel</c> 取消（与文件搜索、ping 同一套模式）。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 清理页签解析失败原因（🔴 文案归前端：词条键 + 参数）。
    /// </summary>
    /// <param name="MessageKey">前端词条键。</param>
    /// <param name="MessageParams">词条占位符参数。</param>
    /// <param name="Detail">诊断原文（仅作数据透出）。</param>
    private sealed record CleanupTabFailure(
        string MessageKey,
        Dictionary<string, string>? MessageParams = null,
        string? Detail = null);

    /// <summary>
    /// 按「错误码 + 词条键 + 参数」产出失败回复。
    /// </summary>
    /// <param name="code">回给前端的错误码。</param>
    /// <param name="failure">词条键、参数与诊断原文。</param>
    /// <returns>失败契约的桥接 JSON。</returns>
    private static string FailWith(string code, CleanupTabFailure failure) =>
        BridgeResult.FailJson(code, failure.Detail ?? string.Empty, failure.MessageKey, failure.MessageParams);

    /// <summary>
    /// 清理会话状态（tab → 命令列表）。0=文件清理，1=注册表清理。
    /// </summary>
    private readonly Dictionary<int, List<CleanupCommand>> _cleanupCommands = new();

    /// <summary>
    /// 清理会话的并发保护（宿主对象方法由线程池调用）。
    /// </summary>
    private readonly object _cleanupGate = new();

    /// <summary>
    /// 当前任务的取消源（同一时刻只允许一个扫描/清理任务）。
    /// </summary>
    private CancellationTokenSource? _cleanupCts;

    /// <summary>
    /// 当前任务 id（与前端持有的 taskId 比对）。
    /// </summary>
    private string? _cleanupTaskId;

    /// <summary>
    /// 文件清理服务实例（无状态，可复用）。
    /// </summary>
    private static readonly FileCleanupService s_fileCleanup = new();

    /// <summary>
    /// 注册表清理服务实例。
    /// </summary>
    private static readonly RegistryCleanupService s_registryCleanup = new();

    // 清理命令清单

    /// <summary>
    /// 取指定页签的清理命令清单（同时重置会话状态）。
    /// </summary>
    /// <param name="tab">页签：<c>file</c> 或 <c>registry</c>。</param>
    /// <returns>桥接 JSON：成功为 <c>{ commands: [{ index, key, group, selected }] }</c>，页签非法回 <c>InvalidParams</c>。</returns>
    public Task<string> CleanupListCommands(string tab)
    {
        if (!TryParseCleanupTab(tab, out int tabIndex, out CleanupTabFailure? error))
        {
            return Task.FromResult(FailWith("InvalidParams", error!));
        }

        List<CleanupCommand> commands;
        lock (_cleanupGate)
        {
            commands = CreateCleanupCommands(tabIndex);
            _cleanupCommands[tabIndex] = commands;
        }

        var payload = commands
            .Select((c, i) => new
            {
                index = i,
                key = c.Key,
                group = c.Group,
                selected = c.IsSelected,
            })
            .ToList();

        return Task.FromResult(BridgeResult.OkJson(new { commands = payload }));
    }

    /// <summary>
    /// 切换"全选/反选"（纯状态操作；返回切换后的勾选下标）。
    /// </summary>
    /// <param name="tab">页签。</param>
    /// <param name="selectedJson">当前勾选的下标数组。</param>
    /// <returns>桥接 JSON：成功为 <c>{ selected }</c>（切换后的下标数组），JSON 非法回 <c>InvalidParams</c>。</returns>
    public Task<string> CleanupToggleSelectAll(string tab, string selectedJson)
    {
        if (!TryParseCleanupTab(tab, out int tabIndex, out CleanupTabFailure? error))
        {
            return Task.FromResult(FailWith("InvalidParams", error!));
        }

        int[] current;
        try
        {
            current = BridgeJson.Deserialize<int[]>(selectedJson) ?? Array.Empty<int>();
        }
        catch (System.Text.Json.JsonException)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.errors.InvalidParams"));
        }

        int count;
        lock (_cleanupGate)
        {
            if (!_cleanupCommands.TryGetValue(tabIndex, out List<CleanupCommand>? list))
            {
                list = CreateCleanupCommands(tabIndex);
                _cleanupCommands[tabIndex] = list;
            }

            count = list.Count;
        }

        // 全部已选中 → 全部取消；否则 → 全部选中
        bool allSelected = count > 0 && current.Length == count;
        int[] result = allSelected ? Array.Empty<int>() : Enumerable.Range(0, count).ToArray();
        return Task.FromResult(BridgeResult.OkJson(new { selected = result }));
    }

    // 扫描

    /// <summary>
    /// 开始扫描垃圾。结果经 <c>junkcleaner.item</c> 回推（每个有结果的类别一条），
    /// 进度经 <c>junkcleaner.progress</c>，结束经 <c>junkcleaner.done</c>。
    /// </summary>
    /// <param name="tab">页签。</param>
    /// <param name="selectedJson">勾选的类别下标数组，如 <c>[0,1,3]</c>。</param>
    /// <returns>桥接 JSON：成功为 <c>{ taskId }</c>；已有任务在跑回 <c>Busy</c>，文件页签未勾选回 <c>NothingSelected</c>。</returns>
    public Task<string> CleanupScanStart(string tab, string selectedJson)
    {
        if (!TryParseCleanupTab(tab, out int tabIndex, out CleanupTabFailure? error))
        {
            return Task.FromResult(FailWith("InvalidParams", error!));
        }

        int[] indexes;
        try
        {
            indexes = BridgeJson.Deserialize<int[]>(selectedJson) ?? Array.Empty<int>();
        }
        catch (System.Text.Json.JsonException)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.errors.InvalidParams"));
        }

        List<CleanupCommand> all;
        List<CleanupCommand> selected;
        string taskId;
        CancellationTokenSource cts;

        lock (_cleanupGate)
        {
            if (_cleanupCts is not null)
            {
                return Task.FromResult(BridgeResult.FailJson("Busy", string.Empty, "pages.host.errors.Busy"));
            }

            if (!_cleanupCommands.TryGetValue(tabIndex, out List<CleanupCommand>? cached))
            {
                cached = CreateCleanupCommands(tabIndex);
                _cleanupCommands[tabIndex] = cached;
            }

            all = cached;

            selected = indexes
                .Where(i => i >= 0 && i < all.Count)
                .Distinct()
                .OrderBy(i => i)
                .Select(i => all[i])
                .ToList();

            // 文件清理必须先勾选类别；注册表清理无此限制
            if (tabIndex == 0 && selected.Count == 0)
            {
                return Task.FromResult(BridgeResult.FailJson("NothingSelected", string.Empty, "pages.host.errors.NothingSelected"));
            }

            foreach (CleanupCommand command in selected)
            {
                command.Size = 0;
                command.Details = new List<ScanResultDetailItem>();
            }

            taskId = Guid.NewGuid().ToString("N");
            cts = new CancellationTokenSource();
            _cleanupCts = cts;
            _cleanupTaskId = taskId;
        }

        _ = Task.Run(() => RunCleanupScan(tabIndex, taskId, all, selected, cts));

        return Task.FromResult(BridgeResult.OkJson(new { taskId }));
    }

    /// <summary>
    /// 后台执行扫描，并把进度/结果回推给前端。
    /// </summary>
    /// <param name="tabIndex">页签下标：0=文件清理，1=注册表清理。</param>
    /// <param name="taskId">本次任务 id，随进度与结果一起回推。</param>
    /// <param name="all">该页签的完整命令列表，用于回推时反查类别下标。</param>
    /// <param name="commands">本次要扫描的命令子集。</param>
    /// <param name="cts">取消源，取消时以 <see cref="OperationCanceledException"/> 结束扫描。</param>
    private void RunCleanupScan(int tabIndex, string taskId, List<CleanupCommand> all, List<CleanupCommand> commands, CancellationTokenSource cts)
    {
        ICleanupService service = tabIndex == 0 ? s_fileCleanup : s_registryCleanup;
        bool canceled = false;
        long totalSize = 0;

        try
        {
            service.Scan(commands, cts.Token, progress =>
            {
                _eventHub.Publish(HostMessageNames.JunkCleanerProgress, new
                {
                    taskId,
                    phase = "scan",
                    status = progress.Status.ToString(),
                    message = progress.Message,
                    messageKey = progress.MessageKey,
                    detail = progress.Detail,
                    currentKey = progress.CurrentItem?.Key ?? string.Empty,
                    itemCount = progress.CurrentItem?.Details.Count ?? 0,
                    sizeBytes = progress.SizeBytes,
                    currentIndex = progress.CommandIndex,
                    total = progress.TotalItems,
                    percentage = progress.Percentage,
                });

                if (progress.Status == CleanupStatus.Completed && progress.CurrentItem is { } item)
                {
                    totalSize += item.Size;
                    if (item.Details.Count > 0)
                    {
                        int index;
                        lock (_cleanupGate)
                        {
                            index = all.IndexOf(item);
                        }

                        _eventHub.Publish(HostMessageNames.JunkCleanerItem, new
                        {
                            taskId,
                            index,
                            key = item.Key,
                            group = item.Group,
                            size = item.Size,
                            details = item.Details.Select(MapDetail),
                        });
                    }
                }
            });
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }
        catch (Exception ex)
        {
            _eventHub.Publish(HostMessageNames.JunkCleanerProgress, new
            {
                taskId,
                phase = "scan",
                status = "Failed",
                message = string.Empty,
                messageKey = "pages.junkCleaner.log.scanError",
                detail = ex.Message,
                currentName = string.Empty,
                currentKey = string.Empty,
                itemCount = 0,
                sizeBytes = 0,
                currentIndex = 0,
                total = commands.Count,
                percentage = 0,
            });
        }
        finally
        {
            ReleaseCleanupTask(cts);
            _eventHub.Publish(HostMessageNames.JunkCleanerDone, new
            {
                taskId,
                phase = "scan",
                canceled,
                totalSize,
                successItems = 0,
                failedItems = 0,
                cancelledItems = 0,
            });
        }
    }

    // 清理

    /// <summary>
    /// 开始清理。入参为"要清理的类别及其勾选的明细下标"，
    /// 形如 <c>[{"index":0,"details":[0,2]},{"index":5,"details":[]}]</c>。
    /// </summary>
    /// <param name="tab">页签。</param>
    /// <param name="selectionJson">选择 JSON。</param>
    /// <returns>桥接 JSON：成功为 <c>{ taskId }</c>；已有任务在跑回 <c>Busy</c>，未扫描回 <c>NotScanned</c>，无可清理项回 <c>NothingSelected</c>。</returns>
    public Task<string> CleanupCleanStart(string tab, string selectionJson)
    {
        if (!TryParseCleanupTab(tab, out int tabIndex, out CleanupTabFailure? error))
        {
            return Task.FromResult(FailWith("InvalidParams", error!));
        }

        List<CleanupSelectionDto>? selections;
        try
        {
            selections = BridgeJson.Deserialize<List<CleanupSelectionDto>>(selectionJson) ?? new List<CleanupSelectionDto>();
        }
        catch (System.Text.Json.JsonException)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.errors.InvalidParams"));
        }

        List<CleanupCommand> picked = new();
        string taskId;
        CancellationTokenSource cts;

        lock (_cleanupGate)
        {
            if (_cleanupCts is not null)
            {
                return Task.FromResult(BridgeResult.FailJson("Busy", string.Empty, "pages.host.errors.Busy"));
            }

            if (!_cleanupCommands.TryGetValue(tabIndex, out List<CleanupCommand>? all))
            {
                return Task.FromResult(BridgeResult.FailJson("NotScanned", string.Empty, "pages.host.errors.NotScanned"));
            }

            foreach (CleanupSelectionDto selection in selections.OrderBy(s => s.Index))
            {
                if (selection.Index < 0 || selection.Index >= all.Count)
                {
                    continue;
                }

                CleanupCommand command = all[selection.Index];
                var keep = new HashSet<int>(selection.Details ?? Array.Empty<int>());

                // 特殊项（回收站/还原点等）即使明细为空也允许执行
                if (keep.Count == 0 && command.Type == CleanupCommandType.CleanupFileCache)
                {
                    continue;
                }

                for (int d = 0; d < command.Details.Count; d++)
                {
                    command.Details[d].IsSelected = keep.Contains(d);
                }

                picked.Add(command);
            }

            if (picked.Count == 0)
            {
                return Task.FromResult(BridgeResult.FailJson("NothingSelected", string.Empty, "pages.host.errors.NothingSelected"));
            }

            taskId = Guid.NewGuid().ToString("N");
            cts = new CancellationTokenSource();
            _cleanupCts = cts;
            _cleanupTaskId = taskId;
        }

        _ = Task.Run(() => RunCleanupCleanAsync(tabIndex, taskId, picked, cts));

        return Task.FromResult(BridgeResult.OkJson(new { taskId }));
    }

    /// <summary>
    /// 后台执行清理，并把进度与剩余明细回推给前端。
    /// </summary>
    /// <param name="tabIndex">页签下标：0=文件清理，1=注册表清理。</param>
    /// <param name="taskId">本次任务 id，随进度与结果一起回推。</param>
    /// <param name="commands">本次要清理的命令（明细已按用户勾选置好 <c>IsSelected</c>）。</param>
    /// <param name="cts">取消源，取消时以 <see cref="OperationCanceledException"/> 结束清理。</param>
    private async Task RunCleanupCleanAsync(int tabIndex, string taskId, List<CleanupCommand> commands, CancellationTokenSource cts)
    {
        ICleanupService service = tabIndex == 0 ? s_fileCleanup : s_registryCleanup;
        bool canceled = false;
        CleanupSummary? summary = null;

        try
        {
            summary = await service.CleanAsync(commands, cts.Token, progress =>
            {
                _eventHub.Publish(HostMessageNames.JunkCleanerProgress, new
                {
                    taskId,
                    phase = "clean",
                    status = progress.Status.ToString(),
                    message = progress.Message,
                    messageKey = progress.MessageKey,
                    detail = progress.Detail,
                    currentKey = progress.CurrentItem?.Key ?? string.Empty,
                    itemCount = progress.CurrentItem?.Details.Count ?? 0,
                    sizeBytes = progress.SizeBytes,
                    // 清理阶段的实际结果：成功 / 失败明细数与真实释放量（失败项仍留在列表里）
                    deletedCount = progress.DeletedCount,
                    failedCount = progress.FailedCount,
                    freedBytes = progress.FreedBytes,
                    failures = progress.Failures.Select(f => new { fullPath = f.FullPath, detail = f.Detail }),
                    // 注册表清理的 .reg 备份目录（文件清理为空串），前端据此给「打开备份目录」
                    backupPath = progress.BackupPath,
                    currentIndex = progress.CommandIndex,
                    total = progress.TotalItems,
                    percentage = progress.Percentage,
                });
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }
        catch (Exception ex)
        {
            _eventHub.Publish(HostMessageNames.JunkCleanerProgress, new
            {
                taskId,
                phase = "clean",
                status = "Failed",
                message = string.Empty,
                messageKey = "pages.junkCleaner.log.cleanError",
                detail = ex.Message,
                currentName = string.Empty,
                currentKey = string.Empty,
                itemCount = 0,
                sizeBytes = 0,
                currentIndex = 0,
                total = commands.Count,
                percentage = 0,
            });
        }
        finally
        {
            // 清理后把"剩余明细"重推，前端据此刷新结果树（已清理项自然消失）
            lock (_cleanupGate)
            {
                foreach (CleanupCommand command in commands)
                {
                    int index = _cleanupCommands.TryGetValue(tabIndex, out List<CleanupCommand>? all)
                        ? all.IndexOf(command)
                        : -1;

                    _eventHub.Publish(HostMessageNames.JunkCleanerItem, new
                    {
                        taskId,
                        index,
                        key = command.Key,
                        group = command.Group,
                        size = command.Size,
                        details = command.Details.Select(MapDetail),
                    });
                }
            }

            ReleaseCleanupTask(cts);

            _eventHub.Publish(HostMessageNames.JunkCleanerDone, new
            {
                taskId,
                phase = "clean",
                canceled,
                totalSize = summary?.TotalSize ?? 0,
                successItems = summary?.SuccessItems ?? 0,
                failedItems = summary?.FailedItems ?? 0,
                cancelledItems = summary?.CancelledItems ?? 0,
            });
        }
    }

    /// <summary>
    /// 取消正在进行的扫描/清理任务。
    /// </summary>
    /// <param name="taskId">任务 id（与启动时返回的一致）。</param>
    /// <returns>桥接 JSON：<c>{ canceled }</c>；任务 id 不匹配或已结束时为 <c>false</c>。</returns>
    public Task<string> CleanupCancel(string taskId)
    {
        lock (_cleanupGate)
        {
            if (_cleanupCts is null || !string.Equals(_cleanupTaskId, taskId, StringComparison.Ordinal))
            {
                return Task.FromResult(BridgeResult.OkJson(new { canceled = false }));
            }

            _cleanupCts.Cancel();
        }

        return Task.FromResult(BridgeResult.OkJson(new { canceled = true }));
    }

    // 打开位置

    /// <summary>
    /// 打开扫描项的位置：文件/文件夹走资源管理器，注册表项定位到 regedit。
    /// </summary>
    /// <param name="itemType">项类型：<c>File</c> 或 <c>Registry</c>。</param>
    /// <param name="path">完整路径 / 注册表地址。</param>
    /// <returns>桥接 JSON：成功为 <c>{ opened: true }</c>；路径为空回 <c>InvalidPath</c>，不存在回 <c>NotFound</c>，打开失败回 <c>OpenFailed</c>。</returns>
    public Task<string> CleanupOpenLocation(string itemType, string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidPath", string.Empty, "pages.host.errors.InvalidPath"));
        }

        if (string.Equals(itemType, "Registry", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                const string regeditKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Applets\Regedit";
                Microsoft.Win32.Registry.SetValue(regeditKey, "LastKey", path);
                System.Diagnostics.Process.Start("regedit")?.Dispose();
                return Task.FromResult(BridgeResult.OkJson(new { opened = true }));
            }
            catch (Exception)
            {
                return Task.FromResult(BridgeResult.FailJson("OpenFailed", string.Empty, "pages.host.errors.OpenFailed"));
            }
        }

        try
        {
            if (File.Exists(path))
            {
                string? directory = Path.GetDirectoryName(path);
                if (directory is null || !Directory.Exists(directory))
                {
                    return Task.FromResult(BridgeResult.FailJson("NotFound", string.Empty, "pages.host.errors.NotFound"));
                }

                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{path}\"",
                    UseShellExecute = true,
                })?.Dispose();

                return Task.FromResult(BridgeResult.OkJson(new { opened = true }));
            }

            if (Directory.Exists(path))
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true,
                })?.Dispose();

                return Task.FromResult(BridgeResult.OkJson(new { opened = true }));
            }

            return Task.FromResult(BridgeResult.FailJson("NotFound", string.Empty, "pages.host.errors.NotFound"));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("OpenFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }

    // 内部辅助

    /// <summary>
    /// 把明细投影为前端可直接渲染的形状（字段名与 payload 契约一致）。
    /// </summary>
    /// <param name="detail">扫描得到的明细项。</param>
    /// <returns>匿名对象，字段为 <c>name / nameKey / fullPath / size / itemType / fileType</c>。</returns>
    private static object MapDetail(ScanResultDetailItem detail) => new
    {
        name = detail.Name,
        nameKey = detail.NameKey,
        fullPath = detail.FullPath,
        size = detail.Size,
        itemType = detail.ItemType.ToString(),
        fileType = detail.FileType.ToString(),
    };

    /// <summary>
    /// 解析页签参数。
    /// </summary>
    /// <param name="tab">前端传来的页签值（<c>file</c>/<c>registry</c> 或 <c>0</c>/<c>1</c>，大小写不敏感）。</param>
    /// <param name="tabIndex">解析出的页签下标：0=文件清理，1=注册表清理。</param>
    /// <param name="error">解析失败时的词条键与诊断原文；成功为 <c>null</c>。</param>
    /// <returns><see langword="true"/> 表示页签合法。</returns>
    private static bool TryParseCleanupTab(string tab, out int tabIndex, out CleanupTabFailure? error)
    {
        error = null;
        if (string.Equals(tab, "file", StringComparison.OrdinalIgnoreCase) || tab == "0")
        {
            tabIndex = 0;
            return true;
        }

        if (string.Equals(tab, "registry", StringComparison.OrdinalIgnoreCase) || tab == "1")
        {
            tabIndex = 1;
            return true;
        }

        tabIndex = -1;
        error = new CleanupTabFailure(
            "pages.junkCleaner.errors.unknownTab",
            new Dictionary<string, string> { ["tab"] = tab ?? string.Empty },
            $"Unknown cleanup tab: {tab}");
        return false;
    }

    /// <summary>
    /// 新建指定页签的清理命令列表。
    /// </summary>
    /// <param name="tabIndex">页签下标：0=文件清理，1=注册表清理。</param>
    /// <returns>该页签新建的清理命令列表。</returns>
    private static List<CleanupCommand> CreateCleanupCommands(int tabIndex)
        => tabIndex == 0 ? s_fileCleanup.InitializeCommands() : s_registryCleanup.InitializeCommands();

    /// <summary>
    /// 释放当前任务的取消源。
    /// </summary>
    /// <param name="cts">本次任务的取消源；仅当它仍是当前任务时才清空状态，最后总是释放。</param>
    private void ReleaseCleanupTask(CancellationTokenSource cts)
    {
        lock (_cleanupGate)
        {
            if (ReferenceEquals(_cleanupCts, cts))
            {
                _cleanupCts = null;
                _cleanupTaskId = null;
            }
        }

        cts.Dispose();
    }

    /// <summary>
    /// 清理选择项（前端 → 宿主）。
    /// </summary>
    private sealed class CleanupSelectionDto
    {
        /// <summary>
        /// 命令下标。
        /// </summary>
        public int Index { get; set; }

        /// <summary>
        /// 勾选的明细下标。
        /// </summary>
        public int[]? Details { get; set; }
    }
}
