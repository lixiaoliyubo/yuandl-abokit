// 【模块】src/Yuandl.Services/Gif/GifHelper.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System;
using System.Drawing;
using System.IO;

#nullable disable

namespace Yuandl.Services.Gif;

/// <summary>
/// 图片文件工具：扩展名判定、无句柄泄漏地加载图片、按文件路径创建目录。
/// </summary>
public class GifHelper
{
    /// <summary>
    /// 视为图片的扩展名白名单（小写、不含点）。
    /// </summary>
    public static readonly string[] ImageFileExtensions =
        {"jpg", "jpeg", "png", "apng", "gif", "bmp", "ico", "tif", "tiff"};

    /// <summary>
    /// 判断文件是否属于支持的图片类型（只看扩展名，不检查文件是否存在）。
    /// </summary>
    /// <param name="filePath">文件路径或文件名。</param>
    /// <returns>扩展名在 <see cref="ImageFileExtensions"/> 中时为 <c>true</c>。</returns>
    //Is File an Image
    public static bool IsImage(string filePath)
    {
        return CheckExtension(filePath, ImageFileExtensions);
    }

    /// <summary>
    /// 判断文件扩展名是否在给定集合中（不区分大小写）。
    /// </summary>
    /// <param name="filePath">文件路径或文件名。</param>
    /// <param name="extensions">允许的扩展名集合（不含点）。</param>
    /// <returns>命中集合时为 <c>true</c>；路径无扩展名时为 <c>false</c>。</returns>
    //Check if extension is one of parameter extensions
    public static bool CheckExtension(string filePath, IEnumerable<string> extensions)
    {
        string ext = GetFilenameExtension(filePath);

        return !string.IsNullOrEmpty(ext) &&
               extensions.Any(x => ext.Equals(x, StringComparison.InvariantCultureIgnoreCase));
    }

    /// <summary>
    /// 取文件扩展名（不含点，保留原大小写）。
    /// </summary>
    /// <param name="filePath">文件路径或文件名。</param>
    /// <returns>最后一个点之后的部分；路径为空或没有点时返回 <c>null</c>。</returns>
    //Get extension of file
    public static string GetFilenameExtension(string filePath)
    {
        if (!string.IsNullOrEmpty(filePath))
        {
            int pos = filePath.LastIndexOf('.');

            if (pos >= 0) return filePath.Substring(pos + 1);
        }

        return null;
    }

    /// <summary>
    /// 把图片读进内存流再解码，避免 <c>Image.FromFile</c> 长期占用文件句柄。
    /// </summary>
    /// <param name="filePath">图片文件绝对路径。</param>
    /// <returns>加载成功的图片；路径为空、不是图片、文件不存在或解码失败时返回 <c>null</c>。</returns>
    //Load image without garbage leak
    public static Image LoadImage(string filePath)
    {
        try
        {
            if (!string.IsNullOrEmpty(filePath) && IsImage(filePath) && File.Exists(filePath))
                return Image.FromStream(new MemoryStream(File.ReadAllBytes(filePath)));
        }
        catch (Exception e)
        {
            AppLog.Warn(e.Message);
        }

        return null;
    }

    /// <summary>
    /// 按文件路径创建其所在目录（目录已存在时什么也不做）。
    /// </summary>
    /// <param name="path">文件路径或目录路径；为空时直接返回。</param>
    //Create a Directory from File Path
    public static void CreateDirectoryFromFilePath(string path)
    {
        if (!string.IsNullOrEmpty(path)) CreateDirectoryFromDirectoryPath(Path.GetDirectoryName(path));
    }

    /// <summary>
    /// 创建目录（不存在才创建，创建失败只记警告不抛出）。
    /// </summary>
    /// <param name="path">目录绝对路径；为空时直接返回。</param>
    public static void CreateDirectoryFromDirectoryPath(string path)
    {
        if (!string.IsNullOrEmpty(path) && !Directory.Exists(path))
            try
            {
                Directory.CreateDirectory(path);
            }
            catch (Exception e)
            {
                AppLog.Warn(e.Message);
            }
    }
}
