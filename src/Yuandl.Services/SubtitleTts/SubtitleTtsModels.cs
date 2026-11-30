// 【模块】src/Yuandl.Services/SubtitleTts/SubtitleTtsModels.cs
// 【性质】数据实体（桥接入参 / 进度快照 / 终态快照）
namespace Yuandl.Services.SubtitleTts;

/// <summary>
/// 字幕转语音任务的入参。
/// </summary>
public sealed record SubtitleTtsOptions
{
    /// <summary>
    /// SRT 字幕文件的绝对路径。
    /// </summary>
    public string SrtPath { get; set; } = string.Empty;

    /// <summary>
    /// 音色短名（如 <c>zh-CN-XiaoxiaoNeural</c>）。
    /// </summary>
    public string ShortName { get; set; } = string.Empty;

    /// <summary>
    /// 语速调整百分比（0 为正常，正数加快；进入 SSML 前不做换算）。
    /// </summary>
    public int Rate { get; set; }

    /// <summary>
    /// 音量（UI 口径 1~100；会话内部 ×0.1 换算为 SSML 的 0.1~10.0）。
    /// </summary>
    public int Volume { get; set; } = 100;

    /// <summary>
    /// 超长句的变速上限（atempo 倍率上限，1.0~2.0；默认 1.35）。
    /// </summary>
    public double MaxSpeed { get; set; } = 1.35;

    /// <summary>
    /// 成品音频格式：<c>mp3</c> / <c>m4a</c> / <c>wav</c>。
    /// </summary>
    public string Format { get; set; } = "mp3";

    /// <summary>
    /// 成品输出目录（必须已存在）。
    /// </summary>
    public string OutputFolder { get; set; } = string.Empty;
}

/// <summary>
/// 字幕转语音的过程进度快照（经 <c>subtitletts.progress</c> 推送）。
/// </summary>
/// <param name="Phase">阶段：<c>synth</c>（逐句合成）/ <c>fit</c>（超长句变速）/ <c>encode</c>（拼接与编码）。</param>
/// <param name="CurrentIndex">当前句序号（1 起，<see cref="Total"/> 为总句数）。</param>
/// <param name="Total">总句数。</param>
/// <param name="Progress">总进度 0~100。</param>
/// <param name="ElapsedSeconds">已耗时（秒）。</param>
/// <param name="Detail">补充说明（如「第 12 句压缩 1.21x」），可空。</param>
public sealed record SubtitleTtsProgress(
    string Phase,
    int CurrentIndex,
    int Total,
    double Progress,
    double ElapsedSeconds,
    string? Detail = null);

/// <summary>
/// 字幕转语音的终态快照（经 <c>subtitletts.done</c> 推送，只发一次）。
/// </summary>
/// <param name="Status">终态：<c>Completed</c> / <c>Canceled</c> / <c>Failed</c>。</param>
/// <param name="OutputPath">成品音频路径（仅 Completed 时存在）。</param>
/// <param name="Error">失败原因（非失败为空串）。</param>
/// <param name="CueCount">字幕句数。</param>
/// <param name="SpeedAdjusted">被变速压缩的句数。</param>
/// <param name="AudioSeconds">成品音频时长（秒）。</param>
public sealed record SubtitleTtsResult(
    string Status,
    string OutputPath,
    string Error,
    int CueCount,
    int SpeedAdjusted,
    double AudioSeconds);
