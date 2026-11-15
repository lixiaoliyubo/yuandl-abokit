// 【模块】Yuandl.Services.Desktop/ScreenCut/ScreenCutSession.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Yuandl.Platform.Interop;
using Yuandl.Services.Desktop.Views;

namespace Yuandl.Services.Desktop.ScreenCut;

/// <summary>
/// 截图会话编排 —— 把「冻结快照 + 全屏覆盖层 + 成品/落盘/剪贴板」串成一次完整交互。
/// </summary>
/// <remarks>
/// <para>
/// <b>形态</b>：**应用级会话**，与页面生命周期解耦
/// （同 GIF 录制 §6.55 的做法：页面只是"发起者 + 结果接收者"）。
/// 流程：最小化主窗 → 等 200ms → 全屏覆盖层 → 抢前台 → 收尾关窗。
/// </para>
/// <para>
/// <b>线程</b>：所有成员都必须在 UI 线程上调用（窗口与抓屏都要求如此）；
/// 桥接层负责从 WebView2 的调用线程切过来。
/// </para>
/// <para>
/// 🔴 <b>快照在 Show 之前抓</b>：先抓后显，时序上不可能拍到覆盖层自己
/// （若在窗口已上屏后才抓，窗口自身、以及首帧延迟都可能混进快照）。
/// </para>
/// </remarks>
internal sealed class ScreenCutSession
{
    private readonly Dispatcher _dispatcher;

    /// <summary>
    /// 把宿主主窗口最小化 / 还原（截图前先最小化主窗）。
    /// </summary>
    private Action<bool>? _setHostWindowMinimized;

    private ScreenCutOverlayWindow? _overlay;

    /// <summary>
    /// 是否已经走过收尾（避免重复关窗 / 重复回推）。
    /// </summary>
    private bool _finished;

    internal ScreenCutSession(Dispatcher dispatcher) => _dispatcher = dispatcher;

    /// <summary>
    /// 会话收尾（完成 / 落盘 / 取消）。
    /// </summary>
    public event Action<ScreenCutResult>? Finished;

    /// <summary>
    /// 覆盖层是否活着（选区内也算）。
    /// </summary>
    public bool IsActive => _overlay is not null;

    /// <summary>
    /// 开始一次会话：最小化宿主窗口 → 等 200ms（旧固定值，让最小化动画走完）
    /// → 抓整屏冻结快照 → 弹全屏覆盖层。
    /// </summary>
    /// <param name="setHostWindowMinimized">最小化 / 还原宿主窗口的回调（<c>true</c> = 最小化）；收尾时以 <c>false</c> 还原。</param>
    public async Task BeginAsync(Action<bool> setHostWindowMinimized)
    {
        if (IsActive)
        {
            return;
        }

        _finished = false;
        _setHostWindowMinimized = setHostWindowMinimized;

        // 旧 OnScreenCutButton：最小化主窗 → Task.Delay(200) → 弹覆盖层
        _setHostWindowMinimized(true);
        await Task.Delay(200).ConfigureAwait(true);

        try
        {
            ShowOverlay();
        }
        catch (Exception ex)
        {
            _setHostWindowMinimized(false);
            AppLog.Info($"[截图] 覆盖层启动失败：{ex.Message}");
            Finished?.Invoke(new ScreenCutResult(
                Canceled: false,
                SavedPath: null,
                PngBase64: null,
                Width: 0,
                Height: 0,
                ClipboardCopied: false,
                NoticeKey: "startFailed",
                NoticeParams: new { msg = ex.Message }));
        }
    }

