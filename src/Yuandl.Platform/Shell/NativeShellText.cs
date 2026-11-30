// 【模块】src/Yuandl.Platform/Shell/NativeShellText.cs
// 【前端入口】经宿主桥接 ShellBridge 暴露 —— 前端 hostApi.shell.*（Yuandl.Web/src/api/host.ts）
namespace Yuandl.Platform.Shell;

/// <summary>
/// 原生壳（WPF 标题栏按钮 / 托盘菜单 / 状态栏气泡）的界面文案。
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <b>文案的唯一来源是前端词条</b>（命名空间 <c>shell.native.*</c>）：
/// 前端在启动与每次切换语言后，把整包文案经 <c>shell.SetNativeText</c> 推给宿主；
/// 宿主只保存这份快照并应用到 WPF 控件 —— **宿主不维护独立的 i18n 资源**，
/// 避免前后端两套词条各自漂移。
/// </para>
/// <para>
/// 属性默认值（<b>英文中性兜底</b>）只在「前端还没推过」的启动早期生效，
/// 例如 WebView2 初始化失败时弹出的原生错误对话框 —— 那时前端根本没起来。
/// 不能用中文兜底：英文界面下这些原生对话框会直接露出中文。
/// </para>
/// </remarks>
public sealed class NativeShellText
{
    /// <summary>
    /// 主窗口标题（任务栏可见）。
    /// </summary>
    public string AppTitle { get; init; } = "Yuandl Developer Toolbox";

    /// <summary>
    /// 标题栏左侧品牌文字。
    /// </summary>
    public string AppBrand { get; init; } = "Yuandl Toolbox";

    /// <summary>
    /// 最大化按钮的 tooltip。
    /// </summary>
    public string Maximize { get; init; } = "Maximize";

    /// <summary>
    /// 还原按钮的 tooltip。
    /// </summary>
    public string Restore { get; init; } = "Restore down";

    /// <summary>
    /// 最小化按钮的 tooltip。
    /// </summary>
    public string Minimize { get; init; } = "Minimize";

    /// <summary>
    /// 关闭按钮的 tooltip。
    /// </summary>
    public string Close { get; init; } = "Close";

    /// <summary>
    /// 状态栏「已连接前端」文本；<c>{time}</c> 由宿主替换成实际时间。
    /// </summary>
    public string Connected { get; init; } = "Frontend connected · {time}";

    /// <summary>
    /// 前端尚未就绪时的状态栏文本。
    /// </summary>
    public string WaitingHost { get; init; } = "Waiting for the frontend…";

    /// <summary>
    /// 骨架屏上的加载提示。
    /// </summary>
    public string Loading { get; init; } = "Loading the interface…";

    /// <summary>
    /// 兜底错误面板：界面加载失败。
    /// </summary>
    public string ErrorUiTitle { get; init; } = "Failed to load the interface";

    /// <summary>
    /// 兜底错误面板：补充说明（含重试/获取运行时的指引）。
    /// </summary>
    public string ErrorUiHint { get; init; } =
        "The interface (including the navigation menu) runs inside WebView2 and needs it to be available. " +
        "If it cannot be fixed, restart from the tray menu or contact the maintainer.";

    /// <summary>
    /// 兜底错误面板：WebView2 初始化超时的详细说明；<c>{seconds}</c> 由宿主替换。
    /// </summary>
    public string ErrorUiTimeout { get; init; } =
        "WebView2 initialization timed out (over {seconds} seconds).\n\n" +
        "This is usually caused by a restricted graphics environment (remote desktop / virtual machine / no GPU).\n" +
        "Try running on a physical machine, or enable “Use hardware graphics adapters for all Remote Desktop Services sessions” in the remote desktop session.";

    /// <summary>
    /// 兜底错误面板：重试按钮。
    /// </summary>
    public string ErrorRetry { get; init; } = "Retry";

    /// <summary>
    /// 兜底错误面板：获取 WebView2 运行时按钮。
    /// </summary>
    public string ErrorRuntimeButton { get; init; } = "Get the WebView2 Runtime";

    /// <summary>
    /// 兜底错误面板：页面导航失败。
    /// </summary>
    public string ErrorNavigationTitle { get; init; } = "Failed to load the page";

    /// <summary>
    /// 兜底错误面板：页面导航失败的技术细节；<c>{status}</c> 由宿主替换。
    /// </summary>
    public string ErrorNavigationDetail { get; init; } = "WebView2 navigation failed: {status}";

    /// <summary>
    /// 兜底错误面板：浏览器进程异常。
    /// </summary>
    public string ErrorBrowserTitle { get; init; } = "Browser process error";

