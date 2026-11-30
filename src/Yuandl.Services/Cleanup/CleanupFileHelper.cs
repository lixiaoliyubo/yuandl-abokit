// 【模块】src/Yuandl.Services/Cleanup/CleanupFileHelper.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.IO;
namespace Yuandl.Services.Cleanup;

/// <summary>
/// 清理服务所需的最小文件工具集。
/// </summary>
internal static class CleanupFileHelper
{
    /// <summary>
    /// 把字节数格式化为人类可读大小（B/KB/MB/GB，最多两位小数）。
    /// </summary>
    /// <param name="bytes">字节数，负数按 0 附近的原值直接格式化。</param>
    /// <returns>形如 <c>1.25 MB</c> 的文本，单位最大到 GB。</returns>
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

    /// <summary>
    /// 删除文件；失败返回 false（不抛异常）。
    /// </summary>
    /// <param name="filePath">文件绝对路径。</param>
    /// <returns>删除成功返回 <c>true</c>；被占用、无权限或路径不存在时返回 <c>false</c>。</returns>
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

    /// <summary>
    /// 递归删除目录；失败返回 false（不抛异常）。
    /// </summary>
    /// <param name="dirPath">目录绝对路径。</param>
    /// <returns>删除成功返回 <c>true</c>；有文件被占用、无权限或目录不存在时返回 <c>false</c>。</returns>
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

    /// <summary>
    /// 递归计算目录总大小；目录不存在或不可访问时返回 0（或已累计值）。
    /// </summary>
    /// <param name="path">目录绝对路径。</param>
    /// <returns>目录下所有可访问文件的字节数之和。</returns>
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