    private void ShowOverlay()
    {
        // 物理虚拟桌面 = 各显示器矩形的并集（物理像素，多屏拼起来）
        Rect physical = UnionOfMonitors();

        ScreenCutOverlayWindow overlay = new()
        {
            // 先按"物理矩形当 DIP"粗摆上去，只为让窗口落在目标显示器上；
            // SourceInitialized 里再用窗口自己的 DPI 换算成准确 DIP（见 OnSourceInitialized）
            Left = physical.Left,
            Top = physical.Top,
            Width = physical.Width,
            Height = physical.Height,
            TargetPhysicalRect = physical,
        };

        overlay.Completed += OnOverlayCompleted;
        overlay.Saved += OnOverlaySaved;
        overlay.Pinned += OnOverlayPinned;
        overlay.Canceled += OnOverlayCanceled;
        overlay.Closed += OnOverlayClosed;

        // 快照必须在 Show 之前抓（见类注释）
        overlay.SetSnapshot(ScreenCutCapture.Snapshot(physical));
        overlay.RefreshWindowRects();

        _overlay = overlay;
        overlay.Show();

        BringToFront(overlay);

        // 🔴 选区期间抑制灵动岛（2026-11-15 用户反馈）：岛悬浮在屏幕顶部中央，
        //    会盖住选区下方的操作工具条 —— 会话收尾（Finish）还原。
        DynamicIsland.DynamicIslandManager.Current.SetCaptureSuppressed(true);

        AppLog.Info($"[截图] 覆盖层已弹出（物理 {physical.Width:0}×{physical.Height:0}）");
    }

