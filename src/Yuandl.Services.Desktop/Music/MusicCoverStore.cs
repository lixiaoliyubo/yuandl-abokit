// 【模块】src/Yuandl.Services.Desktop/Music/MusicCoverStore.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.IO;

namespace Yuandl.Services.Desktop.Music;

/// <summary>
/// 歌曲封面缓存 —— 统一落在 <c>cache/covers</c>，按稳定键命名，供前端经虚拟主机直接加载。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么必须落盘</b>：云搜索给的封面是远程 URL（会过期、离线不可用），本地文件的封面
/// 藏在 ID3/FLAC 标签里（WebView2 根本读不到）。两种来源都先变成**本地图片文件**，
/// 界面上就只剩一条「文件名 → 虚拟主机 URL」的路径，各处播放界面共用同一份缓存。
/// </para>
/// <para>
/// 🔴 <b>命名口径</b>：<c>&lt;键&gt;.&lt;扩展名&gt;</c>，键由调用方给（本地歌 <c>local{Id}</c>、
/// 云歌 <c>cloud{散列}</c>），同一首歌反复导入/下载只会覆盖同一份文件，不会攒垃圾。
/// </para>
/// <para>
/// 🔴 <b>失败约定</b>：全部安静失败（返回 <see langword="null"/>）—— 封面是增强，
/// 读不到不能打断导入、下载或播放主流程。
/// </para>
/// </remarks>
internal static class MusicCoverStore
{
    /// <summary>
    /// 封面缓存目录（<c>cache/covers</c>，与音频缓存 <c>cache/songs</c> 同级）。
    /// </summary>
    public static string Directory => Path.Combine(AppContext.BaseDirectory, "cache", "covers");

