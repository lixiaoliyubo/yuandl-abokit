using System.Globalization;
using System.Text.RegularExpressions;

namespace Yuandl.Services.FileSystem.GitReview;

/// <summary>一条提交历史记录。</summary>
/// <param name="Sha">全量 SHA。</param>
/// <param name="Short">短 SHA。</param>
/// <param name="Message">提交主题。</param>
/// <param name="Author">作者。</param>
/// <param name="DateIso">ISO8601 日期。</param>
public sealed record GitReviewCommitInfo(string Sha, string Short, string Message, string Author, string DateIso);

/// <summary>
/// 列出提交历史，并构建某个 commit 相对于工作区的变更集（移植自 GitDiffReviewer CommitService）。
/// </summary>
public sealed class GitReviewCommitService(GitReviewCommands cmds)
{
    /// <summary>最近 count 条提交（%H / %h / %an / %aI / %s，单元分隔符切分）。</summary>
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
