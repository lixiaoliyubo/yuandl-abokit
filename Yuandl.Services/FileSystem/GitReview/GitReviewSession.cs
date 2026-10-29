namespace Yuandl.Services.FileSystem.GitReview;

/// <summary>
/// 按活动仓库组装的服务会话（移植自 GitDiffReviewer RepoSession）：切换仓库时重建。
/// </summary>
public sealed class GitReviewSession
{
    /// <summary>仓库根绝对路径。</summary>
    public string RepoRoot { get; }

    /// <summary>命令白名单出口。</summary>
    public GitReviewCommands Commands { get; }

    /// <summary>基线状态机。</summary>
    public GitReviewBaselineService Baseline { get; }

    /// <summary>构造会话（同步部分；<see cref="InitializeAsync"/> 完成初始化）。</summary>
    public GitReviewSession(string repoRoot, string appDataDir)
    {
        RepoRoot = repoRoot;
        var runner = new GitReviewRunner(repoRoot);
        Commands = new GitReviewCommands(runner);
        Baseline = new GitReviewBaselineService(repoRoot, Commands, appDataDir);
    }

    /// <summary>初始化基线状态（切换仓库后调用一次）。</summary>
    public Task<GitReviewBaselineState> InitializeAsync() => Baseline.InitializeAsync();
}
