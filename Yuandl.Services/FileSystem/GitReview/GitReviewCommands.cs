using System.Text.RegularExpressions;

namespace Yuandl.Services.FileSystem.GitReview;

/// <summary>
/// git 命令白名单封装（移植自 GitDiffReviewer GitCommands，§7.2 —— 只有只读命令）。
/// name-status / numstat 的结构化解析在 <see cref="GitReviewChangeSetService"/>。
/// </summary>
public sealed class GitReviewCommands(GitReviewRunner runner)
{
    private static readonly Regex ShaHex = new("^[0-9a-fA-F]{7,64}$", RegexOptions.Compiled);

    /// <summary>当前 HEAD 的 40 位 SHA；目录不是仓库时抛 <c>NotARepo</c>。</summary>
    public async Task<string> GetHeadShaAsync()
    {
        GitReviewResult r = await runner.RunAsync(["rev-parse", "HEAD"]);
        if (r.ExitCode != 0)
        {
            throw new GitReviewException("NotARepo", "not a git repository");
        }
        return GitReviewEncoding.Decode(r.StdOut).Trim();
    }

    /// <summary>校验 rev 指向一个 commit，返回 40 位 SHA。</summary>
    public async Task<string> VerifyCommitAsync(string rev)
    {
        if (!ShaHex.IsMatch(rev))
        {
            throw new GitReviewException("BadRev", "invalid commit reference");
        }
        GitReviewResult r = await runner.RunAsync(["rev-parse", "--verify", "--end-of-options", $"{rev}^{{commit}}"]);
        if (r.ExitCode != 0)
        {
            throw new GitReviewException("BaselineGone", "baseline commit no longer exists");
        }
        return GitReviewEncoding.Decode(r.StdOut).Trim();
    }

    /// <summary>祖先判断：true=是祖先 / false=非祖先。</summary>
    public async Task<bool> IsAncestorAsync(string a, string b)
    {
        GitReviewResult r = await runner.RunAsync(["merge-base", "--is-ancestor", a, b]);
        return r.ExitCode == 0; // 1 = 非祖先
    }

    /// <summary>变更清单（name-status，-z 原始字节）。</summary>
    public Task<GitReviewResult> DiffNameStatusAsync(string a, string b) =>
        runner.RunAsync(["diff", "--no-ext-diff", "--no-textconv", "--find-renames=50%", "--name-status", "-z", a, b]);

    /// <summary>
    /// 变更清单（name-status，-z）：基线 → <b>工作区</b>。
    /// 🔴 不能复用双参数版本传空串 —— git 会把空串当 rev 报 <c>ambiguous argument</c>。
    /// </summary>
    public Task<GitReviewResult> DiffNameStatusAsync(string a) =>
        runner.RunAsync(["diff", "--no-ext-diff", "--no-textconv", "--find-renames=50%", "--name-status", "-z", a]);

    /// <summary>增删行数（numstat，-z 原始字节）。</summary>
    public Task<GitReviewResult> DiffNumStatAsync(string a, string b) =>
        runner.RunAsync(["diff", "--no-ext-diff", "--no-textconv", "--find-renames=50%", "--numstat", "-z", a, b]);

    /// <summary>增删行数（numstat，-z）：基线 → 工作区（单参数，理由同上）。</summary>
    public Task<GitReviewResult> DiffNumStatAsync(string a) =>
        runner.RunAsync(["diff", "--no-ext-diff", "--no-textconv", "--find-renames=50%", "--numstat", "-z", a]);

    /// <summary>取 sha 处 path 的原始字节内容。</summary>
    public Task<GitReviewResult> ShowFileAsync(string sha, string path) =>
        runner.RunAsync(["show", $"{sha}:{path}"]);

    /// <summary>自定义 format 的 log。</summary>
    public Task<GitReviewResult> LogFormatAsync(string format, int n = 50) =>
        runner.RunAsync(["log", "-n", n.ToString(), $"--format={format}", "HEAD"]);

    /// <summary>工作区 vs HEAD 的 name-status（含已暂存+未暂存，不含未跟踪文件）。</summary>
    public Task<GitReviewResult> WorkTreeNameStatusAsync() =>
        runner.RunAsync(["diff", "--no-ext-diff", "--no-textconv", "--find-renames=50%", "--name-status", "-z", "HEAD"]);

    /// <summary>工作区 vs HEAD 的 numstat。</summary>
    public Task<GitReviewResult> WorkTreeNumStatAsync() =>
        runner.RunAsync(["diff", "--no-ext-diff", "--no-textconv", "--find-renames=50%", "--numstat", "-z", "HEAD"]);

    /// <summary>未跟踪文件列表（不含 .gitignore），-z 原始字节。</summary>
    public Task<GitReviewResult> ListUntrackedAsync() =>
        runner.RunAsync(["ls-files", "--others", "--exclude-standard", "-z"]);

    /// <summary>所有已跟踪文件列表，-z 原始字节。</summary>
    public Task<GitReviewResult> LsFilesAsync() =>
        runner.RunAsync(["ls-files", "-z"]);

    /// <summary>判断目录是否为 git 仓库（rev-parse --git-dir 成功即认为 是）。</summary>
    public static async Task<bool> IsGitRepoAsync(string path)
    {
        try
        {
            GitReviewResult r = await new GitReviewRunner(path).RunAsync(["rev-parse", "--git-dir"]);
            return r.ExitCode == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