    /// <summary>
    /// 兜底错误面板：浏览器进程异常的技术细节；<c>{kind}</c> / <c>{reason}</c> 由宿主替换。
    /// </summary>
    public string ErrorBrowserDetail { get; init; } = "WebView2 process failed: {kind}\n{reason}";

    /// <summary>
    /// 未处理异常对话框正文；<c>{detail}</c> 由宿主替换成异常原文。
    /// </summary>
    public string ErrorUnhandled { get; init; } = "An unhandled exception occurred:\n\n{detail}";

    /// <summary>
    /// 托盘右键菜单：显示主窗口。
    /// </summary>
    public string TrayShow { get; init; } = "Show the main window";

    /// <summary>
    /// 托盘右键菜单：隐藏到托盘。
    /// </summary>
    public string TrayHide { get; init; } = "Hide to the tray";

    /// <summary>
    /// 托盘右键菜单：退出。
    /// </summary>
    public string TrayExit { get; init; } = "Exit";

    /// <summary>
    /// 首次隐藏到托盘时的气泡标题。
    /// </summary>
    public string TrayBalloonTitle { get; init; } = "Still running in the background";

    /// <summary>
    /// 首次隐藏到托盘时的气泡正文。
    /// </summary>
    public string TrayBalloonBody { get; init; } =
        "Double-click the tray icon to restore the window, or right-click to exit.";

    /// <summary>
    /// 录制框选层：选区提示。
    /// </summary>
    public string CaptureSelectHint { get; init; } = "Drag to select the screen area to record";

    /// <summary>
    /// 录制框选层：操作说明。
    /// </summary>
    public string RecorderCaptureHint { get; init; } =
        "Hover a window to select it · double-click the red frame or click “Start” to record · Esc / right-click to cancel";

    /// <summary>
    /// GIF 框选层：操作说明。
    /// </summary>
    public string GifCaptureHint { get; init; } = "Hover a window to select it · Esc / right-click to cancel";

    /// <summary>
    /// 截图框选层：选区提示。
    /// </summary>
    public string ScreenCutSelectHint { get; init; } = "Drag to select the screen area to capture";

    /// <summary>
    /// 截图框选层：操作说明。
    /// </summary>
    public string ScreenCutCaptureHint { get; init; } =
        "Hover a window to select it · double-click the red frame or click “Done” on the toolbar · Esc / right-click to cancel";

    /// <summary>
    /// 截图工具条：矩形。
    /// </summary>
    public string ScreenCutToolRect { get; init; } = "Rectangle";

    /// <summary>
    /// 截图工具条：椭圆。
    /// </summary>
    public string ScreenCutToolEllipse { get; init; } = "Ellipse";

    /// <summary>
    /// 截图工具条：箭头。
    /// </summary>
    public string ScreenCutToolArrow { get; init; } = "Arrow";

    /// <summary>
    /// 截图工具条：画笔。
    /// </summary>
    public string ScreenCutToolPen { get; init; } = "Pen";

    /// <summary>
    /// 截图工具条：马赛克。
    /// </summary>
    public string ScreenCutToolMosaic { get; init; } = "Mosaic";

    /// <summary>
    /// 截图工具条：文本。
    /// </summary>
    public string ScreenCutToolText { get; init; } = "Text";

    /// <summary>
    /// 截图工具条：撤销。
    /// </summary>
    public string ScreenCutToolUndo { get; init; } = "Undo";

    /// <summary>
    /// 截图工具条：保存。
    /// </summary>
    public string ScreenCutToolSave { get; init; } = "Save";

    /// <summary>
    /// 截图工具条：钉图。
    /// </summary>
    public string ScreenCutToolPin { get; init; } = "Pin";

    /// <summary>
    /// 截图工具条：退出。
    /// </summary>
    public string ScreenCutToolExit { get; init; } = "Exit";

    /// <summary>
    /// 截图工具条：完成。
    /// </summary>
    public string ScreenCutToolDone { get; init; } = "Done";

    /// <summary>
    /// 录制工具条：开始录制。
    /// </summary>
    public string RecordStart { get; init; } = "Start recording";

    /// <summary>
    /// 录制工具条：暂停。
    /// </summary>
    public string RecordPause { get; init; } = "Pause";

    /// <summary>
    /// 录制工具条：继续。
    /// </summary>
    public string RecordResume { get; init; } = "Resume";

    /// <summary>
    /// 录制工具条：完成。
    /// </summary>
    public string RecordFinish { get; init; } = "Finish";

    /// <summary>
    /// 录制工具条：取消。
    /// </summary>
    public string RecordCancel { get; init; } = "Cancel";

    /// <summary>
    /// 录制工具条：录音开关。
    /// </summary>
    public string RecordAudio { get; init; } = "Record sound";

    /// <summary>
    /// 录制工具条：摄像头开关。
    /// </summary>
    public string RecordCamera { get; init; } = "Show the camera";

