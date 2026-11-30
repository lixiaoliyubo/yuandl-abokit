// 【模块】src/Yuandl.Services/FileSystem/GitReview/GitReviewPathGuard.cs
// 【前端入口】经宿主桥接 NativeBridge.GitReview 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Text.RegularExpressions;

namespace Yuandl.Services.FileSystem.GitReview;

/// <summary>
/// 路径与引用校验（移植自 GitDiffReviewer PathGuard，）：
/// 前端传来的 path 一律不信任 —— 所有落盘动作前必须先过这里。
/// </summary>
public static class GitReviewPathGuard
{
    /// <summary>
    /// 仓库根目录校验的正则：7~64 位十六进制提交号。
    /// </summary>
    private static readonly Regex ShaHex = new("^[0-9a-fA-F]{7,64}$", RegexOptions.Compiled);

    /// <summary>
    /// 把相对路径拼到 repoRoot 下并校验不越界，返回安全的绝对路径。
    /// </summary>
    /// <param name="repoRoot">仓库根目录绝对路径。</param>
    /// <param name="relativePath">仓库内相对路径（可含 <c>..</c>，但结果不得越界）。</param>
    /// <returns>规范化后的绝对路径。</returns>
    public static string EnsureWithinRepo(string repoRoot, string relativePath)
    {
        string full = Path.GetFullPath(Path.Combine(repoRoot, relativePath));
        string rel = Path.GetRelativePath(repoRoot, full);
        if (rel.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(rel))
        {
            throw new GitReviewException("PathEscape", "path escapes repository root");
        }
        return full;
    }

    /// <summary>
    /// rev 必须是 7~64 位 hex。
    /// </summary>
    /// <param name="s">待校验的提交号或引用。</param>
    /// <returns>为 7~64 位十六进制串返回 true。</returns>
    public static bool IsHexSha(string s) =>
        !string.IsNullOrEmpty(s) && ShaHex.IsMatch(s);
}
