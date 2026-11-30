// 【模块】src/Yuandl.Services/FileSystem/GitReview/GitReviewCommands.cs
// 【前端入口】经宿主桥接 NativeBridge.GitReview 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Text.RegularExpressions;

namespace Yuandl.Services.FileSystem.GitReview;

/// <summary>
/// git 命令白名单封装（移植自 GitDiffReviewer GitCommands， —— 只有只读命令）。
/// name-status / numstat 的结构化解析在 <see cref="GitReviewChangeSetService"/>。
/// </summary>
/// <param name="runner">指向目标仓库的 git 进程执行器。</param>
public sealed class GitReviewCommands(GitReviewRunner runner)
{
    /// <summary>
    /// 提交引用的十六进制格式校验（7~64 位）。
    /// </summary>
    private static readonly Regex ShaHex = new("^[0-9a-fA-F]{7,64}$", RegexOptions.Compiled);

    /// <summary>
    /// 当前 HEAD 的 40 位 SHA；目录不是仓库时抛 <c>NotARepo</c>。
    /// </summary>
    /// <returns>HEAD 的 40 位 SHA（已去首尾空白）。</returns>
    public async Task<string> GetHeadShaAsync()
    {
        GitReviewResult r = await runner.RunAsync(["rev-parse", "HEAD"]);
        if (r.ExitCode != 0)
        {
            throw new GitReviewException("NotARepo", "not a git repository");
        }
        return GitReviewEncoding.Decode(r.StdOut).Trim();
    }

    /// <summary>
    /// 校验 rev 指向一个 commit，返回 40 位 SHA。
    /// </summary>
    /// <param name="rev">待校验的提交引用，必须匹配 7~64 位十六进制。</param>
    /// <returns>该提交的 40 位 SHA。</returns>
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

    /// <summary>
    /// 祖先判断：true=是祖先 / false=非祖先。
    /// </summary>
    /// <param name="a">候选祖先提交（SHA 或引用）。</param>
    /// <param name="b">后代提交（SHA 或引用）。</param>
    /// <returns><see langword="true"/> 表示 <paramref name="a"/> 是 <paramref name="b"/> 的祖先。</returns>
    public async Task<bool> IsAncestorAsync(string a, string b)
    {
        GitReviewResult r = await runner.RunAsync(["merge-base", "--is-ancestor", a, b]);
        return r.ExitCode == 0; // 1 = 非祖先
    }

    /// <summary>
    /// 变更清单（name-status，-z 原始字节）。
    /// </summary>
    /// <param name="a">基线提交。</param>
    /// <param name="b">目标提交。</param>
    /// <returns>git 的原始执行结果（<c>-z</c> 分隔的字节流，需上层解析）。</returns>
    public Task<GitReviewResult> DiffNameStatusAsync(string a, string b) =>
        runner.RunAsync(["diff", "--no-ext-diff", "--no-textconv", "--find-renames=50%", "--name-status", "-z", a, b]);

    /// <summary>
    /// 变更清单（name-status，-z）：基线 → <b>工作区</b>。
    /// 🔴 不能复用双参数版本传空串 —— git 会把空串当 rev 报 <c>ambiguous argument</c>。
    /// </summary>
    /// <param name="a">基线提交。</param>
    /// <returns>git 的原始执行结果（<c>-z</c> 分隔的字节流，需上层解析）。</returns>
    public Task<GitReviewResult> DiffNameStatusAsync(string a) =>
        runner.RunAsync(["diff", "--no-ext-diff", "--no-textconv", "--find-renames=50%", "--name-status", "-z", a]);

    /// <summary>
    /// 增删行数（numstat，-z 原始字节）。
    /// </summary>
    /// <param name="a">基线提交。</param>
    /// <param name="b">目标提交。</param>
    /// <returns>git 的原始执行结果（<c>-z</c> 分隔的字节流，需上层解析）。</returns>
    public Task<GitReviewResult> DiffNumStatAsync(string a, string b) =>
        runner.RunAsync(["diff", "--no-ext-diff", "--no-textconv", "--find-renames=50%", "--numstat", "-z", a, b]);

    /// <summary>
    /// 增删行数（numstat，-z）：基线 → 工作区（单参数，理由同上）。
    /// </summary>
    /// <param name="a">基线提交。</param>
    /// <returns>git 的原始执行结果（<c>-z</c> 分隔的字节流，需上层解析）。</returns>
    public Task<GitReviewResult> DiffNumStatAsync(string a) =>
        runner.RunAsync(["diff", "--no-ext-diff", "--no-textconv", "--find-renames=50%", "--numstat", "-z", a]);

    /// <summary>
    /// 取 sha 处 path 的原始字节内容。
    /// </summary>
    /// <param name="sha">提交 SHA。</param>
    /// <param name="path">相对于仓库根的路径。</param>
    /// <returns>git 的原始执行结果；文件不存在时 <c>ExitCode</c> 非 0。</returns>
    public Task<GitReviewResult> ShowFileAsync(string sha, string path) =>
        runner.RunAsync(["show", $"{sha}:{path}"]);

    /// <summary>
    /// 自定义 format 的 log。
    /// </summary>
    /// <param name="format">git 的 <c>--format</c> 模板（如 <c>%H%x1f%an%x1f%ct</c>）。</param>
    /// <param name="n">最多返回的提交条数，默认 50。</param>
    /// <returns>git 的原始执行结果（每行一条提交）。</returns>
    public Task<GitReviewResult> LogFormatAsync(string format, int n = 50) =>
        runner.RunAsync(["log", "-n", n.ToString(), $"--format={format}", "HEAD"]);

    /// <summary>
    /// 工作区 vs HEAD 的 name-status（含已暂存+未暂存，不含未跟踪文件）。
    /// </summary>
    /// <returns>git 的原始执行结果（<c>-z</c> 分隔的字节流，需上层解析）。</returns>
    public Task<GitReviewResult> WorkTreeNameStatusAsync() =>
        runner.RunAsync(["diff", "--no-ext-diff", "--no-textconv", "--find-renames=50%", "--name-status", "-z", "HEAD"]);

    /// <summary>
    /// 工作区 vs HEAD 的 numstat。
    /// </summary>
    /// <returns>git 的原始执行结果（<c>-z</c> 分隔的字节流，需上层解析）。</returns>
    public Task<GitReviewResult> WorkTreeNumStatAsync() =>
        runner.RunAsync(["diff", "--no-ext-diff", "--no-textconv", "--find-renames=50%", "--numstat", "-z", "HEAD"]);

    /// <summary>
    /// 未跟踪文件列表（不含 .gitignore），-z 原始字节。
    /// </summary>
    /// <returns>git 的原始执行结果（<c>-z</c> 分隔的字节流，需上层解析）。</returns>
    public Task<GitReviewResult> ListUntrackedAsync() =>
        runner.RunAsync(["ls-files", "--others", "--exclude-standard", "-z"]);

    /// <summary>
    /// 所有已跟踪文件列表，-z 原始字节。
    /// </summary>
    /// <returns>git 的原始执行结果（<c>-z</c> 分隔的字节流，需上层解析）。</returns>
    public Task<GitReviewResult> LsFilesAsync() =>
        runner.RunAsync(["ls-files", "-z"]);

    /// <summary>
    /// 判断目录是否为 git 仓库（rev-parse --git-dir 成功即认为 是）。
    /// </summary>
    /// <param name="path">待检测的目录绝对路径。</param>
    /// <returns><see langword="true"/> 表示该目录位于某个 git 仓库内；探测异常时返回 <see langword="false"/>。</returns>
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