    /// <summary>
    /// 录制工具条：另存为。
    /// </summary>
    public string RecordSaveAs { get; init; } = "Save as…";

    /// <summary>
    /// 录制工具条：拖动手柄（计时块）的提示。
    /// </summary>
    public string RecordDragTip { get; init; } = "Drag to move the toolbar";

    /// <summary>
    /// GIF 工具条：开始录制。
    /// </summary>
    public string GifStart { get; init; } = "Start recording";

    /// <summary>
    /// GIF 工具条：暂停。
    /// </summary>
    public string GifPause { get; init; } = "Pause";

    /// <summary>
    /// GIF 工具条：继续。
    /// </summary>
    public string GifResume { get; init; } = "Resume";

    /// <summary>
    /// GIF 工具条：取消。
    /// </summary>
    public string GifCancel { get; init; } = "Cancel";

    /// <summary>
    /// GIF 工具条：取消按钮的 tooltip。
    /// </summary>
    public string GifCancelTip { get; init; } =
        "Cancel and discard this recording (Esc / right-click also works)";

    /// <summary>
    /// GIF 工具条：完成。
    /// </summary>
    public string GifFinish { get; init; } = "Finish";

    /// <summary>
    /// GIF 工具条：完成按钮的 tooltip。
    /// </summary>
    public string GifFinishTip { get; init; } = "Finish recording and save the GIF";

    /// <summary>
    /// GIF 工具条：还没框选时的提示。
    /// </summary>
    public string GifSelectRegion { get; init; } = "Select an area first";

    /// <summary>
    /// GIF 工具条：区域与帧数信息；<c>{width}</c> / <c>{height}</c> / <c>{frames}</c> 由宿主替换。
    /// </summary>
    public string GifInfo { get; init; } = "{width} × {height} · {frames} frames";

    /// <summary>
    /// 钉图窗口：置顶。
    /// </summary>
    public string PinTopmost { get; init; } = "Keep on top";

    /// <summary>
    /// 钉图窗口：取消置顶。
    /// </summary>
    public string PinUntopmost { get; init; } = "Stop keeping on top";

    /// <summary>
    /// 音乐迷你窗：没有播放中的歌曲。
    /// </summary>
    public string MusicNotPlaying { get; init; } = "Not playing";

    /// <summary>
    /// 音乐迷你窗：列表循环。
    /// </summary>
    public string MusicModeListLoop { get; init; } = "List loop";

    /// <summary>
    /// 音乐迷你窗：单曲循环。
    /// </summary>
    public string MusicModeSingleLoop { get; init; } = "Repeat one";

    /// <summary>
    /// 音乐迷你窗：随机播放。
    /// </summary>
    public string MusicModeRandom { get; init; } = "Shuffle";

    /// <summary>
    /// 音乐迷你窗：顺序播放。
    /// </summary>
    public string MusicModeSequential { get; init; } = "Play in order";

    /// <summary>
    /// 歌词窗：没有歌词。
    /// </summary>
    public string LyricEmpty { get; init; } = "No lyrics";

    /// <summary>
    /// 音乐迷你窗：桌面歌词开关上的短标签。
    /// </summary>
    public string MusicLyricToggle { get; init; } = "LRC";

    /// <summary>
    /// 内置默认值（英文中性兜底）—— 仅用于前端尚未推送的启动早期。
    /// </summary>
    public static NativeShellText Default { get; } = new();

    /// <summary>
    /// 当前生效的文案快照。
    /// </summary>
    public static NativeShellText Current { get; private set; } = Default;

    /// <summary>
    /// 文案变更通知（订阅方负责切回 UI 线程再改控件）。
    /// </summary>
    public static event Action<NativeShellText>? Changed;

    /// <summary>
    /// 应用一份新文案并通知订阅方。
    /// </summary>
    /// <param name="text">前端推来的文案（缺失字段已在解析时回落到默认值）。</param>
    public static void Apply(NativeShellText text)
    {
        Current = text;
        Changed?.Invoke(text);
    }

    /// <summary>
    /// 解析前端推来的 JSON；缺失字段回落默认值，整体非法时返回 <see langword="null"/>。
    /// </summary>
    /// <param name="json">前端 <c>shell.SetNativeText</c> 的参数（camelCase 键）。</param>
    /// <returns>解析成功且至少含 <c>maximize</c> 的文案对象；空串或格式非法时返回 <see langword="null"/>。</returns>
    public static NativeShellText? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            // 键名大小写不敏感：前端统一 camelCase，C# 属性是 PascalCase
            var options = new System.Text.Json.JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
            };

            NativeShellText? text = System.Text.Json.JsonSerializer
                .Deserialize<NativeShellText>(json, options);

            return string.IsNullOrWhiteSpace(text?.Maximize) ? null : text;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
