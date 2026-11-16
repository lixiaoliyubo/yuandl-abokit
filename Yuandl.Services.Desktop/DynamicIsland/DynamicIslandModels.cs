// 【模块】Yuandl.Services.Desktop/DynamicIsland/DynamicIslandModels.cs
// 【性质】灵动岛的场景数据模型：场景种类、音乐快照、番茄钟状态、系统状态、工具条目
// 【消费方】DynamicIslandManager（收数/状态机）与 DynamicIslandWindow（渲染）

namespace Yuandl.Services.Desktop.DynamicIsland;

/// <summary>
/// 灵动岛场景种类（与原型 <c>docs/DYNAMIC_ISLAND_PROTOTYPE.html</c> 的 SCENES 一致）。
/// </summary>
internal static class IslandScene
{
    /// <summary>音乐播放（默认基础场景）。</summary>
    public const string Music = "music";

    /// <summary>番茄钟。</summary>
    public const string Pomodoro = "pomodoro";

    /// <summary>任务完成（瞬态：截图已复制等）。</summary>
    public const string Task = "task";

    /// <summary>屏幕录制进行中。</summary>
    public const string Record = "record";

    /// <summary>剪贴板最新内容。</summary>
    public const string Clipboard = "clipboard";

    /// <summary>取色器结果。</summary>
    public const string Picker = "picker";

    /// <summary>屏幕截图（快捷操作：空态提供「开始截图」直接拉起选区覆盖层）。</summary>
    public const string Cut = "cut";

    /// <summary>屏幕亮度调节。</summary>
    public const string Brightness = "brightness";

    /// <summary>系统状态（CPU / 内存 / 网络）。</summary>
    public const string Status = "status";

    /// <summary>灵动岛设置（岛内切吸附位置）。</summary>
    public const string Settings = "settings";

    /// <summary>快速搜索工具。</summary>
    public const string Search = "search";
}

/// <summary>
/// 音乐播放快照（由宿主桥接从 <see cref="Music.MusicPlayerSession"/> 转发）。
/// </summary>
/// <param name="Active">音乐模块是否已有歌曲（false 时音乐不是合法基础场景）。</param>
/// <param name="Playing">是否正在播放。</param>
/// <param name="PositionSeconds">当前进度（秒）。</param>
/// <param name="TotalSeconds">歌曲总时长（秒）。</param>
/// <param name="SongName">歌名。</param>
/// <param name="Author">歌手。</param>
/// <param name="LyricLine">当前歌词行（带时间戳歌词才有值；无歌词/前奏分别为空串/…）。</param>
/// <param name="HasLyric">当前歌曲是否有可用（带时间戳的）歌词。</param>
/// <param name="CoverImage">封面：本地缓存文件绝对路径优先（前端拼虚拟主机地址），未缓存时是远程 URL；无封面为空串。</param>
internal sealed record IslandMusicInfo(
    bool Active,
    bool Playing,
    double PositionSeconds,
    double TotalSeconds,
    string SongName,
    string Author,
    string LyricLine,
    bool HasLyric,
    string CoverImage);

/// <summary>
/// 番茄钟状态（由前端番茄页经桥接推送）。
/// </summary>
/// <param name="Active">是否有正在进行的番茄（页面卸载/重置时推 false）。</param>
/// <param name="Running">是否计时中（false = 暂停）。</param>
/// <param name="PhaseLabel">阶段文案（已在前端翻译好，岛直接显示）。</param>
/// <param name="RemainingText">剩余时间 <c>mm:ss</c>。</param>
/// <param name="Progress">进度 0~1（画进度环）。</param>
/// <param name="CountText">第几个番茄的文案（已翻译）。</param>
/// <param name="NextLabel">阶段结束后的提示文案（已翻译）。</param>
internal sealed record IslandPomodoroInfo(
    bool Active,
    bool Running,
    string PhaseLabel,
    string RemainingText,
    double Progress,
    string CountText,
    string NextLabel);

