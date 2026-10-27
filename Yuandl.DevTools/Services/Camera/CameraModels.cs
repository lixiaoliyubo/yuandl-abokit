namespace Yuandl.DevTools.Services.Camera;

/// <summary>
/// 一帧摄像头预览画面（已编码为可直接喂给 <c>&lt;img&gt;</c> 的 Base64）。
/// </summary>
/// <param name="Base64">
/// JPEG 的 Base64（为什么预览用 JPEG 而不是 PNG，见 <c>BarcodeImageCodec.ToJpegBase64</c>）。
/// </param>
/// <param name="Width">
/// 帧宽（像素）。
/// </param>
/// <param name="Height">
/// 帧高（像素）。
/// </param>
/// <remarks>
/// 用 <see langword="record"/> 而不是三参数回调：这几帧之后还要经消息通道序列化，
/// 一个具名载体比散开的实参更不容易在改动时错位。
/// </remarks>
internal sealed record CameraFrame(string Base64, int Width, int Height);
