// 【模块】src/Yuandl.Services/FileSystem/GitReview/GitReviewCommitService.cs
// 【前端入口】经宿主桥接 NativeBridge.GitReview 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Globalization;
using System.Text.RegularExpressions;

namespace Yuandl.Services.FileSystem.GitReview;

/// <summary>
/// 一条提交历史记录。
/// </summary>
/// <param name="Sha">全量 SHA。</param>
/// <param name="Short">短 SHA。</param>
/// <param name="Message">提交主题。</param>
/// <param name="Author">作者。</param>
/// <param name="DateIso">ISO8601 日期。</param>
public sealed record GitReviewCommitInfo(string Sha, string Short, string Message, string Author, string DateIso);

/// <summary>
/// 列出提交历史，并构建某个 commit 相对于工作区的变更集（移植自 GitDiffReviewer CommitService）。
/// </summary>
/// <param name="cmds">Git 命令封装（用于执行 <c>log</c> / <c>diff</c> 等子命令）。</param>
public sealed class GitReviewCommitService(GitReviewCommands cmds)
{
    /// <summary>
    /// 最近 count 条提交（%H / %h / %an / %aI / %s，单元分隔符切分）。
    /// </summary>
    /// <param name="count">最多返回的提交条数，默认 50。</param>
    /// <returns>提交列表，最新在前；git 命令失败时返回空列表。</returns>
    public async Task<List<GitReviewCommitInfo>> ListAsync(int count = 50)
    {
        GitReviewResult r = await cmds.LogFormatAsync("%H%x1f%h%x1f%an%x1f%aI%x1f%s", count);
        if (r.ExitCode != 0)
        {
            return [];
        }
        string text = GitReviewEncoding.Decode(r.StdOut);
        var list = new List<GitReviewCommitInfo>();
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = line.Split('\x1f');
            if (parts.Length < 5)
            {
                continue;
            }
            list.Add(new GitReviewCommitInfo(parts[0], parts[1], parts[4], parts[2], parts[3]));
        }
        return list;
    }

    /// <summary>
    /// 构建「选中 commit → 工作区」的变更集（base=commit，new 侧读磁盘），
    /// 供「提交历史模式」复用工作区对比逻辑。
    /// </summary>
    /// <param name="repoRoot">仓库根目录绝对路径。</param>
    /// <param name="baseSha">作为对比基准的提交 SHA。</param>
    /// <param name="maxFiles">最多返回的变更文件数，默认 3000；超出即置 <c>Truncated</c>。</param>
    /// <returns>基准为指定 commit、目标为工作区（<c>WORKTREE</c>）的变更集。</returns>
    public async Task<GitReviewChangeSet> BuildForBaseAsync(string repoRoot, string baseSha, int maxFiles = 3000)
    {
        GitReviewResult ns = await cmds.DiffNameStatusAsync(baseSha);
        Dictionary<string, GitReviewChangeEntry> entries = GitReviewChangeSetService.ParseNameStatus(ns.StdOut);
        GitReviewResult nst = await cmds.DiffNumStatAsync(baseSha);
        GitReviewChangeSetService.MergeNumStat(nst.StdOut, entries);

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
}
