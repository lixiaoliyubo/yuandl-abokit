// 【宿主桥接】Yuandl.DevTools/Bridge/files/NativeBridge.GitReview.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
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
/// 但大仓库首算可能数百毫秒，统一放 <see cref="Task.Run(Action)"/>。
/// </para>
/// <para>
/// <b>事件回推</b>：工作区变化走 <see cref="HostMessageNames.GitReviewTreeChanged"/>、
/// HEAD 变化走 <see cref="HostMessageNames.GitReviewHeadChanged"/>（watcher 内置 800ms 防抖 + 30s 轮询兜底）。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 保护会话与变更集缓存读写的互斥锁。
    /// </summary>
    private static readonly object GitReviewGate = new();
    /// <summary>
    /// 当前活动仓库会话；未选择仓库时为 <c>null</c>。
    /// </summary>
    private static GitReviewSession? _gitReviewSession;
    /// <summary>
    /// 最近一次构建的变更集缓存，供取文件内容时查表。
    /// </summary>
    private static GitReviewChangeSet? _gitReviewChangeSet;
    /// <summary>
    /// 变更集对应的基线提交 SHA；为空串表示尚未加载变更集。
    /// </summary>
    private static string _gitReviewBaseSha = string.Empty;
    /// <summary>
    /// 工作区文件变化监听器（800ms 防抖）。
    /// </summary>
    private static GitReviewWorkingTreeWatcher? _gitReviewWatcher;
    /// <summary>
    /// HEAD 变化监听器（30s 轮询兜底）。
    /// </summary>
    private static GitReviewHeadWatcher? _gitReviewHeadWatcher;

    /// <summary>
    /// gitreview 域的持久化根：<c>%LOCALAPPDATA%\Yuandl.DevTools\gitreview</c>。
    /// </summary>
    private static string GitReviewAppDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Yuandl.DevTools");

    // 仓库管理

    /// <summary>
    /// 引导：读已登记仓库与活动仓库；活动仓库存在时初始化会话（不加载变更集，等前端拉）。
    /// </summary>
    /// <returns>成功时返回 <c>{ repos, activeRepo }</c>。</returns>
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
    /// <param name="path">仓库目录或其任意子目录的绝对路径。</param>
    /// <returns>成功时返回 <c>{ repoRoot, name }</c>；非仓库目录返回 <c>GitReviewFailed</c> 错误码。</returns>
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
    /// <param name="path">目标仓库目录或其子目录的绝对路径。</param>
    /// <returns>成功时返回 <c>{ repoRoot }</c>，并重建会话与监听器。</returns>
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

    /// <summary>
    /// 移除已登记仓库（不删文件；若是活动仓库一并清掉会话）。
    /// </summary>
    /// <param name="path">要移除的仓库根路径，与登记项做忽略大小写比较。</param>
    /// <returns>成功时返回 <c>{ removed: true }</c>。</returns>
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

    // 变更集

    /// <summary>
    /// 列出「HEAD → 工作区」的未提交改动，并缓存为当前变更集。
    /// </summary>
    /// <returns>成功时返回 <c>{ changeSet, headSha }</c>。</returns>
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
    /// <returns>成功时返回 <c>{ files }</c>，路径按序号排序。</returns>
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
    /// <returns>成功时返回 <c>{ commits }</c>，最多 50 条，含 SHA、短 SHA、说明、作者与 ISO 时间。</returns>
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
    /// <param name="sha">提交 SHA（仅允许十六进制字符）。</param>
    /// <returns>成功时返回 <c>{ changeSet }</c>；SHA 非法返回 <c>BadRev</c> 错误码。</returns>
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

    // 文件内容 / 写盘

    /// <summary>
    /// 取文件两侧内容（diff 与编辑共用）。路径先在当前变更集里查表；
    /// 查不到时按「未改动文件」处理（old=new=磁盘内容，仍校验在仓库内）。
    /// </summary>
    /// <param name="path">仓库内相对路径。</param>
    /// <returns>成功时返回新旧文本、是否二进制、是否截断、语言、编码、大小与修改时间。</returns>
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
    /// <param name="path">仓库内相对路径。</param>
    /// <param name="content">新的文件全文。</param>
    /// <returns>成功时返回 <c>{ saved: true, encoding }</c>；文件不存在返回 <c>NotFound</c>。</returns>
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
    /// <param name="path">仓库内相对路径，可为文件或目录。</param>
    /// <returns>成功时返回 <c>{ deleted: true }</c>；目标不存在返回 <c>NotFound</c>。</returns>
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

    // 内部

    /// <summary>
    /// 把目录（或目录内任意路径）解析到仓库根；不是仓库时抛 NotARepo。
    /// </summary>
    /// <param name="path">目录路径，可为仓库内任意子目录，也可为 <c>null</c>。</param>
    /// <returns>仓库根的绝对路径（分隔符已归一）。</returns>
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

    /// <summary>
    /// 打开（或重建）活动仓库会话：初始化基线 + 启动双 watcher。
    /// </summary>
    /// <param name="repoRoot">已确认的仓库根绝对路径。</param>
    /// <returns>异步任务；会话初始化失败时异常向上抛出，由调用方决定是否提示。</returns>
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

    /// <summary>
    /// 工作区变化回调：重建变更集缓存并向 <c>gitReview.treeChanged</c> 推送条目数。
    /// </summary>
    /// <returns>异步任务；异常已在内部捕获并降级为警告日志，不会向外抛出。</returns>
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

    /// <summary>
    /// HEAD 变化回调：更新基线时间戳并向 <c>gitReview.headChanged</c> 推送新 SHA。
    /// </summary>
    /// <returns>异步任务；异常已在内部捕获并降级为警告日志，不会向外抛出。</returns>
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

    /// <summary>
    /// 停止并释放两个文件监听器，随后置空引用（调用方需持有 <see cref="GitReviewGate"/>）。
    /// </summary>
    private static void DisposeGitReviewWatchers()
    {
        _gitReviewWatcher?.Dispose();
        _gitReviewWatcher = null;
        _gitReviewHeadWatcher?.Dispose();
        _gitReviewHeadWatcher = null;
    }

    /// <summary>
    /// 取当前会话；未选择仓库时抛 NoRepo。
    /// </summary>
    /// <returns>当前活动会话。</returns>
    private static GitReviewSession GitReviewEnsureSession()
    {
        GitReviewSession? session;
        lock (GitReviewGate)
        {
            session = _gitReviewSession;
        }
        return session ?? throw new GitReviewException("NoRepo", "no repository selected");
    }

    /// <summary>
    /// ChangeSet → 前端 DTO（状态转小写字符串，不把枚举数字泄漏给前端）。
    /// </summary>
    /// <param name="cs">要转换的变更集。</param>
    /// <returns>字段为小驼峰、状态为小写字符串的匿名对象，供前端直接消费。</returns>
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
