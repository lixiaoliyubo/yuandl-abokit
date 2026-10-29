using System.IO;
using Yuandl.Common.Bridge;
using Yuandl.Common.Logging;
using Yuandl.Services.FileSystem.GitReview;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— Git 代码审查（#10 GitDiffReviewer 复刻）。
/// </summary>
/// <remarks>
/// <para>
/// <b>会话模型</b>：单活动仓库会话（<see cref="GitReviewSession"/>），切换仓库时重建；
/// 会话内缓存「当前变更集 + 基线 SHA」供 <see cref="GitReviewGetFileContent"/> 查表
/// （路径必须先在变更集里核对，不信任前端裸路径）。git 调用均为秒级内的只读命令，
/// 但大仓库首算可能数百毫秒，统一放 <see cref="Task.Run(Func{object})"/>。
/// </para>
/// <para>
/// <b>事件回推</b>：工作区变化走 <see cref="HostMessageNames.GitReviewTreeChanged"/>、
/// HEAD 变化走 <see cref="HostMessageNames.GitReviewHeadChanged"/>（watcher 内置 800ms 防抖 + 30s 轮询兜底）。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    private static readonly object GitReviewGate = new();
    private static GitReviewSession? _gitReviewSession;
    private static GitReviewChangeSet? _gitReviewChangeSet;
    private static string _gitReviewBaseSha = string.Empty;
    private static GitReviewWorkingTreeWatcher? _gitReviewWatcher;
    private static GitReviewHeadWatcher? _gitReviewHeadWatcher;

    /// <summary>
    /// gitreview 域的持久化根：<c>%LOCALAPPDATA%\Yuandl.DevTools\gitreview</c>。
    /// </summary>
    private static string GitReviewAppDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Yuandl.DevTools");

    // ---------------------------------------------------------------------
    // 仓库管理
    // ---------------------------------------------------------------------

    /// <summary>
    /// 引导：读已登记仓库与活动仓库；活动仓库存在时初始化会话（不加载变更集，等前端拉）。
    /// </summary>
    public Task<string> GitReviewBootstrap()
    {
        return Task.Run(async () =>
        {
            try
            {
                var store = new GitReviewSettingsStore(GitReviewAppDataDir);
                GitReviewSettings s = await store.LoadAsync();
                if (!string.IsNullOrEmpty(s.ActiveRepo) && Directory.Exists(s.ActiveRepo))
                {
                    await GitReviewOpenSessionAsync(s.ActiveRepo);
                }
                return BridgeResult.OkJson(new { repos = s.Repos, activeRepo = s.ActiveRepo });
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJsonFromException("GitReviewFailed", ex);
            }
        });
    }

    /// <summary>
    /// 登记并打开仓库（目录必须是 git 仓库根或其子目录）。
    /// </summary>
    public Task<string> GitReviewAddRepo(string path)
    {
        return Task.Run(async () =>
        {
            try
            {
                string repoRoot = await GitReviewResolveRepoRootAsync(path);
                var store = new GitReviewSettingsStore(GitReviewAppDataDir);
                GitReviewSettings s = await store.LoadAsync();
                if (!s.Repos.Any(r => string.Equals(r.Path, repoRoot, StringComparison.OrdinalIgnoreCase)))
                {
                    s.Repos.Add(new GitReviewRepoInfo
                    {
                        Path = repoRoot,
                        Name = Path.GetFileName(repoRoot.TrimEnd(Path.DirectorySeparatorChar)),
                        AddedAt = DateTime.UtcNow.ToString("o"),
                    });
                }
                s.ActiveRepo = repoRoot;
                await store.SaveAsync(s);
                await GitReviewOpenSessionAsync(repoRoot);
                return BridgeResult.OkJson(new { repoRoot, name = Path.GetFileName(repoRoot) });
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJsonFromException("GitReviewFailed", ex);
            }
        });
    }

    /// <summary>
    /// 切换活动仓库（须已登记或为合法仓库目录）。
    /// </summary>
    public Task<string> GitReviewSelectRepo(string path)
    {
        return Task.Run(async () =>
        {
            try
            {
                string repoRoot = await GitReviewResolveRepoRootAsync(path);
                var store = new GitReviewSettingsStore(GitReviewAppDataDir);
                GitReviewSettings s = await store.LoadAsync();
                s.ActiveRepo = repoRoot;
                await store.SaveAsync(s);
                await GitReviewOpenSessionAsync(repoRoot);
                return BridgeResult.OkJson(new { repoRoot });
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJsonFromException("GitReviewFailed", ex);
            }
        });
    }

    /// <summary>移除已登记仓库（不删文件；若是活动仓库一并清掉会话）。</summary>
    public Task<string> GitReviewRemoveRepo(string path)
    {
        return Task.Run(async () =>
        {
            try
            {
                var store = new GitReviewSettingsStore(GitReviewAppDataDir);
                GitReviewSettings s = await store.LoadAsync();
                s.Repos.RemoveAll(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));
                if (string.Equals(s.ActiveRepo, path, StringComparison.OrdinalIgnoreCase))
                {
                    s.ActiveRepo = string.Empty;
                    lock (GitReviewGate)
                    {
                        DisposeGitReviewWatchers();
                        _gitReviewSession = null;
                        _gitReviewChangeSet = null;
                        _gitReviewBaseSha = string.Empty;
                    }
                }
                await store.SaveAsync(s);
                return BridgeResult.OkJson(new { removed = true });
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJsonFromException("GitReviewFailed", ex);
            }
        });
    }

    // ---------------------------------------------------------------------
    // 变更集
    // ---------------------------------------------------------------------

    /// <summary>
    /// 列出「HEAD → 工作区」的未提交改动，并缓存为当前变更集。
    /// </summary>
    public Task<string> GitReviewListChanges()
    {
        return Task.Run(async () =>
        {
            try
            {
                GitReviewSession session = GitReviewEnsureSession();
                string head = await session.Commands.GetHeadShaAsync();
                var svc = new GitReviewWorkingTreeService(session.Commands);
                GitReviewChangeSet cs = await svc.BuildAsync(session.RepoRoot, head);
                lock (GitReviewGate)
                {
                    _gitReviewChangeSet = cs;
                    _gitReviewBaseSha = head;
                }
                return BridgeResult.OkJson(new { changeSet = ToDto(cs), headSha = head });
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJsonFromException("GitReviewFailed", ex);
            }
        });
    }

    /// <summary>
    /// 列出全部已跟踪文件（「显示未改动文件」模式用）。
    /// </summary>
    public Task<string> GitReviewListAllFiles()
    {
        return Task.Run(async () =>
        {
            try
            {
                GitReviewSession session = GitReviewEnsureSession();
                GitReviewResult r = await session.Commands.LsFilesAsync();
                if (r.ExitCode != 0)
                {
                    throw new GitReviewException("GitFailed", "git ls-files failed");
                }
                List<string> paths = GitReviewEncoding.SplitNul(r.StdOut)
                    .Select(GitReviewEncoding.Decode)
                    .Where(p => p.Length > 0)
                    .OrderBy(p => p, StringComparer.Ordinal)
                    .ToList();
                return BridgeResult.OkJson(new { files = paths });
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJsonFromException("GitReviewFailed", ex);
            }
        });
    }

    /// <summary>
    /// 列出最近提交历史。
    /// </summary>
    public Task<string> GitReviewListCommits()
    {
        return Task.Run(async () =>
        {
            try
            {
                GitReviewSession session = GitReviewEnsureSession();
                var svc = new GitReviewCommitService(session.Commands);
                List<GitReviewCommitInfo> commits = await svc.ListAsync(50);
                return BridgeResult.OkJson(new
                {
                    commits = commits.Select(c => new { c.Sha, c.Short, c.Message, c.Author, c.DateIso }).ToList(),
                });
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJsonFromException("GitReviewFailed", ex);
            }
        });
    }

    /// <summary>
    /// 查看某个提交 → 工作区的变更集（提交历史模式）。
    /// </summary>
    public Task<string> GitReviewGetCommitDiff(string sha)
    {
        return Task.Run(async () =>
        {
            try
            {
                GitReviewSession session = GitReviewEnsureSession();
                if (!GitReviewPathGuard.IsHexSha(sha))
                {
                    throw new GitReviewException("BadRev", "invalid commit reference");
                }
                var svc = new GitReviewCommitService(session.Commands);
                GitReviewChangeSet cs = await svc.BuildForBaseAsync(session.RepoRoot, sha);
                lock (GitReviewGate)
                {
                    _gitReviewChangeSet = cs;
                    _gitReviewBaseSha = sha;
                }
                return BridgeResult.OkJson(new { changeSet = ToDto(cs) });
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJsonFromException("GitReviewFailed", ex);
            }
        });
    }

    // ---------------------------------------------------------------------
    // 文件内容 / 写盘
    // ---------------------------------------------------------------------

    /// <summary>
    /// 取文件两侧内容（diff 与编辑共用）。路径先在当前变更集里查表；
    /// 查不到时按「未改动文件」处理（old=new=磁盘内容，仍校验在仓库内）。
    /// </summary>
    public Task<string> GitReviewGetFileContent(string path)
    {
        return Task.Run(async () =>
        {
            try
            {
                GitReviewSession session = GitReviewEnsureSession();
                GitReviewChangeSet? cs;
                string baseSha;
                lock (GitReviewGate)
                {
                    cs = _gitReviewChangeSet;
                    baseSha = _gitReviewBaseSha;
                }
                if (cs is null || string.IsNullOrEmpty(baseSha))
                {
                    throw new GitReviewException("NoChanges", "change set not loaded yet");
                }

                var svc = new GitReviewFileContentService(session.Commands);
                GitReviewChangeEntry? entry = cs.Entries.FirstOrDefault(e => e.Path == path);
                GitReviewFileContent content = entry is null
                    ? await svc.GetUnchangedAsync(path, session.RepoRoot)
                    : await svc.GetAsync(entry, baseSha, session.RepoRoot);

                string full = GitReviewPathGuard.EnsureWithinRepo(session.RepoRoot, path);
                var fi = new FileInfo(full);
                return BridgeResult.OkJson(new
                {
                    oldText = content.OldText,
                    newText = content.NewText,
                    binary = content.Binary,
                    truncated = content.Truncated,
                    language = content.Language,
                    encoding = content.EncodingName,
                    size = fi.Exists ? fi.Length : 0,
                    modifiedUtc = fi.Exists ? fi.LastWriteTimeUtc.ToString("o") : null,
                });
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJsonFromException("GitReviewFailed", ex);
            }
        });
    }

    /// <summary>
    /// 保存编辑后的文件。按「探测到的原编码」写回（UTF-8 / UTF-8 BOM / UTF-16 / GB18030），
    /// 原子替换；保存前后都校验路径不越界。
    /// </summary>
    public Task<string> GitReviewSaveFile(string path, string content)
    {
        return Task.Run(() =>
        {
            try
            {
                GitReviewSession session = GitReviewEnsureSession();
                string full = GitReviewPathGuard.EnsureWithinRepo(session.RepoRoot, path);
                if (!File.Exists(full))
                {
                    throw new GitReviewException("NotFound", "file not found: " + path);
                }
                // 保留原编码：保存前重新探测（文件可能被外部改过编码）
                string encodingName = GitReviewEncoding.Detect(File.ReadAllBytes(full));
                GitReviewEncoding.WriteWithEncoding(full, content, encodingName);
                return BridgeResult.OkJson(new { saved = true, encoding = encodingName });
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJsonFromException("GitReviewFailed", ex);
            }
        });
    }

    /// <summary>
    /// 删除变更条目对应的文件（右键菜单；目录递归）。二次确认在前端。
    /// </summary>
    public Task<string> GitReviewDeleteFile(string path)
    {
        return Task.Run(() =>
        {
            try
            {
                GitReviewSession session = GitReviewEnsureSession();
                string full = GitReviewPathGuard.EnsureWithinRepo(session.RepoRoot, path);
                if (File.Exists(full))
                {
                    File.Delete(full);
                }
                else if (Directory.Exists(full))
                {
                    Directory.Delete(full, true);
                }
                else
                {
                    throw new GitReviewException("NotFound", "file not found: " + path);
                }
                return BridgeResult.OkJson(new { deleted = true });
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJsonFromException("GitReviewFailed", ex);
            }
        });
    }

    // ---------------------------------------------------------------------
    // 内部
    // ---------------------------------------------------------------------

    /// <summary>把目录（或目录内任意路径）解析到仓库根；不是仓库时抛 NotARepo。</summary>
    private static async Task<string> GitReviewResolveRepoRootAsync(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            throw new GitReviewException("NoRepo", "directory not found");
        }
        string full = Path.GetFullPath(path);
        if (!await GitReviewCommands.IsGitRepoAsync(full))
        {
            throw new GitReviewException("NotARepo", "not a git repository");
        }
        GitReviewResult r = await new GitReviewRunner(full).RunAsync(["rev-parse", "--show-toplevel"]);
        if (r.ExitCode != 0)
        {
            throw new GitReviewException("NotARepo", "not a git repository");
        }
        return GitReviewEncoding.Decode(r.StdOut).Trim().Replace('/', Path.DirectorySeparatorChar);
    }

    /// <summary>打开（或重建）活动仓库会话：初始化基线 + 启动双 watcher。</summary>
    private async Task GitReviewOpenSessionAsync(string repoRoot)
    {
        var session = new GitReviewSession(repoRoot, GitReviewAppDataDir);
        await session.InitializeAsync();
        lock (GitReviewGate)
        {
            DisposeGitReviewWatchers();
            _gitReviewSession = session;
            _gitReviewChangeSet = null;
            _gitReviewBaseSha = string.Empty;
            _gitReviewWatcher = new GitReviewWorkingTreeWatcher(repoRoot, OnGitReviewTreeChangedAsync);
            _gitReviewWatcher.Start();
            _gitReviewHeadWatcher = new GitReviewHeadWatcher(repoRoot, OnGitReviewHeadChangedAsync);
            _gitReviewHeadWatcher.Start(string.Empty); // 首次轮询会以实际 HEAD 为准
        }
    }

    private async Task OnGitReviewTreeChangedAsync()
    {
        try
        {
            GitReviewSession? session;
            lock (GitReviewGate)
            {
                session = _gitReviewSession;
            }
            if (session is null)
            {
                return;
            }
            string head = await session.Commands.GetHeadShaAsync();
            var svc = new GitReviewWorkingTreeService(session.Commands);
            GitReviewChangeSet cs = await svc.BuildAsync(session.RepoRoot, head);
            lock (GitReviewGate)
            {
                _gitReviewChangeSet = cs;
                _gitReviewBaseSha = head;
            }
            _eventHub.Publish(HostMessageNames.GitReviewTreeChanged, new { repoRoot = session.RepoRoot, count = cs.Entries.Count });
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[GitReview] 工作区变化处理失败：{ex.Message}");
        }
    }

    private async Task OnGitReviewHeadChangedAsync()
    {
        try
        {
            GitReviewSession? session;
            lock (GitReviewGate)
            {
                session = _gitReviewSession;
            }
            if (session is null)
            {
                return;
            }
            await session.Baseline.UpdateLastSeenAsync();
            string head = await session.Commands.GetHeadShaAsync();
            _eventHub.Publish(HostMessageNames.GitReviewHeadChanged, new { repoRoot = session.RepoRoot, headSha = head });
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[GitReview] HEAD 变化处理失败：{ex.Message}");
        }
    }

    private static void DisposeGitReviewWatchers()
    {
        _gitReviewWatcher?.Dispose();
        _gitReviewWatcher = null;
        _gitReviewHeadWatcher?.Dispose();
        _gitReviewHeadWatcher = null;
    }

    /// <summary>取当前会话；未选择仓库时抛 NoRepo。</summary>
    private static GitReviewSession GitReviewEnsureSession()
    {
        GitReviewSession? session;
        lock (GitReviewGate)
        {
            session = _gitReviewSession;
        }
        return session ?? throw new GitReviewException("NoRepo", "no repository selected");
    }

    /// <summary>ChangeSet → 前端 DTO（状态转小写字符串，不把枚举数字泄漏给前端）。</summary>
    private static object ToDto(GitReviewChangeSet cs) => new
    {
        repoRoot = cs.RepoRoot,
        baseSha = cs.BaseSha,
        targetSha = cs.TargetSha,
        baseShort = cs.BaseShort,
        targetShort = cs.TargetShort,
        nonFastForward = cs.NonFastForward,
        truncated = cs.Truncated,
        totalInsertions = cs.TotalInsertions,
        totalDeletions = cs.TotalDeletions,
        entries = cs.Entries.Select(e => new
        {
            path = e.Path,
            oldPath = e.OldPath,
            status = e.Status.ToString().ToLowerInvariant(),
            score = e.Score,
            insertions = e.Insertions,
            deletions = e.Deletions,
            binary = e.Binary,
        }).ToList(),
    };
}
