// 【模块】src/Yuandl.Services/FileSystem/FileWatcherService.cs
// 【前端入口】经宿主桥接 NativeBridge.FileWatcher 暴露 —— 前端 hostApi.fileWatcher.*（Yuandl.Web/src/api/host.ts）
using System.Collections.Concurrent;
using System.IO;
using Yuandl.Common.Bridge;

namespace Yuandl.Services.FileSystem;

/// <summary>
/// 文件监控启动参数。
/// </summary>
/// <param name="Path">要监控的目录（绝对路径）。</param>
/// <param name="IncludeSubdirs">是否包含子目录。</param>
/// <param name="WatchCreated">监控「新增」。</param>
/// <param name="WatchChanged">监控「修改」。</param>
/// <param name="WatchDeleted">监控「删除」。</param>
/// <param name="WatchRenamed">监控「重命名」。</param>
/// <param name="Pattern">文件名过滤（如 <c>*.log</c>；空 = 全部）。</param>
/// <param name="BatchMs">批量推送间隔毫秒（事件攒批再推，减轻高频抖动）。</param>
public sealed record FileWatcherStartRequest(
    string Path,
    bool IncludeSubdirs,
    bool WatchCreated,
    bool WatchChanged,
    bool WatchDeleted,
    bool WatchRenamed,
    string Pattern,
    int BatchMs);

/// <summary>
/// 单条监控事件。
/// </summary>
/// <param name="Type">事件类型：<c>created</c> / <c>changed</c> / <c>deleted</c> / <c>renamed</c> / <c>error</c>。</param>
/// <param name="Name">文件或目录名（重命名后）。</param>
/// <param name="OldName">旧名（仅重命名事件）。</param>
/// <param name="Path">完整路径。</param>
/// <param name="IsDirectory">是否目录。</param>
/// <param name="Size">文件大小（能取到才有；删除事件恒为 0）。</param>
/// <param name="Time">事件时间（ISO 8601）。</param>
public sealed record FileWatcherEvent(
    string Type,
    string Name,
    string? OldName,
    string Path,
    bool IsDirectory,
    long Size,
    string Time);

/// <summary>
/// 攒批回推负载（<c>file-watcher.events</c>；序列化为 camelCase，前端契约见 types/host.d.ts 同名接口）。
/// </summary>
/// <param name="SessionId">会话 Id。</param>
/// <param name="Events">本批事件。</param>
/// <param name="Overflow">本批被折叠掉的溢出条数。</param>
public sealed record FileWatcherEventsPayload(string SessionId, IReadOnlyList<FileWatcherEvent> Events, int Overflow);

/// <summary>
/// 文件/文件夹监控服务（FileSystemWatcher 封装 + 批量推送）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么放宿主</b>：文件系统变更通知是操作系统级能力，浏览器沙箱没有任何等价物。
/// </para>
/// <para>
/// <b>推送形态</b>：事件先进 ConcurrentQueue，按 <c>BatchMs</c>（默认 800ms）攒批
/// 经 <see cref="IBridgeEventPublisher"/> 推 <c>file-watcher.events</c>；
/// 每批最多 200 条，超出部分折叠为一条 <c>overflow</c> 摘要（防大迁移把前端刷爆）。
/// 单活动会话：新 <see cref="Start"/> 自动停掉旧会话（页面一开一关不叠 watch 句柄）。
/// </para>
/// </remarks>
public static class FileWatcherService
{
    /// <summary>
    /// 当前活动会话；<c>null</c> 表示未在监控。
    /// </summary>
    private static WatcherSession? _session;

    /// <summary>
    /// 保护 <see cref="_session"/> 切换的锁。
    /// </summary>
    private static readonly object Gate = new();

    /// <summary>
    /// 每批推送的事件条数上限。
    /// </summary>
    private const int BatchLimit = 200;

