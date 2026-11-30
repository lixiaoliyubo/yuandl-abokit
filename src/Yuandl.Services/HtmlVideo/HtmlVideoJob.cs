// 【模块】src/Yuandl.Services/HtmlVideo/HtmlVideoJob.cs
// 【前端入口】经宿主桥接 NativeBridge.HtmlVideo 以 JSON 返回 —— 前端类型见 Yuandl.Web/src/types/host.d.ts
// 【调用链】HtmlVideoSession.StartBatch 解析 StartupInput 建任务 → 本模型承载运行态并逐条回推
namespace Yuandl.Services.HtmlVideo;

/// <summary>
/// 一个 HTML 转视频任务的完整描述与运行态。
/// </summary>
/// <remarks>
/// <para>
/// 前半段（<c>init</c> 属性）在创建时固定，决定"怎么渲染、怎么编码"；
/// 后半段（可写属性）随进程推进不断变化，每次变化都会经
/// <c>htmlvideo.progress</c>（HostMessageNames.HtmlVideoProgress）回推给页面。
/// </para>
/// <para>
/// <b>状态机</b>：<c>Pending</c> → <c>Running</c>（<c>Phase</c> 在 <c>render</c> / <c>encode</c> 间切换）
/// → <c>Completed</c> / <c>Failed</c> / <c>Canceled</c>。
/// 只有终态走 <c>HtmlVideoDone</c>，且只发一次。
/// </para>
/// </remarks>
internal sealed class HtmlVideoJob
{
    /// <summary>
    /// 任务唯一标识（同时用作临时帧目录名）。
    /// </summary>
    public string TaskId { get; init; } = string.Empty;

    /// <summary>
    /// 任务显示名（默认取源文件名，不含扩展名）。
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// 源类型：<c>file</c>（本地 HTML 文件）/ <c>url</c>（在线地址）/ <c>html</c>（粘贴的代码片段）。
    /// </summary>
    public string SourceKind { get; init; } = "file";

    /// <summary>
    /// 源描述（文件绝对路径或网址），页面上作为副标题展示。
    /// </summary>
    public string SourcePath { get; init; } = string.Empty;

    /// <summary>
    /// 成品输出路径。
    /// </summary>
    public string OutputPath { get; init; } = string.Empty;

    /// <summary>
    /// 视口宽度（像素）。
    /// </summary>
    public int Width { get; init; }

    /// <summary>
    /// 视口高度（像素）。
    /// </summary>
    public int Height { get; init; }

    /// <summary>
    /// 目标帧率（仅用于估算总帧数与推流上限，最终编码用实测值）。
    /// </summary>
    public int Fps { get; init; }

    /// <summary>
    /// 录制时长上限（秒）。固定时长模式下就是录制时长；自动收尾模式下是安全上限。
    /// </summary>
    /// <remarks>
    /// 实时录制，因此这个值也等于最长耗时。自动收尾时必须给足余量（页面自己播完就停）。
    /// </remarks>
    public double DurationSeconds { get; init; }

    /// <summary>
    /// 收尾方式：<c>duration</c>（录满 <see cref="DurationSeconds"/> 即停）/
    /// <c>script</c>（轮询 <see cref="StopScript"/>，页面自报播完即停）。
    /// </summary>
    public string StopMode { get; init; } = "duration";

    /// <summary>
    /// 自动收尾的判断表达式（JS，返回 <see langword="true"/> 表示内容已播完）。
    /// </summary>
    /// <remarks>
    /// 表达式在页面上下文里执行，可用页面自己的全局变量（如动画页的 <c>isPlaying</c>），
    /// 也可以是一段自包含判断（如 <c>document.querySelectorAll('.scene.active').length === 0</c>）。
    /// </remarks>
    public string StopScript { get; init; } = string.Empty;

    /// <summary>
    /// 判定结束后再多录的毫秒数，避免最后一句字幕/收尾动画被切掉。
    /// </summary>
    public int TailMs { get; init; } = 600;

