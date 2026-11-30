// 【模块】src/Yuandl.Services.Desktop/Music/LocalLibraryFile.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Yuandl.Services.Desktop.Music;

/// <summary>
/// 本地曲库的一条记录（不入数据库 —— 本地文件上云没有意义，见 #R3）。
/// </summary>
/// <param name="Id">合成主键：恒为 ≤ -1,000,000,000 的负数（与「仅缓存」云歌曲的 -1 递减段隔离）。</param>
/// <param name="Path">音频文件绝对路径（播放 / 歌词同名 .lrc 都以它为根）。</param>
/// <param name="SongName">展示名（导入时取文件名）。</param>
/// <param name="DurationSeconds">时长秒。</param>
/// <param name="FormatSongTime">格式化时长 <c>mm:ss</c>。</param>
/// <param name="Lyric">歌词 LRC 原文（导入时同名 .lrc / 内嵌标签，可空）。</param>
/// <param name="IsLike">收藏标记（本地歌的收藏**只存本地**，不进库）。</param>
/// <param name="AddedAt">导入时间（ISO 8601，仅排查用）。</param>
/// <param name="CoverPath">封面缓存绝对路径（导入时从文件内嵌图抽取，可空）。</param>
public sealed record LocalSongEntry(
    int Id,
    string Path,
    string SongName,
    double DurationSeconds,
    string FormatSongTime,
    string? Lyric,
    bool IsLike,
    string AddedAt,
    string? CoverPath = null);

/// <summary>
/// 本地曲库的落盘存储 —— <c>%LOCALAPPDATA%\Yuandl.DevTools\music\local-library.json</c>。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么本地歌不进数据库</b>：数据库会随「数据库同步」整表搬到云端，而本地音频文件
/// 根本不在云端 —— 同步过去的行是死数据。歌单 / 收藏等**云端才有意义**的状态继续走
/// <c>Music_Info</c>；本地歌的清单与收藏放这份 JSON，换库 / 清库都不受影响。
/// </para>
/// <para>
/// <b>写法</b>与 <c>HotkeyCacheFile</c> 同款：版本化 JSON、先写临时文件再原子替换；
/// 读写都由 <see cref="MusicPlayerSession"/> 单线程调用，无需加锁。
/// </para>
/// </remarks>
public static class LocalLibraryFile
{
    /// <summary>本地合成 Id 的下界（含）—— 本地歌 Id 恒 ≤ 此值。</summary>
    public const int LocalIdFloor = -1_000_000_000;

    /// <summary>文件格式版本（结构变更时递增）。</summary>
    private const int Version = 1;

    /// <summary>
    /// 本地曲库所在目录：<c>%LOCALAPPDATA%\Yuandl.DevTools\music</c>。
    /// </summary>
    private static string StoreDir =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Yuandl.DevTools",
            "music");

    /// <summary>
    /// 本地曲库文件全路径：<see cref="StoreDir"/> 下的 <c>local-library.json</c>。
    /// </summary>
    private static string StorePath => Path.Combine(StoreDir, "local-library.json");

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>读整个本地曲库（文件缺失 / 损坏回空清单，不抛错阻断播放页）。</summary>
    /// <returns>记录清单。</returns>
    public static List<LocalSongEntry> Load()
    {
        try
        {
            if (!File.Exists(StorePath))
            {
                return [];
            }

            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(StorePath));
            JsonElement items = doc.RootElement.GetProperty("items");
            List<LocalSongEntry> list = [];
            foreach (JsonElement e in items.EnumerateArray())
            {
                list.Add(new LocalSongEntry(
                    e.GetProperty("id").GetInt32(),
                    e.GetProperty("path").GetString() ?? string.Empty,
                    e.GetProperty("songName").GetString() ?? string.Empty,
                    e.TryGetProperty("durationSeconds", out JsonElement d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : 0,
                    e.TryGetProperty("formatSongTime", out JsonElement f) ? f.GetString() ?? string.Empty : string.Empty,
                    e.TryGetProperty("lyric", out JsonElement l) && l.ValueKind == JsonValueKind.String ? l.GetString() : null,
                    e.TryGetProperty("isLike", out JsonElement like) && like.ValueKind == JsonValueKind.True,
                    e.TryGetProperty("addedAt", out JsonElement at) ? at.GetString() ?? string.Empty : string.Empty,
                    // 旧清单没有这个字段（封面是后加的），缺失按"无封面"处理
                    e.TryGetProperty("coverPath", out JsonElement cover) && cover.ValueKind == JsonValueKind.String
                        ? cover.GetString()
                        : null));
            }

            return list;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException
                                   or KeyNotFoundException)
        {
            return [];
        }
    }

    /// <summary>整库写回（原子替换：临时文件 → move）。</summary>
    /// <param name="items">最新清单。</param>
    public static void Save(IReadOnlyList<LocalSongEntry> items)
    {
        Directory.CreateDirectory(StoreDir);
        var payload = new
        {
            version = Version,
            savedAt = DateTimeOffset.Now.ToString("yyyy-MM-dd'T'HH:mm:sszzz"),
            items,
        };
        string tmp = StorePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(payload, WriteOptions));
        File.Move(tmp, StorePath, overwrite: true);
    }

    /// <summary>分配一个新的本地合成 Id（在最小现有 Id 之下递减）。</summary>
    /// <param name="items">当前清单。</param>
    /// <returns>≤ <see cref="LocalIdFloor"/> 的未用 Id。</returns>
    public static int NextId(IReadOnlyList<LocalSongEntry> items)
    {
        int min = items.Count > 0 ? items.Min(a => a.Id) : LocalIdFloor;
        return Math.Min(min, LocalIdFloor + 1) - 1;
    }
}