    /// <summary>
    /// 启动监控（已有会话时先停掉旧的）。
    /// </summary>
    /// <param name="request">启动参数。</param>
    /// <param name="publisher">事件推送出口。</param>
    /// <returns>会话 Id（后续停止/状态用；失败时为空串并带原因）。</returns>
    public static (string SessionId, string? Error) Start(FileWatcherStartRequest request, IBridgeEventPublisher publisher)
    {
        string dir = request.Path?.Trim() ?? string.Empty;
        if (dir.Length == 0 || !Directory.Exists(dir))
        {
            return (string.Empty, $"Directory not found: {dir}");
        }

        lock (Gate)
        {
            StopInternal();
            try
            {
                _session = new WatcherSession(request, publisher);
                return (_session.Id, null);
            }
            catch (Exception ex)
            {
                _session = null;
                return (string.Empty, ex.Message);
            }
        }
    }

    /// <summary>
    /// 停止当前监控（幂等；未在监控时返回 <c>false</c>）。
    /// </summary>
    /// <returns>是否确实停掉了一个会话。</returns>
    public static bool Stop()
    {
        lock (Gate)
        {
            return StopInternal();
        }
    }

    /// <summary>
    /// 停止当前监控（须持 <see cref="Gate"/>）。
    /// </summary>
    /// <returns>是否确实停掉了一个会话。</returns>
    private static bool StopInternal()
    {
        WatcherSession? session = Interlocked.Exchange(ref _session, null);
        if (session is null)
        {
            return false;
        }

        session.Dispose();
        return true;
    }

    /// <summary>
    /// 是否有活动会话（页面轮询兜底用）。
    /// </summary>
    /// <returns>在监控返回 <c>true</c>。</returns>
    public static bool IsRunning => _session is not null;

    /// <summary>
    /// 单个监控会话：watcher 生命周期 + 事件攒批。
    /// </summary>
    private sealed class WatcherSession : IDisposable
    {
        /// <summary>
        /// 会话 Id。
        /// </summary>
        public string Id { get; } = Guid.NewGuid().ToString("N");

        /// <summary>
        /// 底层 FileSystemWatcher。
        /// </summary>
        private readonly FileSystemWatcher _watcher;

        /// <summary>
        /// 事件推送出口。
        /// </summary>
        private readonly IBridgeEventPublisher _publisher;

        /// <summary>
        /// 待推送缓冲。
        /// </summary>
        private readonly ConcurrentQueue<FileWatcherEvent> _queue = new();

        /// <summary>
        /// 攒批定时器。
        /// </summary>
        private readonly System.Threading.Timer _flushTimer;

        /// <summary>
        /// 批间隔毫秒。
        /// </summary>
        private readonly int _batchMs;

        /// <summary>
        /// 防抖窗口内已见到的路径（FileSystemWatcher 对一次保存常报 3-4 条 Changed，窗口内去重）。
        /// </summary>
        private readonly Dictionary<string, DateTime> _seen = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 保护 <see cref="_seen"/> 的小锁。
        /// </summary>
        private readonly object _seenGate = new();

        /// <summary>
        /// 构造会话并挂接 watcher 事件。
        /// </summary>
        /// <param name="request">启动参数。</param>
        /// <param name="publisher">事件推送出口。</param>
        public WatcherSession(FileWatcherStartRequest request, IBridgeEventPublisher publisher)
        {
            _publisher = publisher;
            _batchMs = Math.Clamp(request.BatchMs, 100, 5000);

            _watcher = new FileSystemWatcher(request.Path, string.IsNullOrWhiteSpace(request.Pattern) ? "*" : request.Pattern)
            {
                IncludeSubdirectories = request.IncludeSubdirs,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
                    | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
                InternalBufferSize = 64 * 1024,
            };

            if (request.WatchCreated)
            {
                _watcher.Created += (_, e) => Enqueue("created", e.Name ?? string.Empty, null, e.FullPath);
            }
            if (request.WatchChanged)
            {
                _watcher.Changed += (_, e) => EnqueueDebounced("changed", e.Name ?? string.Empty, null, e.FullPath);
            }
            if (request.WatchDeleted)
            {
                _watcher.Deleted += (_, e) => Enqueue("deleted", e.Name ?? string.Empty, null, e.FullPath);
            }
            if (request.WatchRenamed)
            {
                _watcher.Renamed += (_, e) => Enqueue("renamed", e.Name ?? string.Empty, e.OldName, e.FullPath);
            }
            _watcher.Error += OnError;

            _watcher.EnableRaisingEvents = true;
            _flushTimer = new System.Threading.Timer(Flush, null, _batchMs, _batchMs);
        }

