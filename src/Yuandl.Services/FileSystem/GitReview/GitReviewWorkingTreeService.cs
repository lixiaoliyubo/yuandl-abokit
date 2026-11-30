// 【模块】src/Yuandl.Services/FileSystem/GitReview/GitReviewWorkingTreeService.cs
// 【前端入口】经宿主桥接 NativeBridge.GitReview 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.IO;

namespace Yuandl.Services.FileSystem.GitReview;

/// <summary>
/// 计算「工作区 vs HEAD（或指定基线）」的未提交改动：已跟踪文件的修改/删除/重命名
/// + 未跟踪的新文件（当作 Added，行数读盘统计）。只读，不写仓库。
/// </summary>
/// <param name="cmds"><c>git</c> 命令执行器，本服务在其之上只做解析与组装，不直接起进程。</param>
public sealed class GitReviewWorkingTreeService(GitReviewCommands cmds)
{
    /// <summary>
    /// 构建「HEAD → 工作区」变更集。
    /// </summary>
    /// <param name="repoRoot">仓库根目录绝对路径。</param>
    /// <param name="headSha">HEAD 提交 SHA，作为基线。</param>
    /// <param name="maxFiles">最多返回的条目数，超出则截断并置 <c>Truncated</c>。</param>
    /// <returns>变更集；条目按路径规则排序。</returns>
    public Task<GitReviewChangeSet> BuildAsync(string repoRoot, string headSha, int maxFiles = 3000) =>
        BuildCoreAsync(repoRoot, headSha, async () => await cmds.WorkTreeNameStatusAsync(), maxFiles);

    /// <summary>
    /// 对比任意基线（commit/HEAD）与工作区（提交历史模式用）。
    /// </summary>
    /// <param name="repoRoot">仓库根目录绝对路径。</param>
    /// <param name="baseSha">基线提交 SHA。</param>
    /// <param name="maxFiles">最多返回的条目数，超出则截断并置 <c>Truncated</c>。</param>
    /// <returns>基线与工作区的变更集。</returns>
    public Task<GitReviewChangeSet> BuildForBaseAsync(string repoRoot, string baseSha, int maxFiles = 3000) =>
        BuildCoreAsync(repoRoot, baseSha, async () => await cmds.DiffNameStatusAsync(baseSha), maxFiles);

    /// <summary>
    /// name-status + numstat + 未跟踪文件三段合并后组装。
    /// </summary>
    /// <param name="repoRoot">仓库根目录绝对路径。</param>
    /// <param name="baseSha">基线提交 SHA，用于回填变更集字段。</param>
    /// <param name="nameStatusSource">产出 name-status 结果的异步数据源。</param>
    /// <param name="maxFiles">最多返回的条目数。</param>
    /// <returns>合并去重后的变更集，含总增删行数。</returns>
    private async Task<GitReviewChangeSet> BuildCoreAsync(
        string repoRoot, string baseSha, Func<Task<GitReviewResult>> nameStatusSource, int maxFiles)
    {
        GitReviewResult ns = await nameStatusSource();
        Dictionary<string, GitReviewChangeEntry> entries = GitReviewChangeSetService.ParseNameStatus(ns.StdOut);

        GitReviewResult nst = await cmds.WorkTreeNumStatAsync();
        GitReviewChangeSetService.MergeNumStat(nst.StdOut, entries);

        // 未跟踪文件：当作 Added，行数读盘统计
        GitReviewResult ut = await cmds.ListUntrackedAsync();
        List<string> untracked = GitReviewEncoding.SplitNul(ut.StdOut)
            .Select(GitReviewEncoding.Decode)
            .Where(p => p.Length > 0)
            .ToList();
        foreach (string p in untracked)
        {
            if (entries.ContainsKey(p))
            {
                continue;
            }
            string full = GitReviewPathGuard.EnsureWithinRepo(repoRoot, p);
            int lines = CountLines(full, out bool binary);
            entries[p] = new GitReviewChangeEntry(p, null, GitReviewChangeStatus.Added, null, lines, 0, binary);
        }

        List<GitReviewChangeEntry> all = GitReviewChangeSorter.Sort(entries.Values);
        bool truncated = all.Count > maxFiles;
        List<GitReviewChangeEntry> page = truncated ? all.Take(maxFiles).ToList() : all;
        return new GitReviewChangeSet(
            RepoRoot: repoRoot,
            BaseSha: baseSha,
            TargetSha: "WORKTREE",
            BaseShort: baseSha[..Math.Min(7, baseSha.Length)],
            TargetShort: "WORKTREE",
            NonFastForward: false,
            Truncated: truncated,
            Entries: page,
            TotalInsertions: all.Sum(e => e.Insertions),
            TotalDeletions: all.Sum(e => e.Deletions));
    }

    /// <summary>
    /// 统计文本文件的行数（按 <c>\n</c> 计数）。
    /// </summary>
    /// <param name="fullPath">文件绝对路径。</param>
    /// <param name="binary">是否为二进制文件（超过 5MB 或前 8KB 含 NUL 即判定为二进制）。</param>
    /// <returns>行数；二进制、文件不存在或读取失败返回 0。</returns>
    private static int CountLines(string fullPath, out bool binary)
    {
        binary = false;
        try
        {
            if (!File.Exists(fullPath))
            {
                return 0;
            }
            var info = new FileInfo(fullPath);
            if (info.Length > 5 << 20)
            {
                binary = true;
                return 0;
            }
            byte[] bytes = File.ReadAllBytes(fullPath);
            // 含 NUL 视为二进制
            for (int i = 0; i < Math.Min(bytes.Length, 8000); i++)
            {
                if (bytes[i] == 0)
                {
                    binary = true;
                    return 0;
                }
            }
            string text = GitReviewEncoding.Decode(bytes);
            return text.Count(c => c == '\n');
        }
        catch (Exception)
        {
            return 0;
        }
    }
}
