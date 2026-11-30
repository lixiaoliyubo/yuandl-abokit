// 【模块】src/Yuandl.Services/FileSystem/GitReview/GitReviewSession.cs
// 【前端入口】经宿主桥接 NativeBridge.GitReview 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
namespace Yuandl.Services.FileSystem.GitReview;

/// <summary>
/// 按活动仓库组装的服务会话（移植自 GitDiffReviewer RepoSession）：切换仓库时重建。
/// </summary>
public sealed class GitReviewSession
{
    /// <summary>
    /// 仓库根绝对路径。
    /// </summary>
    public string RepoRoot { get; }

    /// <summary>
    /// 命令白名单出口。
    /// </summary>
    public GitReviewCommands Commands { get; }

    /// <summary>
    /// 基线状态机。
    /// </summary>
    public GitReviewBaselineService Baseline { get; }

    /// <summary>
    /// 构造会话（同步部分；<see cref="InitializeAsync"/> 完成初始化）。
    /// </summary>
    /// <param name="repoRoot">仓库根目录绝对路径。</param>
    /// <param name="appDataDir">应用数据根目录，用于存放基线文件。</param>
    public GitReviewSession(string repoRoot, string appDataDir)
    {
        RepoRoot = repoRoot;
        var runner = new GitReviewRunner(repoRoot);
        Commands = new GitReviewCommands(runner);
        Baseline = new GitReviewBaselineService(repoRoot, Commands, appDataDir);
    }

    /// <summary>
    /// 初始化基线状态（切换仓库后调用一次）。
    /// </summary>
    /// <returns>初始化后的基线状态，含已确认与待确认的变更记录。</returns>
    public Task<GitReviewBaselineState> InitializeAsync() => Baseline.InitializeAsync();
}
