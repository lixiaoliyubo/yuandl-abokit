namespace Yuandl.Services.FileSystem.GitReview;

/// <summary>
/// 变更集排序（移植自 GitReviewChangeSorter）：状态优先级 M → A → D → R → C → 其它，
/// 同状态按路径升序。纯函数。
/// </summary>
public static class GitReviewChangeSorter
{
    private static int Rank(GitReviewChangeStatus s) => s switch
    {
        GitReviewChangeStatus.Modified => 0,
        GitReviewChangeStatus.Added => 1,
        GitReviewChangeStatus.Deleted => 2,
        GitReviewChangeStatus.Renamed => 3,
        GitReviewChangeStatus.Copied => 4,
        _ => 5,
    };

    /// <summary>按状态优先级 + 路径排序。</summary>
    public static List<GitReviewChangeEntry> Sort(IEnumerable<GitReviewChangeEntry> entries) =>
        entries
            .OrderBy(e => Rank(e.Status))
            .ThenBy(e => e.Path, StringComparer.Ordinal)
            .ToList();
}

/// <summary>
/// 计算「基线 → 目标」变更集（移植自 GitDiffReviewer ChangeSetService）。
/// 只解析 git 的 -z 输出，不做任何写操作。
/// </summary>
public sealed class GitReviewChangeSetService(GitReviewCommands cmds)
{
    /// <summary>构建「base → head」变更集（超 maxFiles 截断）。</summary>
    public async Task<GitReviewChangeSet> BuildAsync(string repoRoot, string baseSha, string headSha, int maxFiles = 3000)
    {
        bool nonFastForward;
        try
        {
            nonFastForward = !await cmds.IsAncestorAsync(baseSha, headSha);
        }
        catch (Exception)
        {
            nonFastForward = false;
        }

        GitReviewResult ns = await cmds.DiffNameStatusAsync(baseSha, headSha);
        Dictionary<string, GitReviewChangeEntry> entries = ParseNameStatus(ns.StdOut);

        GitReviewResult nst = await cmds.DiffNumStatAsync(baseSha, headSha);
        MergeNumStat(nst.StdOut, entries);

        return Assemble(repoRoot, baseSha, headSha, baseSha[..Math.Min(7, baseSha.Length)],
            headSha[..Math.Min(7, headSha.Length)], nonFastForward, entries, maxFiles);
    }

    /// <summary>解析 name-status -z：状态、路径（R/C 为 状态、旧路径、新路径）。</summary>
    public static Dictionary<string, GitReviewChangeEntry> ParseNameStatus(byte[] buf)
    {
        List<byte[]> tokens = GitReviewEncoding.SplitNul(buf);
        var dict = new Dictionary<string, GitReviewChangeEntry>(StringComparer.Ordinal);
        int i = 0;
        while (i < tokens.Count)
        {
            string statusTok = GitReviewEncoding.Decode(tokens[i++]);
            if (statusTok.Length == 0)
            {
                break;
            }

            char statusChar = char.ToUpperInvariant(statusTok[0]);
            string? score = statusTok.Length > 1 ? statusTok[1..] : null;

            string? oldPath = null;
            string newPath;
            if (statusChar is 'R' or 'C')
            {
                if (i + 1 >= tokens.Count)
                {
                    break;
                }
                oldPath = GitReviewEncoding.Decode(tokens[i++]);
                newPath = GitReviewEncoding.Decode(tokens[i++]);
            }
            else
            {
                newPath = GitReviewEncoding.Decode(tokens[i++]);
            }

            var status = statusChar switch
            {
                'M' => GitReviewChangeStatus.Modified,
                'A' => GitReviewChangeStatus.Added,
                'D' => GitReviewChangeStatus.Deleted,
                'R' => GitReviewChangeStatus.Renamed,
                'C' => GitReviewChangeStatus.Copied,
                'T' => GitReviewChangeStatus.TypeChanged,
                'U' => GitReviewChangeStatus.Broken,
                _ => GitReviewChangeStatus.Unknown,
            };

            dict[newPath] = new GitReviewChangeEntry(newPath, oldPath, status, score, 0, 0, false);
        }
        return dict;
    }

    /// <summary>合并 numstat -z：填充增删行数与 binary 标记。</summary>
    public static void MergeNumStat(byte[] buf, Dictionary<string, GitReviewChangeEntry> entries)
    {
        List<byte[]> tokens = GitReviewEncoding.SplitNul(buf);
        int i = 0;
        while (i < tokens.Count)
        {
            string head = GitReviewEncoding.Decode(tokens[i++]);
            if (head.Length == 0)
            {
                break;
            }

            string[] tab = head.Split('\t');
            if (tab.Length < 3)
            {
                continue;
            }

            string addTok = tab[0];
            string delTok = tab[1];
            string path = tab[2];
            bool binary = addTok == "-" && delTok == "-";
            int add = binary ? 0 : int.Parse(addTok, System.Globalization.CultureInfo.InvariantCulture);
            int del = binary ? 0 : int.Parse(delTok, System.Globalization.CultureInfo.InvariantCulture);

            string newPath;
            if (path.Length == 0)
            {
                // rename：本 token 后空路径，紧跟旧路径、新路径
                if (i + 1 >= tokens.Count)
                {
                    break;
                }
                i++; // 跳过旧路径
                newPath = GitReviewEncoding.Decode(tokens[i++]);
            }
            else
            {
                newPath = path;
            }

            if (entries.TryGetValue(newPath, out GitReviewChangeEntry? old))
            {
                entries[newPath] = old with { Insertions = add, Deletions = del, Binary = binary };
            }
        }
    }

    /// <summary>排序 + 截断 + 汇总行数，组装 ChangeSet。</summary>
    private static GitReviewChangeSet Assemble(
        string repoRoot, string baseSha, string targetSha, string baseShort, string targetShort,
        bool nonFastForward, Dictionary<string, GitReviewChangeEntry> entries, int maxFiles)
    {
        List<GitReviewChangeEntry> all = GitReviewChangeSorter.Sort(entries.Values);
        bool truncated = all.Count > maxFiles;
        List<GitReviewChangeEntry> page = truncated ? all.Take(maxFiles).ToList() : all;

        return new GitReviewChangeSet(
            RepoRoot: repoRoot,
            BaseSha: baseSha,
            TargetSha: targetSha,
            BaseShort: baseShort,
            TargetShort: targetShort,
            NonFastForward: nonFastForward,
            Truncated: truncated,
            Entries: page,
            TotalInsertions: all.Sum(e => e.Insertions),
            TotalDeletions: all.Sum(e => e.Deletions));
    }
}
