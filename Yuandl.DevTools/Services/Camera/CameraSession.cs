using System.Drawing;
using OpenCvSharp;
using OpenCvSharp.Extensions;
using Yuandl.DevTools.Services.Barcode;

namespace Yuandl.DevTools.Services.Camera;

/// <summary>
/// 摄像头采集会话（§6.54，转录旧 <c>QRCodePageViewModel.StartVideoCapture</c>）。
/// </summary>
/// <remarks>
/// <para>
/// <b>职责</b>：打开指定下标的摄像头，按固定节奏读帧、编码、通过回调交给桥接层回推给页面；
/// 直到被取消或释放。一次只有一个会话（<see cref="Start"/> 会先停掉上一个）。
/// </para>
/// <para>
/// 🔴 <b>与旧版最大的实现差异：采集循环搬到后台线程</b>。
/// 旧版是 <c>async void StartVideoCapture()</c> 在 UI 线程上跑循环，
/// <c>videoCapture.Read(mat)</c> 是<b>阻塞</b>调用（等一帧最多要一个帧间隔），
/// 配合 <c>await Task.Delay(200)</c> 意味着界面每 200 ms 就被阻塞一次 —— 拖窗口、点按钮都会顿。
/// 新实现把循环整体放进 <see cref="Task.Run(Action, CancellationToken)"/>，
/// 主线程只负责把帧发出去，旧版那种规律性卡顿随之消失（属实现层改进，用户可见行为不变）。
/// </para>
/// <para>
/// ⚠️ <b>旧版摄像头只做预览，不做识别</b>：循环体内没有任何 <c>ParseBarCode</c> 调用。
/// 这里照搬同一范围 —— 识别仍由「加载图片 + 解析」那条路完成。
/// 若日后要加"实时扫到就自动入库"，那属于新增功能，不是本次迁移的内容。
/// </para>
/// </remarks>
internal sealed class CameraSession : IDisposable
{
    /// <summary>预览帧宽（旧版 <c>Set(FrameWidth, 400)</c>）。</summary>
    private const int PreviewWidth = 400;

    /// <summary>预览帧高（旧版 <c>Set(FrameHeight, 400)</c>）。</summary>
    private const int PreviewHeight = 400;

    /// <summary>帧间隔（旧版 <c>await Task.Delay(200)</c>，即约 5 fps）。</summary>
    private const int FrameIntervalMs = 200;

    /// <summary>停止时等待循环自行退出的时长。</summary>
    private static readonly TimeSpan StopGrace = TimeSpan.FromSeconds(2);

    /// <summary>Release 顶出阻塞 Read 之后再等的时长。</summary>
    private static readonly TimeSpan StopAfterRelease = TimeSpan.FromSeconds(1);

    private readonly Action<CameraFrame> _onFrame;
    private readonly object _gate = new();

    private VideoCapture? _capture;
    private CancellationTokenSource? _cts;
    private Task? _loop;

    /// <param name="onFrame">每读到一帧就回调一次（在采集线程上执行，实现方不得阻塞、不得碰 UI）。</param>
    public CameraSession(Action<CameraFrame> onFrame) => _onFrame = onFrame;

    /// <summary>
    /// 打开摄像头并开始采集（阻塞到"打开成功/失败"为止，采集本身在后台）。
    /// </summary>
    /// <param name="deviceIndex">设备下标（即设备列表中的序号）。</param>
    /// <param name="problem">失败时的原因文案（与旧版提示语一致）。</param>
    /// <returns>成功开始采集为 <see langword="true"/>。</returns>
    /// <remarks>
    /// 已在采集时先停掉旧会话，因此本方法是幂等的"重启"语义。
    /// 打开失败统一归到旧版那句 <c>"摄像头故障"</c>（旧版对 <c>!IsOpened()</c> 只报这一句，
    /// 不区分设备被占用/被拔掉/驱动异常）。
    /// </remarks>
    public bool Start(int deviceIndex, out string? problem)
    {
        Stop();

        VideoCapture capture;
        try
        {
            capture = VideoCapture.FromCamera(deviceIndex);
        }
        catch (Exception ex) when (ex is OpenCVException or DllNotFoundException or TypeInitializationException or ArgumentException)
        {
            // 原生库缺失 / 驱动层直接抛：同样归到"摄像头故障"，避免把 HRESULT 甩到页面上
            problem = "摄像头故障";
            return false;
        }

        if (!capture.IsOpened())
        {
            capture.Dispose();
            problem = "摄像头故障";
            return false;
        }

        capture.Set(VideoCaptureProperties.FrameWidth, PreviewWidth);
        capture.Set(VideoCaptureProperties.FrameHeight, PreviewHeight);

        var cts = new CancellationTokenSource();
        lock (_gate)
        {
            _capture = capture;
            _cts = cts;
            _loop = Task.Run(() => RunLoop(capture, cts.Token));
        }

        problem = null;
        return true;
    }

    /// <summary>停止采集并释放设备（幂等；没有会话时返回 <see langword="false"/>）。</summary>
    /// <returns>本次调用确实停掉了一个正在运行的会话。</returns>
    public bool Stop()
    {
        VideoCapture? capture;
        CancellationTokenSource? cts;
        Task? loop;

        lock (_gate)
        {
            capture = _capture;
            cts = _cts;
            loop = _loop;
            _capture = null;
            _cts = null;
            _loop = null;
        }

        if (capture is null)
        {
            return false;
        }

        cts?.Cancel();

        // 正常路径：循环在下一个 WaitOne 处立刻返回，最多等一个帧间隔。
        if (loop is not null && !loop.Wait(StopGrace))
        {
            // 卡在阻塞式 Read 上（某些驱动在设备被占用时会一直不返回）：
            // 先 Release 把它顶出来，再给一点时间让循环走到收尾。
            capture.Release();
            loop.Wait(StopAfterRelease);
        }

        cts?.Dispose();
        capture.Release();
        capture.Dispose();
        return true;
    }

    /// <inheritdoc />
    public void Dispose() => Stop();

    /// <summary>采集循环（采集线程）。</summary>
    /// <param name="capture">已打开的设备。</param>
    /// <param name="token">取消令牌。</param>
    private void RunLoop(VideoCapture capture, CancellationToken token)
    {
        using Mat mat = new();

        try
        {
            while (!token.IsCancellationRequested)
            {
                if (!capture.Read(mat) || mat.Empty())
                {
                    // 🔴 缺陷修复（已登记）：旧实现此处是裸 `continue;`，一旦设备被拔掉或停止出帧，
                    //    Read 会立刻返回 false、mat 仍为空，while 就退化成 100% CPU 的空转
                    //    （旧版是 async void + Task.Delay 在延迟处让出，所以表现为界面"假死但不卡死"）。
                    //    这里补一段与正常节奏等长的等待，既压住空转又不改变帧率。
                    if (token.WaitHandle.WaitOne(FrameIntervalMs))
                    {
                        break;
                    }

                    continue;
                }

                using (Bitmap bitmap = BitmapConverter.ToBitmap(mat))
                {
                    _onFrame(new CameraFrame(
                        BarcodeImageCodec.ToJpegBase64(bitmap),
                        bitmap.Width,
                        bitmap.Height));
                }

                if (token.WaitHandle.WaitOne(FrameIntervalMs))
                {
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 设备拔出、驱动重置等会让 Read/ToBitmap 抛异常。
            // 采集循环里任何异常都不该让进程崩 —— 旧版是 async void，异常会直接打到全局处理器上。
            Yuandl.DevTools.Web.StartupDiagnostics.Write($"[摄像头] 采集循环异常终止：{ex.Message}");
        }
    }
}
