using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Yuandl.DevTools.Interop;
using Yuandl.DevTools.Views;
using Yuandl.DevTools.Web;

namespace Yuandl.DevTools.Services.ScreenCut;

/// <summary>
/// 截图会话编排 —— 把「冻结快照 + 全屏覆盖层 + 成品/落盘/剪贴板」串成一次完整交互。
/// </summary>
/// <remarks>
/// <para>
/// 旧工程里这段逻辑在 <c>ScreenCutPageViewModel.OnScreenCutButton</c>（最小化主窗、
/// 等 200ms、调 <c>ScreenCutExtension.CutOverlayOnEveryScreen</c>）与
/// <c>ScreenCutExtension</c>（建窗口、<c>ActivateWindow</c> 抢前台、
/// <c>CloseAllCutOverlays</c> 收尾）。本类改成**应用级会话**，与页面生命周期解耦
/// （同 GIF 录制 §6.55 的做法：页面只是"发起者 + 结果接收者"）。
/// </summary>
/// <para>
/// <b>线程</b>：所有成员都必须在 UI 线程上调用（窗口与抓屏都要求如此）；
/// 桥接层负责从 WebView2 的调用线程切过来。
/// </para>
/// <para>
/// 🔴 <b>快照在 Show 之前抓</b>：旧版在 <c>Window_Loaded</c>（窗口已上屏）里抓，
/// 靠"分层窗口尚未合成"的时序侥幸拿到干净画面 —— 窗口自身、以及首帧延迟都可能
/// 混进快照。这里先抓后显，时序上不可能拍到覆盖层自己。
/// </para>
/// </remarks>
internal sealed class ScreenCutSession
{
    private readonly Dispatcher _dispatcher;

    /// <summary>把宿主主窗口最小化 / 还原（旧版截图前也先最小化主窗）。</summary>
    private Action<bool>? _setHostWindowMinimized;

    private ScreenCutOverlayWindow? _overlay;

    /// <summary>是否已经走过收尾（避免重复关窗 / 重复回推）。</summary>
    private bool _finished;

    internal ScreenCutSession(Dispatcher dispatcher) => _dispatcher = dispatcher;

    /// <summary>会话收尾（完成 / 落盘 / 取消）。</summary>
    public event Action<ScreenCutResult>? Finished;

    /// <summary>覆盖层是否活着（选区内也算）。</summary>
    public bool IsActive => _overlay is not null;

    /// <summary>
    /// 开始一次会话：最小化宿主窗口 → 等 200ms（旧固定值，让最小化动画走完）
    /// → 抓整屏冻结快照 → 弹全屏覆盖层。
    /// </summary>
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
            StartupDiagnostics.Write($"[截图] 覆盖层启动失败：{ex.Message}");
            Finished?.Invoke(new ScreenCutResult(
                Canceled: false,
                SavedPath: null,
                PngBase64: null,
                Width: 0,
                Height: 0,
                ClipboardCopied: false,
                Notice: $"截图启动失败：{ex.Message}"));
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

        StartupDiagnostics.Write($"[截图] 覆盖层已弹出（物理 {physical.Width:0}×{physical.Height:0}）");
    }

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

    /// <summary>逐行搬运旧 <c>ScreenCutExtension.ActivateWindow</c>（AttachThreadInput 抢前台）。</summary>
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

    // ------------------------------------------------------------------
    // 覆盖层回调
    // ------------------------------------------------------------------

    /// <summary>完成：复制剪贴板 → 回推成品 → 收尾（逐字转录旧 OnScreenCutButton 回调）。</summary>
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
            Finish(new ScreenCutResult(false, null, null, 0, 0, false, $"截图失败：{ex.Message}"));
            return;
        }

        bool copied;
        string notice;
        try
        {
            BitmapSource image = ScreenCutCapture.ToBitmapSource(bitmap);
            Clipboard.SetImage(image);
            copied = true;
            notice = "截图成功并复制到剪贴板";
        }
        catch (Exception)
        {
            // 旧实现同样吞掉剪贴板异常，只改提示文案
            copied = false;
            notice = "截图成功";
        }

        Finish(new ScreenCutResult(false, null, base64, width, height, copied, notice));
    }

    /// <summary>保存到文件：旧 ButtonSave 存完即收尾（不回填图片、不复制剪贴板）。</summary>
    private void OnOverlaySaved(string path) =>
        Finish(new ScreenCutResult(false, path, null, 0, 0, false, $"截图已保存：{path}"));

    /// <summary>
    /// 钉图（微信语义）：把成品做成置顶悬浮窗钉在屏幕原位，然后正常收尾。
    /// 🔴 悬浮窗的生命周期**独立于会话**（会话结束它必须继续活着，直到用户双击 / 按 Esc 关闭）。
    /// </summary>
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
            StartupDiagnostics.Write($"[截图] 钉图失败：{ex.Message}");
        }

        Finish(new ScreenCutResult(false, null, null, width, height, false, "已钉图：双击图片或按 Esc 关闭"));
    }

    private void OnOverlayCanceled() =>
        Finish(new ScreenCutResult(true, null, null, 0, 0, false, "截图已取消"));

    /// <summary>用户 Alt+F4 / 窗口被外力关掉 —— 不能把会话留在半途。</summary>
    private void OnOverlayClosed(object? sender, EventArgs e)
    {
        if (!_finished)
        {
            Finish(new ScreenCutResult(true, null, null, 0, 0, false, "截图已取消"));
        }
    }

    // ------------------------------------------------------------------
    // 收尾
    // ------------------------------------------------------------------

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

        StartupDiagnostics.Write(result.Canceled
            ? "[截图] 会话取消"
            : result.SavedPath is not null
                ? $"[截图] 已保存：{result.SavedPath}"
                : $"[截图] 完成：{result.Width}×{result.Height}（剪贴板 {result.ClipboardCopied}）");

        Finished?.Invoke(result);
    }

    /// <summary>外部（页面卸载 / 主窗口关闭）要求立刻收尾。</summary>
    public void Abort()
    {
        if (!_finished)
        {
            Finish(new ScreenCutResult(true, null, null, 0, 0, false, "截图已取消"));
        }
    }
}
