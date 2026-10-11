using OpenCvSharp;

namespace Yuandl.DevTools.Services.Camera;

/// <summary>
/// 摄像头设备枚举（§6.54，转录旧 <c>QRCodePageViewModel.GetVideoCaptureDevices</c>）。
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <b>保留旧实现的怪癖：返回的是 OpenCV 的「后端名」而不是摄像头名</b>。
/// 旧代码取的是 <c>VideoCapture.GetBackendName()</c>，它返回的是采集后端（实测形如
/// <c>MSMF</c> / <c>DSHOW</c>），<b>不是</b>设备友好名 —— 所以接两个摄像头时下拉框里
/// 会出现两条一模一样的 <c>MSMF</c>。
/// </para>
/// <para>
/// <b>为什么不修</b>：取真正的设备名要么走 WMI（本工程明令禁用 <c>System.Management</c>），
/// 要么手写 DirectShow 的 <c>ICreateDevEnum</c> COM 枚举（代码量与维护成本都不成比例）。
/// 而实际决定用哪个摄像头的是<b>下标</b>而非名称，下拉框只起"有几台、选第几台"的提示作用，
/// 故按"保持与旧实现行为一致"照搬，怪癖在 README §6.54 差异表挂账。
/// </para>
/// <para>
/// ⚠️ 枚举会真的把 0、1、2… 号设备逐个打开再关闭（<c>new VideoCapture(index)</c>），
/// 因此**有摄像头的机器上可能要 1~2 秒**，且枚举期间指示灯会亮 —— 这是旧版就有的代价，
/// 桥接层因此把它放在线程池上跑，不阻塞调用者。
/// </para>
/// </remarks>
internal static class CameraDeviceEnumerator
{
    /// <summary>
    /// 顺序探测可用的摄像头下标，返回后端名列表（下标即列表序号）。
    /// </summary>
    /// <returns>后端名列表；没有可用设备时为空列表。</returns>
    public static List<string> Enumerate()
    {
        var devices = new List<string>();
        int deviceIndex = 0;

        // 旧实现的终止条件：第一次出现"打不开"就认为后面没有了。
        // 因此中间断号（0 可用、1 不可用、2 又可用）只会枚举出 0 号 —— 与旧版一致。
        while (true)
        {
            using var capture = new VideoCapture(deviceIndex);
            if (!capture.IsOpened())
            {
                break;
            }

            devices.Add(capture.GetBackendName());
            deviceIndex++;
        }

        return devices;
    }
}
