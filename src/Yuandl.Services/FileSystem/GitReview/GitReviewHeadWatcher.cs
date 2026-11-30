// 【模块】src/Yuandl.Services/FileSystem/GitReview/GitReviewHeadWatcher.cs
// 【前端入口】经宿主桥接 NativeBridge.GitReview 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.IO;
using Yuandl.Common.Logging;

namespace Yuandl.Services.FileSystem.GitReview;

/// <summary>
/// 监听 .git/HEAD 与 refs/heads 变化（移植自 GitDiffReviewer HeadWatcher）：
/// <see cref="FileSystemWatcher"/> + 800ms 防抖 + 30s 轮询兜底。
/// HEAD 变化后回调（由调用方推 headChanged 给前端）。
/// </summary>
public sealed class GitReviewHeadWatcher : IDisposable
{
    /// <summary>
    /// 仓库根目录。
    /// </summary>
    private readonly string _repoRoot;

    /// <summary>
    /// HEAD 变化后的回调，由调用方推 <c>headChanged</c> 给前端。
    /// </summary>
    private readonly Func<Task> _onChanged;

    /// <summary>
    /// 监听 <c>.git</c> 目录的监视器；创建失败时为 <c>null</c>。
    /// </summary>
    private FileSystemWatcher? _watcher;

    /// <summary>
    /// 800ms 防抖定时器。
    /// </summary>
    private Timer? _debounce;

    /// <summary>
    /// 30s 轮询兜底定时器。
    /// </summary>
    private Timer? _poll;

    /// <summary>
    /// 最近一次已知的 HEAD 提交号。
    /// </summary>
    private string _lastHead = string.Empty;

    /// <summary>
    /// 是否已释放。
    /// </summary>
    private bool _disposed;

    /// <summary>
    /// 构造监听器（构造后须调用 <see cref="Start"/>）。
    /// </summary>
    /// <param name="repoRoot">仓库根目录。</param>
    /// <param name="onChanged">HEAD 变化后的回调。</param>
    public GitReviewHeadWatcher(string repoRoot, Func<Task> onChanged)
    {
        _repoRoot = repoRoot;
        _onChanged = onChanged;
    }

    /// <summary>
    /// 以当前 HEAD 启动监听。
    /// </summary>
    /// <param name="currentHead">启动时的 HEAD 提交号，用于判断后续是否变化。</param>
    public void Start(string currentHead)
    {
        _lastHead = currentHead;
        string gitDir = Path.Combine(_repoRoot, ".git");
        if (!Directory.Exists(gitDir))
        {
            return;
        }

        try
        {
            _watcher = new FileSystemWatcher(gitDir)
            {
                IncludeSubdirectories = true,
                EnableRaisingEvents = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName,
            };
            _watcher.Changed += (_, _) => Kick();
            _watcher.Created += (_, _) => Kick();
            _watcher.Renamed += (_, _) => Kick();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[GitReview] HeadWatcher 启动失败，仅靠轮询：{ex.Message}");
        }

        _poll = new Timer(async _ => await PollAsync(), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
    }

    /// <summary>
    /// 文件系统事件入口：重置 800ms 防抖定时器。
    /// </summary>
    private void Kick()
    {
        // 800ms 防抖
        _debounce?.Dispose();
        _debounce = new Timer(async _ => await PollAsync(), null, 800, Timeout.Infinite);
    }

    /// <summary>
    /// 读一次当前 HEAD，变化时触发回调。
    /// </summary>
    /// <returns>检查完成后结束的任务；失败只记警告，不抛出。</returns>
    private async Task PollAsync()
    {
        if (_disposed)
        {
            return;
        }
        try
        {
            var runner = new GitReviewRunner(_repoRoot);
            GitReviewResult r = await runner.RunAsync(["rev-parse", "HEAD"], timeoutMs: 5000);
            if (r.ExitCode != 0)
            {
                return;
            }
            string head = GitReviewEncoding.Decode(r.StdOut).Trim();
            if (head != _lastHead)
            {
                _lastHead = head;
                AppLog.Info($"[GitReview] HEAD 变化：{head[..Math.Min(7, head.Length)]}");
                await _onChanged();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[GitReview] HeadWatcher 轮询失败：{ex.Message}");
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
