using SqlSugar;
using Yuandl.Entity.Enums;
using Yuandl.Entity.RootTkey;

namespace Yuandl.Entity.Models;

/// <summary>
/// 音乐播放配置表 —— 存储音乐播放器的配置信息和播放状态。
/// </summary>
/// <remarks>
/// 🔴 <see cref="SongPlayList"/> / <see cref="SongPlay"/> 标注
/// <c>SugarColumn(IsJson = true)</c> —— 远程库两列均为 <c>varchar(4000)</c>，
/// SqlSugar 序列化成 JSON 字符串落库，保持不变。
/// </remarks>
[SugarTable("Music_Config")]
public class Music_Config : DateEntityTkey<int>
{
    /// <summary>
    /// 音量缓存字段
    /// </summary>
    private double? _volume;

    /// <summary>
    /// 播放音量，范围0.0-1.0
    /// </summary>
    public double? Volume { get; set; } = 1;

    /// <summary>
    /// 主题颜色缓存字段
    /// </summary>
    private string? _themeColor;

    /// <summary>
    /// 播放器主题颜色
    /// </summary>
    public string? ThemeColor { get; set; }

    /// <summary>
    /// 待播放歌曲列表
    /// </summary>
    [SugarColumn(IsJson = true)]
    public List<Music_Info> SongPlayList { get; set; } = new List<Music_Info>();

    /// <summary>
    /// 播放模式（单曲循环、列表循环、随机播放等）
    /// </summary>
    public PlayModelEnum PlayModelStat { get; set; } = PlayModelEnum.ListLoop;

    /// <summary>
    /// 当前播放音乐实例
    /// </summary>
    [SugarColumn(IsJson = true)]
    public Music_Info SongPlay { get; set; } = new Music_Info();
}
