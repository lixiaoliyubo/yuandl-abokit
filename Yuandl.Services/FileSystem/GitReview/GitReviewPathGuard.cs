using System.Text.RegularExpressions;

namespace Yuandl.Services.FileSystem.GitReview;

/// <summary>
/// 路径与引用校验（移植自 GitDiffReviewer PathGuard，§7.7）：
/// 前端传来的 path 一律不信任 —— 所有落盘动作前必须先过这里。
/// </summary>
public static class GitReviewPathGuard
{
    private static readonly Regex ShaHex = new("^[0-9a-fA-F]{7,64}$", RegexOptions.Compiled);

    /// <summary>
    /// 把相对路径拼到 repoRoot 下并校验不越界，返回安全的绝对路径。
    /// </summary>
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

    /// <summary>rev 必须是 7~64 位 hex。</summary>
    public static bool IsHexSha(string s) =>
        !string.IsNullOrEmpty(s) && ShaHex.IsMatch(s);
}
