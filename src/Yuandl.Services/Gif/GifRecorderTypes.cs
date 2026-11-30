// 【模块】src/Yuandl.Services/Gif/GifRecorderTypes.cs
// 【前端入口】经宿主桥接 NativeBridge.Duplicate 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
namespace Yuandl.Services.Gif;

/// <summary>
/// GIF 录制会话的生命周期阶段。
/// </summary>
/// <remarks>
/// <para>
/// 状态收敛成一条单调推进的线：<c>Idle → Selecting → Recording ⇄ Paused → Finished/Canceled → Idle</c>。
/// 「按钮类型」与「状态」在前端是两个概念，这里只保留状态。
/// </para>
/// </remarks>
public enum GifRecorderPhase
{
    /// <summary>
    /// 空闲：没有会话。
    /// </summary>
    Idle,

    /// <summary>
    /// 已弹出选区覆盖层，等用户框选。
    /// </summary>
    Selecting,

    /// <summary>
    /// 正在录制。
    /// </summary>
    Recording,

    /// <summary>
    /// 录制中但已暂停（闸门关闭，帧循环阻塞）。
    /// </summary>
    Paused,

    /// <summary>
    /// 已收尾：GIF 已落盘。
    /// </summary>
    Finished,

    /// <summary>
    /// 已取消：临时文件已删除。
    /// </summary>
    Canceled,
}

/// <summary>
/// 一次录制会话的收尾结果（推给前端）。
/// </summary>
/// <param name="Canceled">是否用户主动取消（此时 <paramref name="FilePath"/> 为空）。</param>
/// <param name="FilePath">成品 GIF 的绝对路径。</param>
/// <param name="FileName">文件名（含扩展名）。</param>
/// <param name="FrameCount">写入的帧数。</param>
/// <param name="SizeBytes">文件大小（字节）。</param>
/// <param name="Width">录制区域宽度（物理像素）。</param>
/// <param name="Height">录制区域高度（物理像素）。</param>
/// <param name="DurationMs">录制时长（不含暂停）。</param>
/// <param name="Error">失败原文（异常 / 工具输出；为空表示成功）。</param>
/// <param name="ErrorKey">失败原因词条键（宿主自撰失败时使用，界面文案由前端渲染）。</param>
/// <param name="ErrorParams">失败原因词条参数。</param>
internal readonly record struct GifRecorderResult(
    bool Canceled,
    string? FilePath,
    string? FileName,
    int FrameCount,
    long SizeBytes,
    int Width,
    int Height,
    long DurationMs,
    string? Error,
    string? ErrorKey = null,
    Dictionary<string, string>? ErrorParams = null)
{
    /// <summary>
    /// 构造「用户主动取消」的结果：所有尺寸、帧数、时长字段归零。
    /// </summary>
    /// <param name="error">附加的取消原因原文；无则为 <c>null</c>。</param>
    /// <returns>标记为已取消的结果实例。</returns>
    public static GifRecorderResult CanceledResult(string? error = null) =>
        new(true, null, null, 0, 0, 0, 0, 0, error);

    /// <summary>
    /// 宿主自撰失败：只回词条键与参数，界面文案由前端渲染。
    /// </summary>
    /// <param name="errorKey">失败原因词条键（前端据此查文案模板）。</param>
    /// <param name="errorParams">词条占位符参数表；无占位符时为 <c>null</c>。</param>
    /// <param name="detail">原始异常或工具输出，用于排查；成功时忽略。</param>
    /// <returns>标记为已取消且带错误信息的结果实例。</returns>
    public static GifRecorderResult FailureResult(
        string errorKey,
        Dictionary<string, string>? errorParams = null,
        string? detail = null) =>
        new(true, null, null, 0, 0, 0, 0, 0, detail, errorKey, errorParams);
}
