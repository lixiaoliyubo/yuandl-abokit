// 【模块】src/Yuandl.Services.Desktop/Recorder/RecorderTypes.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.Windows;

namespace Yuandl.Services.Desktop.Recorder;

/// <summary>
/// 录制会话的阶段。
/// </summary>
/// <remarks>
/// 取值与前端 `RecorderPhase` 字符串一一对应（成对维护，勿单改）。
/// </remarks>
internal enum RecorderPhase
{
    /// <summary>
    /// 空闲。
    /// </summary>
    Idle,

    /// <summary>
    /// 覆盖层已弹出，用户正在拖框选区（尚未开始录）。
    /// </summary>
    Selecting,

    /// <summary>
    /// 选区已确认，正在启动采集引擎（建 <c>Recorder</c> + <c>Record()</c>）。
    /// </summary>
    Starting,

    /// <summary>
    /// 正在录制。
    /// </summary>
    Recording,

    /// <summary>
    /// 已暂停。
    /// </summary>
    Paused,

    /// <summary>
    /// 已发停止指令，等引擎写完 moov box（异步收尾中）。
    /// </summary>
    Stopping,

    /// <summary>
    /// 已停止（正常收尾 / 取消 / 失败）。
    /// </summary>
    Stopped,
}

/// <summary>
/// 一次录制的全部参数（25 项配置）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么用不可变 record</b>：配置从桥接一次性传进来，之后保持不变。
/// 用不可变快照可以避免"录制途中参数被改"这类竞态。
/// </para>
/// <para>
/// <b>名字与 <c>ScreenRecorderLib.RecorderOptions</c> 撞了</b>：本类型是**界面的 25 项配置**，
/// 引擎那个是**引擎的完整选项树**，两者不是一回事。所有引用本类型的文件都要
/// <c>using Yuandl.Services.Desktop.Recorder;</c> 并给引擎类型写全名
/// （<c>ScreenRecorderLib.RecorderOptions</c>），别靠 <c>using ScreenRecorderLib;</c> 蒙混。
/// </para>
/// <para>
/// <b>字段顺序与分组</b>：
/// 基本设置（路径/日志/设备）→ 输出（帧率/比特率/格式）→ 音频 → 鼠标 → 摄像头。
/// </para>
/// </remarks>
/// <param name="SaveFilePath">成品 mp4 的绝对路径。</param>
/// <param name="LogFilePath">启用日志时的日志文件路径。</param>
/// <param name="AudioInputDevice">音频输入设备（麦克风）设备名；空 = 不启用。</param>
/// <param name="AudioOutputDevice">音频输出设备（扬声器）设备名；空 = 不启用。</param>
/// <param name="IsFragmentedMp4Enabled">是否启用分段 MP4（提高大文件兼容性）。</param>
/// <param name="Framerate">帧率。</param>
/// <param name="IsFixedFramerate">是否固定帧率。</param>
/// <param name="IsOutScreen1080P">输出是否强制 1920×1080。</param>
/// <param name="Bitrate">视频比特率（kbps，写进引擎时 ×1024）。</param>
/// <param name="IsAudioEnabled">是否录制音频。</param>
/// <param name="IsInputDeviceEnabled">是否启用音频输入设备。</param>
/// <param name="IsOutputDeviceEnabled">是否启用音频输出设备。</param>
/// <param name="IsMouseClicksDetected">是否检测并高亮鼠标点击。</param>
/// <param name="IsLogEnabled">是否启用日志。</param>
/// <param name="IsCaptureCam">是否叠加摄像头画中画。</param>
/// <param name="AnchorPoint">摄像头叠加层的锚点（旧 `Anchor` 枚举的整数值）。</param>
/// <param name="MouseLeftClickDetectionColor">左键点击高亮色（`#AARRGGBB`）。</param>
/// <param name="MouseRightClickDetectionColor">右键点击高亮色（`#AARRGGBB`）。</param>
/// <param name="InputVolume">麦克风音量（0–1）。</param>
/// <param name="OutputVolume">系统声音音量（0–1）。</param>
internal sealed record RecorderOptions(
    string SaveFilePath,
    string LogFilePath,
    string? AudioInputDevice,
    string? AudioOutputDevice,
    bool IsFragmentedMp4Enabled,
    int Framerate,
    bool IsFixedFramerate,
    bool IsOutScreen1080P,
    int Bitrate,
    bool IsAudioEnabled,
    bool IsInputDeviceEnabled,
    bool IsOutputDeviceEnabled,
    bool IsMouseClicksDetected,
    bool IsLogEnabled,
    bool IsCaptureCam,
    int AnchorPoint,
    string MouseLeftClickDetectionColor,
    string MouseRightClickDetectionColor,
    float InputVolume,
    float OutputVolume)
{
    /// <summary>
    /// 预填默认值（供前端首次进入时使用）。
    /// </summary>
    /// <remarks>
    /// 默认保存路径是 <c>%TEMP%\ScreenRecorder\&lt;时间戳&gt;.mp4</c>，
    /// 时间戳**由调用方传入**（<see cref="DefaultSavePath"/>），
    /// 保证"每次进入页面/每次开录拿到的都是当前时刻"。
    /// </remarks>
    /// <param name="saveFilePath">本次录制的输出文件绝对路径（调用方用 <see cref="DefaultSavePath"/> 生成）。</param>
    /// <returns>全部字段预填好的默认配置：帧率 60、比特率 5000 kbps、录制系统声音、鼠标点击高亮 <c>#FFFFFF00</c>、输入/输出音量 1.0，不叠加摄像头。</returns>
    public static RecorderOptions Default(string saveFilePath) => new(
        SaveFilePath: saveFilePath,
        LogFilePath: "./data/log/recorder.log",
        AudioInputDevice: null,
        AudioOutputDevice: null,
        IsFragmentedMp4Enabled: false,
        Framerate: 60,
        IsFixedFramerate: false,
        IsOutScreen1080P: false,
        Bitrate: 5000,
        IsAudioEnabled: true,
        IsInputDeviceEnabled: false,
        IsOutputDeviceEnabled: true,
        IsMouseClicksDetected: true,
        IsLogEnabled: false,
        IsCaptureCam: false,
        AnchorPoint: 0,
        // 旧 RecorderModel 的默认色是 Colors.Yellow；WPF Color.ToString() 得 #FFFFFF00。
        MouseLeftClickDetectionColor: "#FFFFFF00",
        MouseRightClickDetectionColor: "#FFFFFF00",
        InputVolume: 1.0f,
        OutputVolume: 1.0f);

    /// <summary>
    /// 旧默认保存路径：<c>%TEMP%\ScreenRecorder\yyyyMMddHHmmss.mp4</c>。
    /// </summary>
    /// <returns>按当前时刻生成的绝对路径；同名文件由录制前的存在性检查拦截。</returns>
    public static string DefaultSavePath()
        => System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "ScreenRecorder",
            DateTime.Now.ToString("yyyyMMddHHmmss") + ".mp4");
}

/// <summary>
/// 录制结果。
/// </summary>
/// <param name="SavedPath">成品路径；取消或失败时为 <see langword="null"/>。</param>
/// <param name="Canceled">是否用户主动取消。</param>
/// <param name="Error">失败原因；成功时为 <see langword="null"/>。</param>
/// <param name="Region">实际录制区域（物理像素，虚拟桌面坐标）。</param>
/// <param name="DisplayIndex">被录制的显示器序号。</param>
internal sealed record RecorderResult(
    string? SavedPath,
    bool Canceled,
    string? Error,
    Rect Region,
    int DisplayIndex)
{
    /// <summary>
    /// 构造「用户取消」结果：无成品路径、无错误，仅带回选区与屏号。
    /// </summary>
    /// <param name="region">实际录制区域（物理像素）；未选出区域时可为 <see cref="Rect.Empty"/>。</param>
    /// <param name="displayIndex">被录制的显示器序号。</param>
    /// <returns><c>Canceled</c>=true、<c>SavedPath</c> 与 <c>Error</c> 均为 <see langword="null"/> 的结果对象。</returns>
    public static RecorderResult CanceledResult(Rect region, int displayIndex)
        => new(null, Canceled: true, Error: null, region, displayIndex);
}
