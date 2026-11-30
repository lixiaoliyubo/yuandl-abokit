// 【模块】src/Yuandl.Entity/Models/Music_Info.cs
// 【性质】数据实体层（数据库/服务共用模型）
using SqlSugar;
using Yuandl.Entity.RootTkey;

namespace Yuandl.Entity.Models;

/// <summary>
/// 音乐信息表 —— 存储歌曲的详细信息和元数据。
/// </summary>
/// <remarks>
/// <para>
/// 表名（<c>Music_Info</c>）、列名与列类型逐项保留（含各列 <c>DefaultValue</c>）。
/// </para>
/// <para>
/// <b>列口径以远程库为准</b>：远程 <c>Music_Info</c> 现有 5 行历史数据，是歌库的权威数据源；
/// 远程无 <c>CreateBy</c> 等审计列的写入问题与其它旧表一致（SqlSugar 只写实体上有值的列）。
/// </para>
/// </remarks>
[SugarTable("Music_Info")]
public class Music_Info : DateEntityTkey<int>
{
    /// <summary>
    /// 歌曲在线播放URL地址
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 500, DefaultValue = "''", IsNullable = true)]
    public string? SongUrl { get; set; }

    /// <summary>
    /// 本地下载后的MP3文件路径
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 500, DefaultValue = "''", IsNullable = true)]
    public string? LocalSongUrl { get; set; }

    /// <summary>
    /// 歌曲封面图片URL地址
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 500, DefaultValue = "''", IsNullable = true)]
    public string? PicUrl { get; set; }

    /// <summary>
    /// 本地下载后歌曲封面的路径
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 500, DefaultValue = "''", IsNullable = true)]
    public string? LocalPicUrl { get; set; }

    /// <summary>
    /// 歌曲名称
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 250, DefaultValue = "''", IsNullable = false)]
    public string SongName { get; set; } = string.Empty;

    /// <summary>
    /// 歌词内容
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 2000, DefaultValue = "''", IsNullable = true)]
    public string? Lyric { get; set; }

    /// <summary>
    /// 歌曲作者/歌手
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 50, DefaultValue = "''", IsNullable = true)]
    public string? Author { get; set; }

    /// <summary>
    /// 音乐时长（秒）
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public double SongTime { get; set; }

    /// <summary>
    /// 格式化后的音乐时长（如：03:45）
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 50, DefaultValue = "''", IsNullable = true)]
    public string? FormatSongTime { get; set; }

    /// <summary>
    /// 是否喜欢该歌曲
    /// </summary>
    [SugarColumn(DefaultValue = "0", IsNullable = false)]
    public bool IsLike { get; set; } = false;
}