    /// <summary>
    /// 是否启用自动铺满：注入内置脚本，进入页面自身的「录屏模式」（如 <c>recording</c> class）
    /// 并把固定尺寸的舞台元素（<c>#stage</c> / <c>.stage</c>）缩放到铺满视口。
    /// </summary>
    /// <remarks>
    /// 不开启时画面是否铺满完全交给页面自己；开启后仍会在 <see cref="InitScript"/> 之后执行，
    /// 用户脚本可以覆盖内置行为。
    /// </remarks>
    public bool AutoFit { get; init; } = true;

    /// <summary>
    /// 开始录制前的等待时间（毫秒），用于等字体加载、首屏动画稳定。
    /// </summary>
    public int WaitBeforeMs { get; init; }

    /// <summary>
    /// 页面背景色（十六进制，注入到 <c>html/body</c>；JPEG 无透明通道，必须显式给底色）。
    /// </summary>
    public string Background { get; init; } = "#ffffff";

    /// <summary>
    /// 容器格式：<c>mp4</c> / <c>webm</c>。
    /// </summary>
    public string Format { get; init; } = "mp4";

    /// <summary>
    /// 视频编码器名（已按本机探测能力校验过）。
    /// </summary>
    public string Encoder { get; init; } = string.Empty;

    /// <summary>
    /// 质量参数（仅 libx264 / libvpx-vp9 有意义，取值 0~51，越小越清晰）。
    /// </summary>
    public int Crf { get; init; } = 20;

    /// <summary>
    /// libx264 预设（<c>ultrafast</c> ~ <c>veryslow</c>）。
    /// </summary>
    public string Preset { get; init; } = "medium";

    /// <summary>
    /// 录制开始前注入的初始化脚本（如 <c>stopPlay(); goToScene(0);</c>）。
    /// </summary>
    public string InitScript { get; init; } = string.Empty;

    /// <summary>
    /// 抓帧已就绪后立即执行的脚本（如 <c>startPlay()</c>）。
    /// </summary>
    /// <remarks>
    /// 必须与 <see cref="InitScript"/> 分开：初始化脚本在导航后、抓帧前执行，
    /// 若在那里就 <c>startPlay()</c>，从开播到真正开始抓帧之间的几百毫秒内容会丢。
    /// 本字段在 <c>Page.startScreencast</c> 成功之后才执行，第一帧不会漏。
    /// </remarks>
    public string StartScript { get; init; } = string.Empty;

    /// <summary>
    /// 录制开始前注入的 CSS（用于隐藏页面上的提示条、控制栏等不该入镜的元素）。
    /// </summary>
    public string HideCss { get; init; } = string.Empty;

    /// <summary>
    /// 可选的配音音频文件路径（字幕转语音的成品）；非空时编码阶段混入。
    /// </summary>
    public string AudioPath { get; init; } = string.Empty;

    /// <summary>
    /// 运行态：<c>Pending</c> / <c>Running</c> / <c>Completed</c> / <c>Failed</c> / <c>Canceled</c>。
    /// </summary>
    public string Status { get; set; } = "Pending";

    /// <summary>
    /// 当前阶段：<c>render</c>（浏览器录制）/ <c>encode</c>（ffmpeg 编码）/ <c>done</c>。
    /// </summary>
    public string Phase { get; set; } = "render";

    /// <summary>
    /// 总进度（0~100）。渲染占 0~70，编码占 70~100。
    /// </summary>
    public double Progress { get; set; }

    /// <summary>
    /// 已抓到的帧数。
    /// </summary>
    public int RenderedFrames { get; set; }

    /// <summary>
    /// 预期总帧数（<c>Fps × DurationSeconds</c>，实际可能因掉帧略少）。
    /// </summary>
    public int TotalFrames { get; init; }

