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
    private readonly string _repoRoot;
    private readonly Func<Task> _onChanged;
    private FileSystemWatcher? _watcher;
    private Timer? _debounce;
    private Timer? _poll;
    private bool _disposed;

    /// <summary>构造监听器（构造后须调用 <see cref="Start"/>）。</summary>
    public GitReviewWorkingTreeWatcher(string repoRoot, Func<Task> onChanged)
    {
        _repoRoot = repoRoot;
        _onChanged = onChanged;
    }

    /// <summary>启动监听（失败时仅靠轮询兜底）。</summary>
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

    private void Kick()
    {
        _debounce?.Dispose();
        _debounce = new Timer(async _ => await SafeTriggerAsync(), null, 800, Timeout.Infinite);
    }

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

    /// <summary>释放监听器与定时器。</summary>
    public void Dispose()
    {
        _disposed = true;
        _watcher?.Dispose();
        _debounce?.Dispose();
        _poll?.Dispose();
    }
}