    /// <summary>
    /// 按稳定键查已有封面文件。
    /// </summary>
    /// <param name="fileKey">稳定键（不含扩展名，如 <c>local1000000001</c>）。</param>
    /// <returns>已存在的封面绝对路径；没有则返回 <see langword="null"/>。</returns>
    public static string? FindExisting(string fileKey)
    {
        try
        {
            if (!System.IO.Directory.Exists(Directory))
            {
                return null;
            }

            foreach (string path in System.IO.Directory.EnumerateFiles(Directory, fileKey + ".*"))
            {
                if (Path.GetFileNameWithoutExtension(path) == fileKey)
                {
                    return path;
                }
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 删除某个键下的全部封面文件（换封面/移除封面时先把旧图清掉，避免残留图被 <see cref="FindExisting"/> 命中）。
    /// </summary>
    /// <remarks>
    /// 同一键可能因为图片类型不同留下多份（历史是 jpg、后来换成 png），所以按通配枚举后逐个删；
    /// 删不掉（被占用）就算了 —— 下次同键写入会覆盖同名文件。
    /// </remarks>
    /// <param name="fileKey">稳定键（不含扩展名）。</param>
    public static void Remove(string fileKey)
    {
        try
        {
            if (!System.IO.Directory.Exists(Directory))
            {
                return;
            }

            foreach (string path in System.IO.Directory.EnumerateFiles(Directory, fileKey + ".*"))
            {
                if (Path.GetFileNameWithoutExtension(path) == fileKey)
                {
                    File.Delete(path);
                }
            }
        }
        catch
        {
            // 删不掉不影响"没有封面"这个结果：调用方随后会把库里的路径置空
        }
    }

    /// <summary>
    /// 把图片字节写成 <c>&lt;键&gt;.&lt;扩展名&gt;</c>（临时文件 → 覆盖替换）。
    /// </summary>
    /// <param name="fileKey">稳定键（不含扩展名）。</param>
    /// <param name="data">图片原始字节（空数组直接返回 <see langword="null"/>）。</param>
    /// <returns>落盘后的绝对路径；写入失败返回 <see langword="null"/>。</returns>
    public static string? Save(string fileKey, byte[] data)
    {
        if (data.Length == 0)
        {
            return null;
        }

        string target = Path.Combine(Directory, fileKey + GuessExtension(data));
        string temp = target + ".writing";
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            File.WriteAllBytes(temp, data);
            File.Move(temp, target, overwrite: true);
            return target;
        }
        catch
        {
            try
            {
                File.Delete(temp);
            }
            catch
            {
                // 临时文件也删不掉：留给下次覆盖，不抛
            }

            return null;
        }
    }

    /// <summary>
    /// 找一首本地歌的封面并复制进缓存：内嵌图优先，其次同名/同目录图片。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>为什么还要看磁盘图片</b>：实测本机 <c>G:\歌曲</c> 的 mp3/m4a **一个内嵌封面都没有**
    /// （网络下载的老资源普遍如此）。用户自己放的 <c>song.jpg</c>、<c>cover.jpg</c>、<c>folder.jpg</c>
    /// 是这类文件的唯一封面来源，不认它的话本地歌永远是渐变占位。
    /// </remarks>
    /// <param name="audioPath">音频文件绝对路径。</param>
    /// <param name="fileKey">稳定键（决定缓存文件名）。</param>
    /// <returns>落盘后的封面绝对路径；两个来源都没有返回 <see langword="null"/>。</returns>
    public static string? FindCoverFor(string audioPath, string fileKey)
    {
        string? embedded = ExtractEmbedded(audioPath, fileKey);
        if (embedded is not null)
        {
            return embedded;
        }

        string? beside = FindImageBeside(audioPath);
        if (beside is null)
        {
            return null;
        }

        try
        {
            return Save(fileKey, File.ReadAllBytes(beside));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 找音频旁的封面图：先同名（<c>song.mp3</c> → <c>song.jpg</c>），再目录惯例名。
    /// </summary>
    /// <param name="audioPath">音频文件绝对路径。</param>
    /// <returns>图片绝对路径；没有返回 <see langword="null"/>。</returns>
    private static string? FindImageBeside(string audioPath)
    {
        string[] extensions = [".jpg", ".jpeg", ".png", ".webp", ".bmp"];
        try
        {
            string? dir = Path.GetDirectoryName(audioPath);
            if (string.IsNullOrEmpty(dir))
            {
                return null;
            }

            string stem = Path.GetFileNameWithoutExtension(audioPath);
            foreach (string extension in extensions)
            {
                string candidate = Path.Combine(dir, stem + extension);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            // 专辑目录惯例名（foobar / PotPlayer / 各类音乐库管理软件都这么放）
            foreach (string name in new[] { "cover", "folder", "front", "album", "albumart" })
            {
                foreach (string extension in extensions)
                {
                    string candidate = Path.Combine(dir, name + extension);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 读音频内嵌封面（ID3 APIC / FLAC PICTURE / MP4 covr，TagLib 统一映射到 <c>Tag.Pictures</c>）。
    /// </summary>
    /// <remarks>
    /// 优先 <c>FrontCover</c>（大量文件除封面外还塞了艺人照、Logo，拿第一张常常拿错）。
    /// </remarks>
    /// <param name="audioPath">音频文件绝对路径。</param>
    /// <param name="fileKey">稳定键（决定缓存文件名）。</param>
    /// <returns>落盘后的封面绝对路径；无内嵌图或读取失败返回 <see langword="null"/>。</returns>
    private static string? ExtractEmbedded(string audioPath, string fileKey)
    {
        try
        {
            using TagLib.File file = TagLib.File.Create(audioPath);
            TagLib.IPicture? picture = file.Tag?.Pictures.FirstOrDefault(a => a.Type == TagLib.PictureType.FrontCover)
                                       ?? file.Tag?.Pictures.FirstOrDefault(a => a.Data?.Data.Length > 0);
            byte[]? data = picture?.Data?.Data;
            return data is null ? null : Save(fileKey, data);
        }
        catch
        {
            // 不支持的格式 / 损坏文件 / 无标签 —— 封面增强不背这个锅
            return null;
        }
    }

    /// <summary>
    /// 按文件头嗅探图片类型（HTTP 响应头里的 MIME 常与内容不符，内容才是准的）。
    /// </summary>
    /// <param name="data">图片原始字节。</param>
    /// <returns>含点扩展名（默认 <c>.jpg</c>）。</returns>
    private static string GuessExtension(byte[] data)
    {
        if (data.Length >= 8
            && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47)
        {
            return ".png";
        }

        if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
        {
            return ".jpg";
        }

        if (data.Length >= 6
            && data[0] == 0x47 && data[1] == 0x49 && data[2] == 0x46)
        {
            return ".gif";
        }

        if (data.Length >= 2 && data[0] == 0x42 && data[1] == 0x4D)
        {
            return ".bmp";
        }

        if (data.Length >= 12
            && data[0] == 0x52 && data[1] == 0x49 && data[2] == 0x46 && data[3] == 0x46
            && data[8] == 0x57 && data[9] == 0x45 && data[10] == 0x42 && data[11] == 0x50)
        {
            return ".webp";
        }

        return ".jpg";
    }
}