    /// <summary>
    /// 实测帧率（帧数 ÷ 实际录制秒数）。编码时用的就是它，保证时长与真实时间一致。
    /// </summary>
    public double RealFps { get; set; }

    /// <summary>
    /// 已耗时（秒）。
    /// </summary>
    public double ElapsedSeconds { get; set; }

    /// <summary>
    /// 成品大小（字节，完成后才有值）。
    /// </summary>
    public long OutputSizeBytes { get; set; }

    /// <summary>
    /// 失败原因（面向用户的一句话，已本地化前的原始描述）。
    /// </summary>
    public string Error { get; set; } = string.Empty;
}

/// <summary>
/// 一批任务的入参（前端一次性提交整个队列）。
/// </summary>
internal sealed class HtmlVideoBatchInput
{
    /// <summary>
    /// 任务列表。
    /// </summary>
    public List<HtmlVideoJobInput>? Jobs { get; set; }

    /// <summary>
    /// 成品输出目录（必须已存在）。
    /// </summary>
    public string? OutputFolder { get; set; }

    /// <summary>
    /// 并发任务数；0 或负数表示自动（取 2）。
    /// </summary>
    public int MaxParallel { get; set; }
}

/// <summary>
/// 单个任务的入参。
/// </summary>
internal sealed class HtmlVideoJobInput
{
    /// <summary>
    /// 任务显示名。
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// 源类型：<c>file</c> / <c>url</c> / <c>html</c>。
    /// </summary>
    public string? SourceKind { get; set; }

    /// <summary>
    /// 文件绝对路径或网址；<c>html</c> 类型时是 HTML 源码。
    /// </summary>
    public string? SourcePath { get; set; }

    /// <summary>
    /// 视口宽度。
    /// </summary>
    public int Width { get; set; }

    /// <summary>
    /// 视口高度。
    /// </summary>
    public int Height { get; set; }

    /// <summary>
    /// 目标帧率。
    /// </summary>
    public int Fps { get; set; }

    /// <summary>
    /// 录制时长上限（秒）。
    /// </summary>
    public double DurationSeconds { get; set; }

    /// <summary>
    /// 收尾方式：<c>duration</c> / <c>script</c>。
    /// </summary>
    public string? StopMode { get; set; }

    /// <summary>
    /// 自动收尾的判断表达式。
    /// </summary>
    public string? StopScript { get; set; }

    /// <summary>
    /// 结束后额外保留的毫秒数。
    /// </summary>
    public int TailMs { get; set; }

    /// <summary>
    /// 录制前等待（毫秒）。
    /// </summary>
    public int WaitBeforeMs { get; set; }

    /// <summary>
    /// 是否启用自动铺满（内置录屏模式 + 舞台缩放）。
    /// </summary>
    public bool AutoFit { get; set; } = true;

    /// <summary>
    /// 背景色（十六进制）。
    /// </summary>
    public string? Background { get; set; }

    /// <summary>
    /// 容器格式。
    /// </summary>
    public string? Format { get; set; }

    /// <summary>
    /// 视频编码器。
    /// </summary>
    public string? Encoder { get; set; }

    /// <summary>
    /// 质量参数。
    /// </summary>
    public int Crf { get; set; }

    /// <summary>
    /// libx264 预设。
    /// </summary>
    public string? Preset { get; set; }

    /// <summary>
    /// 初始化脚本。
    /// </summary>
    public string? InitScript { get; set; }

    /// <summary>
    /// 开始脚本（抓帧就绪后执行，如 <c>startPlay()</c>）。
    /// </summary>
    public string? StartScript { get; set; }

    /// <summary>
    /// 隐藏元素的 CSS。
    /// </summary>
    public string? HideCss { get; set; }

    /// <summary>
    /// 可选的配音音频文件路径（mp3/m4a/wav）；非空时编码阶段混入视频（<c>-c:a aac -shortest</c>）。
    /// </summary>
    public string? AudioPath { get; set; }
}
