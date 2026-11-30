// 【模块】src/Yuandl.Services/FileSystem/GitReview/GitReviewChangeSetService.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
namespace Yuandl.Services.FileSystem.GitReview;

/// <summary>
/// 变更集排序（移植自 GitReviewChangeSorter）：状态优先级 M → A → D → R → C → 其它，
/// 同状态按路径升序。纯函数。
/// </summary>
public static class GitReviewChangeSorter
{
    /// <summary>
    /// 取某变更状态的排序权重。
    /// </summary>
    /// <param name="s">git 变更状态。</param>
    /// <returns>权重，0 = 修改、1 = 新增、2 = 删除、3 = 重命名、4 = 复制、5 = 其它（越小越靠前）。</returns>
    private static int Rank(GitReviewChangeStatus s) => s switch
    {
        GitReviewChangeStatus.Modified => 0,
        GitReviewChangeStatus.Added => 1,
        GitReviewChangeStatus.Deleted => 2,
        GitReviewChangeStatus.Renamed => 3,
        GitReviewChangeStatus.Copied => 4,
        _ => 5,
    };

    /// <summary>
    /// 按状态优先级 + 路径排序。
    /// </summary>
    /// <param name="entries">待排序的变更条目。</param>
    /// <returns>按「状态权重 → 路径序号」排好的新列表，不修改入参。</returns>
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
/// <param name="cmds">git 命令执行器，本服务只通过它读取引用与 diff。</param>
public sealed class GitReviewChangeSetService(GitReviewCommands cmds)
{
    /// <summary>
    /// 构建「base → head」变更集（超 maxFiles 截断）。
    /// </summary>
    /// <param name="repoRoot">仓库工作区根目录的绝对路径。</param>
    /// <param name="baseSha">基线提交 SHA（完整 40 位）。</param>
    /// <param name="headSha">目标提交 SHA（完整 40 位）。</param>
    /// <param name="maxFiles">返回条目上限，超出时 <c>Truncated</c> 为 <see langword="true"/>；默认 3000。</param>
    /// <returns>排序并截断后的变更集，含总增删行数。</returns>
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

    /// <summary>
    /// 解析 name-status -z：状态、路径（R/C 为 状态、旧路径、新路径）。
    /// </summary>
    /// <param name="buf">git <c>diff --name-status -z</c> 的原始字节输出。</param>
    /// <returns>以新路径为键的变更条目表（增删行数暂为 0，待 <see cref="MergeNumStat"/> 填充）。</returns>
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

    /// <summary>
    /// 合并 numstat -z：填充增删行数与 binary 标记。
    /// </summary>
    /// <param name="buf">git <c>diff --numstat -z</c> 的原始字节输出。</param>
    /// <param name="entries">待就地更新的变更条目表（键为新路径）；表里没有的路径会被忽略。</param>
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

    /// <summary>
    /// 排序 + 截断 + 汇总行数，组装 ChangeSet。
    /// </summary>
    /// <param name="repoRoot">仓库工作区根目录。</param>
    /// <param name="baseSha">基线提交完整 SHA。</param>
    /// <param name="targetSha">目标提交完整 SHA。</param>
    /// <param name="baseShort">基线 SHA 的 7 位短形式。</param>
    /// <param name="targetShort">目标 SHA 的 7 位短形式。</param>
    /// <param name="nonFastForward">head 是否为 base 的非快进后继（true 表示无法线性合并）。</param>
    /// <param name="entries">解析出的全部变更条目（未排序）。</param>
    /// <param name="maxFiles">返回条目上限。</param>
    /// <returns>组装好的变更集；总增删行数按<b>全部</b>条目统计，不受截断影响。</returns>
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
