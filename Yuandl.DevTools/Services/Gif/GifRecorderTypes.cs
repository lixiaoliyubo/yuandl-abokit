namespace Yuandl.DevTools.Services.Gif;

/// <summary>
/// GIF 录制会话的生命周期阶段。
/// </summary>
/// <remarks>
/// <para>
/// 与旧工程 <c>Yuandl.Entity.Enums.RecorderStateTypeEnum</c> / <c>RecorderButtonTypeEnum</c>
/// 的对应关系：旧枚举把"按钮类型"与"状态"混在一起（<c>Start</c> 既是按钮也是状态，
/// 暂停/继续靠 <c>Pause</c>/<c>Resume</c> 两个状态位来回切），共 7 + 7 个成员，
/// 其中 <c>Audio</c>/<c>Camera</c>/<c>Save</c>/<c>Stop</c> <b>在 XAML 里没有任何对应按钮</b>
/// （`GifGatherTools.xaml` 只有开始、退出、完成三个）。
/// </para>
/// <para>
/// 本枚举把状态收敛成一条单调推进的线：<c>Idle → Selecting → Recording ⇄ Paused → Finished/Canceled → Idle</c>。
/// 这是**等价改写而非功能删减** —— 旧枚举里没有按钮的成员本来就不可能被触发。
/// </para>
/// </remarks>
public enum GifRecorderPhase
{
    /// <summary>空闲：没有会话。</summary>
    Idle,

    /// <summary>已弹出选区覆盖层，等用户框选。</summary>
    Selecting,

    /// <summary>正在录制。</summary>
    Recording,

    /// <summary>录制中但已暂停（闸门关闭，帧循环阻塞）。</summary>
    Paused,

    /// <summary>已收尾：GIF 已落盘。</summary>
    Finished,

    /// <summary>已取消：临时文件已删除。</summary>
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
/// <param name="Error">失败原因；为空表示成功。</param>
internal readonly record struct GifRecorderResult(
    bool Canceled,
    string? FilePath,
    string? FileName,
    int FrameCount,
    long SizeBytes,
    int Width,
    int Height,
    long DurationMs,
    string? Error)
{
    public static GifRecorderResult CanceledResult(string? error = null) =>
        new(true, null, null, 0, 0, 0, 0, 0, error);
}
