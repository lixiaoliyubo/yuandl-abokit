using Yuandl.DevTools.Services.Camera;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 摄像头枚举与实时预览（§6.54）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么必须落在宿主</b>：摄像头采集走 OpenCV 的原生 <c>VideoCapture</c>，
/// 前端拿不到设备句柄；实时预览又要按帧回推，只有宿主对象 + 消息通道这条链路能做到。
/// </para>
/// <para>
/// <b>线程分工</b>：采集循环绝不能放在 UI 线程上（每次阻塞式 <c>Read</c> 都会顿一下界面）；
/// 循环放到采集线程，主线程只负责把编码后的帧发出去。详见 <see cref="CameraSession"/>。
/// </para>
/// <para>
/// ⚠️ 摄像头<b>只做预览、不做识别</b>（循环体内没有 <c>ParseBarCode</c>）：
/// 识别仍由「加载图片 → 解析」完成。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    private CameraSession? _cameraSession;

    /// <summary>
    /// 采集会话（懒建）。帧回调直接走消息通道，不经过任何页面状态。
    /// </summary>
    private CameraSession Camera => _cameraSession ??= new CameraSession(frame =>
        _eventHub.Publish(HostMessageNames.BarcodeCameraFrame, new CameraFramePayload
        {
            Base64 = frame.Base64,
            Width = frame.Width,
            Height = frame.Height,
        }));

    /// <summary>
    /// 枚举可用摄像头（「刷新摄像头」按钮）。
    /// </summary>
    /// <remarks>
    /// 返回的是 OpenCV 的**后端名**（如 <c>MSMF</c>）而不是设备友好名，
    /// 详见 <see cref="CameraDeviceEnumerator"/>。页面用列表**下标**做实际选择。
    /// </remarks>
    public Task<string> CameraDevices() =>
        RunJob(() => BridgeResult.OkJson(new { devices = CameraDeviceEnumerator.Enumerate() }));

    /// <summary>
    /// 打开指定下标的摄像头并开始推帧。
    /// </summary>
    /// <param name="deviceIndex">
    /// 设备下标（字符串形态，桥接参数只支持字符串）。
    /// </param>
    /// <remarks>
    /// 失败文案：未选设备时 <c>"请选选择一个摄像头设备"</c>
    /// （⚠️ "选选择"是既有用户可见文案的笔误，保持原样不改）；
    /// 打不开时 <c>"摄像头故障"</c>（"设备被占用/被拔掉/驱动异常"不区分，统一这一句）。
    /// </remarks>
    public Task<string> CameraStart(string deviceIndex)
    {
        if (!int.TryParse(deviceIndex, out int index) || index < 0)
        {
            return Task.FromResult(BridgeResult.FailJson("NoDeviceSelected", string.Empty, "pages.host.errors.NoDeviceSelected"));
        }

        return RunJob(() => Camera.Start(index, out string? failureKey)
            ? BridgeResult.OkJson(new { started = true })
            : BridgeResult.FailJson("CameraUnavailable", string.Empty, failureKey ?? "pages.qrCode.err.cameraFault"));
    }

    /// <summary>
    /// 停止采集并释放设备（页面离开、再次点击开关都会调到）。
    /// </summary>
    /// <remarks>
    /// 幂等：没有在跑的会话时同样回 <c>ok:true</c>（<c>stopped:false</c>），
    /// 免得前端在 <c>onBeforeUnmount</c> 这类清理路径上还要判错误分支。
    /// </remarks>
    public Task<string> CameraStop() =>
        RunJob(() => BridgeResult.OkJson(new { stopped = Camera.Stop() }));

    /// <summary>
    /// 应用退出前的兜底收尾：停采集、释放摄像头。
    /// </summary>
    /// <remarks>
    /// 🔴 不做这一步的话，进程会带着一个仍持有摄像头句柄的采集线程退出 —— Windows 上表现为
    /// 「摄像头指示灯还亮着 / 别的程序打不开摄像头」，直到驱动超时回收。
    /// </remarks>
    internal void ShutdownCamera()
    {
        if (_cameraSession is null)
        {
            return;
        }

        _cameraSession.Dispose();
        _cameraSession = null;
    }
}
