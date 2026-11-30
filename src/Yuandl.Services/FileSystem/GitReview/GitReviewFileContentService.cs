// 【模块】src/Yuandl.Services/FileSystem/GitReview/GitReviewFileContentService.cs
// 【前端入口】经宿主桥接 NativeBridge.GitReview 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.IO;

namespace Yuandl.Services.FileSystem.GitReview;

/// <summary>
/// 取文件两侧内容给前端（移植自 GitDiffReviewer FileContentService，FR-5）：
/// git show → 解码 → 截断/二进制识别。入参 entry 必须来自当前变更集（由桥接层查表），
/// 不信任前端直接传的路径。
/// </summary>
/// <param name="cmds">git 命令执行器，用于 <c>git show</c> 读取基线内容。</param>
public sealed class GitReviewFileContentService(GitReviewCommands cmds)
{
    /// <summary>
    /// 文本内容行数上限（超出截断，避免前端渲染卡死）。
    /// </summary>
    public const int MaxLines = 20000;

    /// <summary>
    /// 取 entry 的两侧内容。
    /// </summary>
    /// <param name="entry">变更条目（来自当前变更集）。</param>
    /// <param name="baseSha">基线 SHA。</param>
    /// <param name="repoRoot">仓库根。</param>
    /// <returns>基线侧与工作区侧文本、是否二进制、是否截断、语言标识与编码名。</returns>
    public async Task<GitReviewFileContent> GetAsync(GitReviewChangeEntry entry, string baseSha, string repoRoot)
    {
        string oldPath = entry.OldPath ?? entry.Path;
        string newPath = entry.Path;

        // old 侧：Added 为空；其余从 git show baseSha:oldPath
        byte[] oldBytes = entry.Status == GitReviewChangeStatus.Added
            ? []
            : (await cmds.ShowFileAsync(baseSha, oldPath)).StdOut;

        // new 侧：Deleted 为空；其余读工作区文件（本工具的对比目标始终是磁盘内容）
        byte[] newBytes;
        if (entry.Status == GitReviewChangeStatus.Deleted)
        {
            newBytes = [];
        }
        else
        {
            string fullNew = GitReviewPathGuard.EnsureWithinRepo(repoRoot, newPath);
            newBytes = File.Exists(fullNew) ? await File.ReadAllBytesAsync(fullNew) : [];
        }

        bool binary = entry.Binary || HasNul(oldBytes) || HasNul(newBytes);
        string encodingName = GitReviewEncoding.Detect(newBytes.Length > 0 ? newBytes : oldBytes);

        if (binary)
        {
            return new GitReviewFileContent(string.Empty, string.Empty, oldPath, newPath, true, false, "plaintext", encodingName);
        }

        string oldText = GitReviewEncoding.Decode(oldBytes);
        string newText = GitReviewEncoding.Decode(newBytes);

        bool truncated = false;
        if (CountLines(oldText) > MaxLines)
        {
            oldText = TruncateLines(oldText, MaxLines);
            truncated = true;
        }
        if (CountLines(newText) > MaxLines)
        {
            newText = TruncateLines(newText, MaxLines);
            truncated = true;
        }

        return new GitReviewFileContent(oldText, newText, oldPath, newPath, false, truncated, LanguageFor(newPath), encodingName);
    }

    /// <summary>
    /// 取「未改动文件」的当前磁盘内容（old=new，供历史提交模式查看非变更文件）。
    /// </summary>
    /// <param name="path">仓库内相对路径。</param>
    /// <param name="repoRoot">仓库根，用于越界校验。</param>
    /// <returns>old 与 new 均为磁盘内容的内容对象；文件不存在时抛 <see cref="GitReviewException"/>。</returns>
    public async Task<GitReviewFileContent> GetUnchangedAsync(string path, string repoRoot)
    {
        string full = GitReviewPathGuard.EnsureWithinRepo(repoRoot, path);
        if (!File.Exists(full))
        {
            throw new GitReviewException("NotFound", "file not found: " + path);
        }
        byte[] bytes = await File.ReadAllBytesAsync(full);
        bool binary = HasNul(bytes);
        string encodingName = GitReviewEncoding.Detect(bytes);
        if (binary)
        {
            return new GitReviewFileContent(string.Empty, string.Empty, path, path, true, false, "plaintext", encodingName);
        }
        string text = GitReviewEncoding.Decode(bytes);
        bool truncated = false;
        if (CountLines(text) > MaxLines)
        {
            text = TruncateLines(text, MaxLines);
            truncated = true;
        }
        return new GitReviewFileContent(text, text, path, path, false, truncated, LanguageFor(path), encodingName);
    }

    /// <summary>
    /// 判断字节序列中是否含 NUL（二进制文件的粗略判据）。
    /// </summary>
    /// <param name="b">待检查的字节序列。</param>
    /// <returns>含 <c>0x00</c> 字节时为 <c>true</c>。</returns>
    private static bool HasNul(byte[] b)
    {
        for (int i = 0; i < b.Length; i++)
        {
            if (b[i] == 0)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 统计文本行数（按 <c>\n</c> 计数，空串为 0）。
    /// </summary>
    /// <param name="s">待统计的文本。</param>
    /// <returns>行数，空串返回 <c>0</c>。</returns>
    private static int CountLines(string s)
    {
        if (s.Length == 0)
        {
            return 0;
        }
        int n = 1;
        foreach (char c in s)
        {
            if (c == '\n')
            {
                n++;
            }
        }
        return n;
    }

    /// <summary>
    /// 保留前 <paramref name="max"/> 行，其余丢弃。
    /// </summary>
    /// <param name="s">原始文本。</param>
    /// <param name="max">保留的最大行数，含末尾换行。</param>
    /// <returns>截断后的文本；不足 <paramref name="max"/> 行时原样返回。</returns>
    private static string TruncateLines(string s, int max)
    {
        int count = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\n')
            {
                count++;
                if (count >= max)
                {
                    return s[..(i + 1)];
                }
            }
        }
        return s;
    }

    /// <summary>
    /// 扩展名 → 前端 CodeMirror 语言标识（见 utils/codeLanguages.ts 的 CodeLanguage 类型）。
    /// </summary>
    /// <param name="path">文件路径，仅取扩展名。</param>
    /// <returns>CodeMirror 语言标识；未知扩展名返回 <c>plaintext</c>。</returns>
    private static string LanguageFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".cs" => "csharp",
        ".ts" or ".mts" or ".cts" => "typescript",
        ".tsx" => "typescript",
        ".js" or ".jsx" or ".mjs" or ".cjs" => "javascript",
        ".vue" or ".html" or ".htm" or ".xml" or ".svg" or ".xaml" => "xml",
        ".json" or ".jsonc" => "json",
        ".yml" or ".yaml" => "yaml",
        ".py" => "plaintext",
        ".java" => "java",
        ".c" or ".h" or ".cpp" or ".hpp" or ".cc" => "cpp",
        ".go" => "go",
        ".rs" => "plaintext",
        ".php" => "php",
        ".css" or ".scss" or ".less" => "css",
        ".sql" => "sql",
        _ => "plaintext",
    };
}