/// <summary>
/// 屏幕录制状态（由宿主桥接从 <see cref="Recorder.RecorderSession"/> 转发）。
/// </summary>
/// <param name="Active">是否正在录制。</param>
/// <param name="ElapsedText">已录时长 <c>mm:ss</c>。</param>
/// <param name="DetailText">明细行（分辨率 · 帧率 · 容器）。</param>
internal sealed record IslandRecordInfo(
    bool Active,
    string ElapsedText,
    string DetailText);

/// <summary>
/// 一条瞬态任务（截图完成 / 文件保存完成等），显示数秒后自动回落基础场景。
/// </summary>
/// <param name="Title">主标题（如「截图已复制到剪贴板」）。</param>
/// <param name="Detail">明细行（如「2048 × 1152 · 已保存至 图片/截图」）。</param>
/// <param name="ActionLabel">可选动作按钮文案；空串表示无按钮。</param>
/// <param name="ActionKind">动作标识（转发给壳层解释）；无按钮时忽略。</param>
internal sealed record IslandTaskInfo(
    string Title,
    string Detail,
    string ActionLabel,
    string ActionKind);

/// <summary>
/// 剪贴板最近一条内容。
/// </summary>
/// <param name="TypeLabel">类型标签（文本 / 链接 / 图片…，宿主侧中文常量）。</param>
/// <param name="Preview">文本预览（单行截断由渲染层处理）。</param>
/// <param name="Meta">右上角元信息（字符数 + 相对时间）。</param>
internal sealed record IslandClipboardInfo(
    string TypeLabel,
    string Preview,
    string Meta);

/// <summary>
/// 取色器结果。
/// </summary>
/// <param name="HexText">形如 <c>#2E6BE6</c> 的大字。</param>
/// <param name="RgbText">形如 <c>RGB 46, 107, 230</c> 的明细。</param>
/// <param name="Color">WPF 颜色（画色块）。</param>
internal sealed record IslandColorInfo(
    string HexText,
    string RgbText,
    System.Windows.Media.Color Color);

/// <summary>
/// 系统状态三格（CPU / 内存 / 网络）+ 一键优化。
/// </summary>
internal sealed class IslandStatusInfo
{
    /// <summary>CPU 占用（0~100）。</summary>
    public double CpuPercent { get; set; }

    /// <summary>已用内存（GB，显示用）。</summary>
    public double MemUsedGb { get; set; }

    /// <summary>内存占用（0~100，画进度条）。</summary>
    public double MemPercent { get; set; }

    /// <summary>网络速率显示文本（如「1.2 MB/s」）。</summary>
    public string NetText { get; set; } = "0 KB/s";

    /// <summary>网络负载 0~100（画进度条，按"当前速率 ÷ 峰值速率"估算）。</summary>
    public double NetPercent { get; set; }

    /// <summary>
    /// 一键优化状态（<see langword="null"/> = 待机态，前端显示圆盘按钮）。
    /// </summary>
    public IslandOptimizeInfo? Optimize { get; set; }
}

/// <summary>
/// 一键优化（内存清理）的进行时状态：圆盘进度 + 阶段文案 + 释放量。
/// </summary>
internal sealed class IslandOptimizeInfo
{
    /// <summary>是否正在执行（false = 已结束，看 <see cref="FreedMb"/> 是否有值）。</summary>
    public bool Running { get; set; }

    /// <summary>进度 0~100（圆盘描边）。</summary>
    public int Progress { get; set; }

    /// <summary>阶段文案（宿主侧中文常量：「正在整理进程内存…」等）。</summary>
    public string Phase { get; set; } = string.Empty;

    /// <summary>释放出的物理内存（MB）；结束时才有值，执行中为 <see langword="null"/>。</summary>
    public double? FreedMb { get; set; }
}

/// <summary>
/// 快速搜索的一条工具条目（由前端把菜单索引推送进来）。
/// </summary>
/// <param name="Name">工具名（已翻译）。</param>
/// <param name="Group">分组名（已翻译）。</param>
/// <param name="Route">前端路由。</param>
internal sealed record IslandToolEntry(string Name, string Group, string Route);
