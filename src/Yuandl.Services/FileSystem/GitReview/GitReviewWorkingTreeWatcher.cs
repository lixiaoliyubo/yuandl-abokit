// 【模块】src/Yuandl.Services/FileSystem/GitReview/GitReviewWorkingTreeWatcher.cs
// 【前端入口】经宿主桥接 NativeBridge.GitReview 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.IO;
using Yuandl.Common.Logging;

namespace Yuandl.Services.FileSystem.GitReview;

/// <summary>
/// 监听工作区文件变化（移植自 GitDiffReviewer WorkingTreeWatcher）：
/// <see cref="FileSystemWatcher"/> + 800ms 防抖 + 30s 轮询兜底。
/// 变化后回调，由调用方重算工作区改动并推消息给前端。
/// </summary>
public sealed class GitReviewWorkingTreeWatcher : IDisposable
{
    /// <summary>
    /// 被监听的仓库根绝对路径。
    /// </summary>
    private readonly string _repoRoot;

    /// <summary>
    /// 工作区发生变化时触发的回调（由调用方重算改动）。
    /// </summary>
    private readonly Func<Task> _onChanged;

    /// <summary>
    /// 文件系统监听器；启动失败时为 <c>null</c>，此时仅靠轮询兜底。
    /// </summary>
    private FileSystemWatcher? _watcher;

    /// <summary>
    /// 防抖定时器（800ms 内的连续变化只触发一次）。
    /// </summary>
    private Timer? _debounce;

    /// <summary>
    /// 30 秒轮询兜底定时器（监听器漏事件时仍能刷新）。
    /// </summary>
    private Timer? _poll;

    /// <summary>
    /// 是否已释放；释放后回调停止触发。
    /// </summary>
    private bool _disposed;

    /// <summary>
    /// 构造监听器（构造后须调用 <see cref="Start"/>）。
    /// </summary>
    /// <param name="repoRoot">仓库根目录绝对路径。</param>
    /// <param name="onChanged">工作区变化时的异步回调。</param>
    public GitReviewWorkingTreeWatcher(string repoRoot, Func<Task> onChanged)
    {
        _repoRoot = repoRoot;
        _onChanged = onChanged;
    }

    /// <summary>
    /// 启动监听（失败时仅靠轮询兜底）。
    /// </summary>
    public void Start()
    {
        try
        {
            _watcher = new FileSystemWatcher(_repoRoot)
            {
                IncludeSubdirectories = true,
                EnableRaisingEvents = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size,
            };
            _watcher.Changed += (_, e) => OnAny(e.FullPath);
            _watcher.Created += (_, e) => OnAny(e.FullPath);
            _watcher.Deleted += (_, e) => OnAny(e.FullPath);
            _watcher.Renamed += (_, e) => OnAny(e.FullPath);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[GitReview] FileSystemWatcher 启动失败，仅靠轮询：{ex.Message}");
        }

        _poll = new Timer(async _ => await SafeTriggerAsync(), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
    }

    /// <summary>
    /// 文件系统事件入口：忽略 <c>.git</c> 内部变化，其余进入防抖。
    /// </summary>
    /// <param name="fullPath">发生变化的文件或目录绝对路径。</param>
    private void OnAny(string fullPath)
    {
        // 忽略 .git 内部变化
        string rel = Path.GetRelativePath(_repoRoot, fullPath);
        if (rel.StartsWith(".git" + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            rel.Equals(".git", StringComparison.Ordinal))
        {
            return;
        }
        Kick();
    }

    /// <summary>
    /// 重置防抖定时器（800ms 后触发一次回调）。
    /// </summary>
    private void Kick()
    {
        _debounce?.Dispose();
        _debounce = new Timer(async _ => await SafeTriggerAsync(), null, 800, Timeout.Infinite);
    }

    /// <summary>
    /// 安全触发回调：已释放则跳过，异常只记日志不外抛。
    /// </summary>
    private async Task SafeTriggerAsync()
    {
        if (_disposed)
        {
            return;
        }
        try
        {
            await _onChanged();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[GitReview] 工作区变化回调失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 释放监听器与定时器。
    /// </summary>
    public void Dispose()
    {
        _disposed = true;
        _watcher?.Dispose();
        _debounce?.Dispose();
        _poll?.Dispose();
    }
}