        /// <summary>
        /// 入队一条事件（不去重）。
        /// </summary>
        /// <param name="type">事件类型。</param>
        /// <param name="name">名称。</param>
        /// <param name="oldName">旧名。</param>
        /// <param name="fullPath">完整路径。</param>
        private void Enqueue(string type, string name, string? oldName, string fullPath)
        {
            long size = 0;
            bool isDir = false;
            try
            {
                if (Directory.Exists(fullPath))
                {
                    isDir = true;
                }
                else if (File.Exists(fullPath))
                {
                    size = new FileInfo(fullPath).Length;
                }
            }
            catch
            {
                // 事件到达时对象可能已再次消失（快速创建-删除），按未知处理
            }

            _queue.Enqueue(new FileWatcherEvent(
                type, name, oldName, fullPath, isDir, size,
                DateTimeOffset.Now.ToString("O")));
        }

        /// <summary>
        /// 入队 Changed 事件并做窗口去重（同一路径 1.5 秒内只保留一条）。
        /// </summary>
        /// <param name="type">事件类型。</param>
        /// <param name="name">名称。</param>
        /// <param name="oldName">旧名。</param>
        /// <param name="fullPath">完整路径。</param>
        private void EnqueueDebounced(string type, string name, string? oldName, string fullPath)
        {
            DateTime now = DateTime.UtcNow;
            lock (_seenGate)
            {
                if (_seen.TryGetValue(fullPath, out DateTime last) && (now - last).TotalMilliseconds < 1500)
                {
                    return;
                }

                _seen[fullPath] = now;
                if (_seen.Count > 4096)
                {
                    // 防字典无限增长：整体清空重新计（丢的去重窗口只影响防抖精度，不影响事件正确性）
                    _seen.Clear();
                }
            }

            Enqueue(type, name, oldName, fullPath);
        }

        /// <summary>
        /// watcher 内部错误（含缓冲区溢出）→ 以 <c>error</c> 事件推给前端。
        /// </summary>
        /// <param name="sender">事件源。</param>
        /// <param name="e">错误参数。</param>
        private void OnError(object? sender, ErrorEventArgs e)
        {
            _queue.Enqueue(new FileWatcherEvent(
                "error", e.GetException().Message, null, string.Empty, false, 0,
                DateTimeOffset.Now.ToString("O")));
        }

        /// <summary>
        /// 攒批冲刷：取队列最多 200 条推送；超出折叠为 overflow 摘要。
        /// </summary>
        /// <param name="state">定时器状态（未用）。</param>
        private void Flush(object? state)
        {
            var batch = new List<FileWatcherEvent>(BatchLimit);
            int overflow = 0;
            while (batch.Count < BatchLimit && _queue.TryDequeue(out FileWatcherEvent? evt))
            {
                batch.Add(evt);
            }

            while (_queue.TryDequeue(out _))
            {
                overflow++;
            }

            if (batch.Count == 0)
            {
                return;
            }

            _publisher.Publish("file-watcher.events", new FileWatcherEventsPayload(Id, batch, overflow));
        }

        /// <summary>
        /// 停止监听并释放资源。
        /// </summary>
        public void Dispose()
        {
            _watcher.EnableRaisingEvents = false;
            _flushTimer.Dispose();
            _watcher.Dispose();
        }
    }
}
