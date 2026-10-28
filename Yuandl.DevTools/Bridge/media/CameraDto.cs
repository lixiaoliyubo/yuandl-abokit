namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>barcode.camera.frame</c> 的负载：一帧摄像头预览画面。
/// </summary>
/// <remarks>
/// Base64 已是 JPEG（不是 PNG）：预览帧只用于显示，用 PNG 会把 5 fps 的消息量顶到约 2.5 MB/s，
/// 详见 <c>Yuandl.Services.Camera.CameraFrameEncoder.ToJpegBase64</c> 的备注。
/// </remarks>
internal sealed class CameraFramePayload
{
    /// <summary>
    /// JPEG 的 Base64。
    /// </summary>
    public string Base64 { get; init; } = string.Empty;

    /// <summary>
    /// 帧宽（像素）。
    /// </summary>
    public int Width { get; init; }

    /// <summary>
    /// 帧高（像素）。
    /// </summary>
    public int Height { get; init; }
}
