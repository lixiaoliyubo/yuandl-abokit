// 【模块】src/Yuandl.Services/FileSystem/BundleStatsService.cs
// 【前端入口】经宿主桥接 NativeBridge.BundleStats 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.IO;

namespace Yuandl.Services.FileSystem;

/// <summary>
/// Bundle / 产物目录体积统计（纯 <c>System.IO</c> 扫描，不做任何聚合 —— 聚合由前端完成）。
/// </summary>
/// <remarks>
/// 设计取向：
/// <list type="bullet">
/// <item>宿主只回「相对路径 + 字节数」的平铺清单；按扩展名/目录聚合、树图布局、排序占比
///       都是纯展示逻辑，放前端做可以让 treemap 交互（下钻、切换维度）不经过桥往返。</item>
/// <item>文件数上限（<see cref="MaxFiles"/>）保护桥序列化体积：超大仓库（如带 .git 的整仓）
///       按路径升序截断并置 <c>truncated</c>，前端给出提示。</item>
/// </list>
/// </remarks>
public static class BundleStatsService
{
    /// <summary>
    /// 返回文件数上限（超过即截断，防止单次桥调用序列化几十 MB）。
    /// </summary>
    private const int MaxFiles = 50_000;

    /// <summary>
    /// 跳过的目录名（与位置无关地匹配，任何层级命中都整棵剪枝）。
    /// </summary>
    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git",
        ".hg",
        ".svn",
        "node_modules",
    };

    /// <summary>
    /// 扫描目录，返回全部文件的相对路径与字节数。
    /// </summary>
    /// <param name="folder">待扫描目录（须存在）。</param>
    /// <param name="cancellationToken">取消令牌（页面「停止」按钮）。取消时返回已收集的部分结果（<see cref="BundleScanResult.Canceled"/>）。</param>
    /// <returns>统计结果（含截断标记）。</returns>
    /// <exception cref="DirectoryNotFoundException">目录不存在。</exception>
    public static BundleScanResult Scan(string folder, CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(folder))
        {
            throw new DirectoryNotFoundException(folder);
        }

        string root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var files = new List<BundleFileDto>(MaxFiles);
        long total = 0;
        bool truncated = false;
        bool canceled = false;

        try
        {
        var queue = new Queue<string>();
        queue.Enqueue(root);
        while (queue.Count > 0 && !truncated)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string current = queue.Dequeue();
            foreach (string sub in Directory.EnumerateDirectories(current))
            {
                if (SkipDirs.Contains(Path.GetFileName(sub)))
                {
                    continue;
                }

                queue.Enqueue(sub);
            }

            foreach (string file in Directory.EnumerateFiles(current))
            {
                // 每 64 个文件查一次取消
                if ((files.Count & 0x3F) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }
                long length;
                try
                {
                    length = new FileInfo(file).Length;
                }
                catch (IOException)
                {
                    // 文件刚好被占用/删除：体积记 0 但保留条目，不让整个扫描失败
                    length = 0;
                }

                string relative = file.Length > root.Length
                    ? file[(root.Length + 1)..].Replace('\\', '/')
                    : Path.GetFileName(file);
                files.Add(new BundleFileDto(relative, length));
                total += length;
                if (files.Count >= MaxFiles)
                {
                    truncated = true;
                    break;
                }
            }
        }
        }
        catch (OperationCanceledException)
        {
            // 取消不是错误：保留已收集的部分清单
            canceled = true;
        }

        files.Sort(static (a, b) => string.CompareOrdinal(a.Path, b.Path));
        return new BundleScanResult(
            root.Replace('\\', '/'),
            total,
            files.Count,
            truncated,
            canceled,
            files);
    }
}

/// <summary>
/// 扫描输入参数。
/// </summary>
/// <param name="Folder">目录绝对路径。</param>
public sealed record BundleScanOptions(string Folder);

/// <summary>
/// 单个文件的统计条目。
/// </summary>
/// <param name="Path">相对目录根的路径（正斜杠分隔）。</param>
/// <param name="Size">字节数。</param>
public sealed record BundleFileDto(string Path, long Size);

/// <summary>
/// 扫描结果。
/// </summary>
/// <param name="Folder">实际扫描的目录（归一化后）。</param>
/// <param name="TotalBytes">文件总字节数。</param>
/// <param name="FileCount">文件数。</param>
/// <param name="Truncated">是否因达到 <c>MaxFiles</c> 截断。</param>
/// <param name="Canceled">是否被用户取消（true 时 Files 是部分结果）。</param>
/// <param name="Files">文件清单（按路径排序）。</param>
public sealed record BundleScanResult(
    string Folder,
    long TotalBytes,
    int FileCount,
    bool Truncated,
    bool Canceled,
    IReadOnlyList<BundleFileDto> Files);
