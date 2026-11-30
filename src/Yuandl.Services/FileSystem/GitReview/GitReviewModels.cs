// 【模块】src/Yuandl.Services/FileSystem/GitReview/GitReviewModels.cs
// 【前端入口】经宿主桥接 NativeBridge.GitReview 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
namespace Yuandl.Services.FileSystem.GitReview;

/// <summary>
/// 变更状态（移植自 GitDiffReviewer ChangeStatus）。
/// </summary>
public enum GitReviewChangeStatus
{
    Added,
    Modified,
    Deleted,
    Renamed,
    Copied,
    TypeChanged,
    Broken,
    Unknown,
}

/// <summary>
/// 单个文件的变更记录。
/// </summary>
/// <param name="Path">新路径，相对仓库根，正斜杠。</param>
/// <param name="OldPath">重命名/复制的旧路径。</param>
/// <param name="Status">变更状态。</param>
/// <param name="Score">重命名相似度（如 "100"）。</param>
/// <param name="Insertions">新增行数。</param>
/// <param name="Deletions">删除行数。</param>
/// <param name="Binary">是否二进制文件。</param>
public sealed record GitReviewChangeEntry(
    string Path,
    string? OldPath,
    GitReviewChangeStatus Status,
    string? Score,
    int Insertions,
    int Deletions,
    bool Binary);

/// <summary>
/// 一次「基线 → 目标」的变更集。
/// </summary>
/// <param name="RepoRoot">仓库根绝对路径。</param>
/// <param name="BaseSha">基线 SHA（工作区模式 = HEAD）。</param>
/// <param name="TargetSha">目标 SHA（工作区模式为 WORKTREE 标识）。</param>
/// <param name="BaseShort">基线短 SHA。</param>
/// <param name="TargetShort">目标短 SHA。</param>
/// <param name="NonFastForward">基线不是 HEAD 祖先（历史被改写）。</param>
/// <param name="Truncated">条目数是否超出上限被截断。</param>
/// <param name="Entries">变更条目（已排序、已截断）。</param>
/// <param name="TotalInsertions">总新增行数。</param>
/// <param name="TotalDeletions">总删除行数。</param>
public sealed record GitReviewChangeSet(
    string RepoRoot,
    string BaseSha,
    string TargetSha,
    string BaseShort,
    string TargetShort,
    bool NonFastForward,
    bool Truncated,
    IReadOnlyList<GitReviewChangeEntry> Entries,
    int TotalInsertions,
    int TotalDeletions);

/// <summary>
/// 取文件两侧内容的结果（给前端 diff / 编辑）。
/// </summary>
/// <param name="OldText">旧侧文本（Added 为空）。</param>
/// <param name="NewText">新侧文本（Deleted 为空）。</param>
/// <param name="OldPath">旧路径。</param>
/// <param name="NewPath">新路径。</param>
/// <param name="Binary">是否二进制。</param>
/// <param name="Truncated">是否被行数上限截断。</param>
/// <param name="Language">语言标识（前端 CodeMirror 语言映射用）。</param>
/// <param name="EncodingName">探测出的编码名（编辑保存「保留原编码」用）。</param>
public sealed record GitReviewFileContent(
    string OldText,
    string NewText,
    string OldPath,
    string NewPath,
    bool Binary,
    bool Truncated,
    string Language,
    string EncodingName);

/// <summary>
/// 已登记仓库条目（settings.json 的 repos[]）。
/// </summary>
public sealed class GitReviewRepoInfo
{
    /// <summary>
    /// 仓库根绝对路径。
    /// </summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>
    /// 显示名（目录名）。
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 添加时间（ISO8601）。
    /// </summary>
    public string AddedAt { get; set; } = string.Empty;
}

/// <summary>
/// gitreview 域的持久化设置（%LOCALAPPDATA%\Yuandl.DevTools\gitreview\settings.json）。
/// </summary>
public sealed class GitReviewSettings
{
    /// <summary>
    /// 已登记仓库列表。
    /// </summary>
    public List<GitReviewRepoInfo> Repos { get; set; } = new();

    /// <summary>
    /// 活动仓库路径。
    /// </summary>
    public string ActiveRepo { get; set; } = string.Empty;
}
