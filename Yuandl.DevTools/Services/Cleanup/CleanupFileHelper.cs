using System.IO;
namespace Yuandl.DevTools.Services.Cleanup;

/// <summary>
/// 清理服务所需的最小文件工具集。
/// </summary>
/// <remarks>
/// 迁移自旧工程 <c>Yuandl.Common/Helper/FileHelper.cs</c> 中被清理服务引用的四个方法，
/// **逐行搬运**（含"删除失败不抛异常，返回 false"的语义）。
/// 未整体搬运 FileHelper —— 其余方法与清理无关，避免引入死代码。
/// </remarks>
internal static class CleanupFileHelper
{
    /// <summary>把字节数格式化为人类可读大小（B/KB/MB/GB，最多两位小数）。</summary>
    public static string FormatSize(long bytes)
    {
        string[] sizes = { "B", "KB", "MB", "GB" };
        int order = 0;
        double len = bytes;
        while (len >= 1024 && order < sizes.Length - 1)
        {
            order++;
            len /= 1024;
        }

        return $"{len:0.##} {sizes[order]}";
    }

    /// <summary>删除文件；失败返回 false（不抛异常）。</summary>
    public static bool DeleteFile(string filePath)
    {
        try
        {
            File.Delete(filePath);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>递归删除目录；失败返回 false（不抛异常）。</summary>
    public static bool DeleteDirectory(string dirPath)
    {
        try
        {
            Directory.Delete(dirPath, true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>递归计算目录总大小；目录不存在或不可访问时返回 0（或已累计值）。</summary>
    public static long GetDirectorySize(string path)
    {
        if (!Directory.Exists(path))
        {
            return 0;
        }

        long totalSize = 0;
        try
        {
            foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                try
                {
                    totalSize += new FileInfo(file).Length;
                }
                catch
                {
                    // 单个文件不可访问时跳过，不影响整体统计
                }
            }
        }
        catch
        {
            // 目录不可访问时返回已累计的大小
        }

        return totalSize;
    }
}