    /// <summary>
    /// 所有显示器物理矩形的并集（虚拟桌面坐标系，单位像素）。
    /// </summary>
    /// <returns>并集矩形；枚举不到显示器时退化为 <c>SystemParameters.VirtualScreen*</c>（DIP）。</returns>
    private static Rect UnionOfMonitors()
    {
        IReadOnlyList<ScreenRect> monitors = MonitorLayout.GetAll();
        if (monitors.Count == 0)
        {
            return new Rect(
                SystemParameters.VirtualScreenLeft,
                SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenWidth,
                SystemParameters.VirtualScreenHeight);
        }

        int left = monitors.Min(m => m.Left);
        int top = monitors.Min(m => m.Top);
        int right = monitors.Max(m => m.Right);
        int bottom = monitors.Max(m => m.Bottom);
        return new Rect(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// 把指定窗口抢到前台（AttachThreadInput 方案）。
    /// </summary>
    /// <param name="window">要置前并激活的窗口（覆盖层）。</param>
    private static void BringToFront(Window window)
    {
        IntPtr handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        IntPtr foreground = NativeMethods.GetForegroundWindow();

        uint ourThread = NativeMethods.GetWindowThreadProcessId(handle, out _);
        uint foregroundThread = NativeMethods.GetWindowThreadProcessId(foreground, out _);

        if (ourThread != foregroundThread)
        {
            NativeMethods.AttachThreadInput(ourThread, foregroundThread, true);
            NativeMethods.SetForegroundWindow(handle);
            NativeMethods.AttachThreadInput(ourThread, foregroundThread, false);
        }
        else
        {
            NativeMethods.SetForegroundWindow(handle);
        }

        window.Activate();
        window.Focus();
    }

    // 覆盖层回调

    /// <summary>
    /// 完成：复制剪贴板 → 回推成品 → 收尾。
    /// </summary>
    /// <param name="bitmap">选区成品位图（回调期间有效，之后由覆盖层释放）。</param>
    private void OnOverlayCompleted(System.Drawing.Bitmap bitmap)
    {
        if (_finished)
        {
            return;
        }

        string base64;
        int width = bitmap.Width;
        int height = bitmap.Height;

        try
        {
            base64 = ScreenCutCapture.ToPngBase64(bitmap);
        }
        catch (Exception ex)
        {
            Finish(new ScreenCutResult(false, null, null, 0, 0, false, "captureFailed", new { msg = ex.Message }));
            return;
        }

        bool copied;
        string noticeKey;
        try
        {
            BitmapSource image = ScreenCutCapture.ToBitmapSource(bitmap);
            Clipboard.SetImage(image);
            copied = true;
            noticeKey = "capturedCopied";
        }
        catch (Exception)
        {
            // 剪贴板异常吞掉，只改提示文案
            copied = false;
            noticeKey = "captured";
        }

        Finish(new ScreenCutResult(false, null, base64, width, height, copied, noticeKey));
    }

    /// <summary>
    /// 保存到文件：存完即收尾（不回填图片、不复制剪贴板）。
    /// </summary>
    /// <param name="path">文件已写入的绝对路径。</param>
    private void OnOverlaySaved(string path) =>
        Finish(new ScreenCutResult(false, path, null, 0, 0, false, "savedTo", new { path }));

    /// <summary>
    /// 钉图（微信语义）：把成品做成置顶悬浮窗钉在屏幕原位，然后正常收尾。
    /// 🔴 悬浮窗的生命周期**独立于会话**（会话结束它必须继续活着，直到用户双击 / 按 Esc 关闭）。
    /// </summary>
    /// <param name="bitmap">选区成品位图（只在本次同步回调内有效，必须先转成 WPF 位图再收尾）。</param>
    private void OnOverlayPinned(System.Drawing.Bitmap bitmap)
    {
        if (_finished)
        {
            return;
        }

        // 尺寸取真实选区（原写死 0 → 前端拿不到成品尺寸、验收也无从判断）
        Rect region = _overlay?.RegionPhysical ?? Rect.Empty;
        int width = (int)Math.Round(region.Width);
        int height = (int)Math.Round(region.Height);

        try
        {
            // bitmap 在 Pin() 的 using 里，必须在此（同步回调）内转成 WPF 位图
            BitmapSource image = ScreenCutCapture.ToBitmapSource(bitmap);
            ScreenPinWindow pin = new(image, region);
            pin.Show();
        }
        catch (Exception ex)
        {
            AppLog.Info($"[截图] 钉图失败：{ex.Message}");
        }

        Finish(new ScreenCutResult(false, null, null, width, height, false, "pinned"));
    }

    private void OnOverlayCanceled() =>
        Finish(new ScreenCutResult(true, null, null, 0, 0, false));

    /// <summary>
    /// 用户 Alt+F4 / 窗口被外力关掉 —— 不能把会话留在半途。
    /// </summary>
    /// <param name="sender">事件源（覆盖层窗口，未使用）。</param>
    /// <param name="e">关闭事件参数（未使用）。</param>
    private void OnOverlayClosed(object? sender, EventArgs e)
    {
        if (!_finished)
        {
            Finish(new ScreenCutResult(true, null, null, 0, 0, false));
        }
    }

    // 收尾

    /// <summary>
    /// 会话收尾（幂等）：解绑并关闭覆盖层、还原宿主窗口、广播最终结果。
    /// </summary>
    /// <param name="result">要回推前端的结果（取消 / 保存路径 / PNG Base64 / 尺寸 / 是否已复制 / 提示词条键）。</param>
    private void Finish(ScreenCutResult result)
    {
        if (_finished)
        {
            return;
        }

        _finished = true;

        if (_overlay is { } overlay)
        {
            overlay.Completed -= OnOverlayCompleted;
            overlay.Saved -= OnOverlaySaved;
            overlay.Pinned -= OnOverlayPinned;
            overlay.Canceled -= OnOverlayCanceled;
            overlay.Closed -= OnOverlayClosed;
            overlay.Close();
            _overlay = null;
        }

        // 宿主窗口还原（旧 OnScreenCutButton 的取消分支也做了这一步）
        _setHostWindowMinimized?.Invoke(false);
        _setHostWindowMinimized = null;

        // 解除灵动岛抑制（ShowOverlay 时设上的）
        DynamicIsland.DynamicIslandManager.Current.SetCaptureSuppressed(false);

        AppLog.Info(result.Canceled
            ? "[截图] 会话取消"
            : result.SavedPath is not null
                ? $"[截图] 已保存：{result.SavedPath}"
                : $"[截图] 完成：{result.Width}×{result.Height}（剪贴板 {result.ClipboardCopied}）");

        Finished?.Invoke(result);
    }

    /// <summary>
    /// 外部（页面卸载 / 主窗口关闭）要求立刻收尾。
    /// </summary>
    public void Abort()
    {
        if (!_finished)
        {
            Finish(new ScreenCutResult(true, null, null, 0, 0, false));
        }
    }
}
