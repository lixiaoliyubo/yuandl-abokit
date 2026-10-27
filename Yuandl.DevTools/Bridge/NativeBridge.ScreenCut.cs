using System.Windows.Threading;
using Yuandl.DevTools.Services.ScreenCut;
using Yuandl.DevTools.Web;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 截图标注（ScreenCut 页，§6.61）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么全在宿主</b>：全屏置顶分层窗口、整屏冻结快照、按选区抓屏、
/// 系统剪贴板 —— 浏览器一件都做不到。前端只负责"发起 + 收结果 + 显示成品"。
/// </para>
/// <para>
/// <b>交互形态：一次发起 + 消息回推</b>。选区与标注需要用户在覆盖层上操作任意长时间，
/// 一次调用同步等待会占住 COM 调用线程 —— 因此 <see cref="ScreenCutBegin"/> **立刻返回**，
/// 终态走 <see cref="HostMessageNames.ScreenCutDone"/>。
/// </para>
/// <para>
/// ⚠️ <b>会话是应用级的</b>（同一时刻只允许一个覆盖层），与页面生命周期解耦；
/// 页面卸载后截图照常进行到收尾（同 GIF 录制 §6.55 的取舍）。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 应用级会话单例（覆盖层独占屏幕，多窗口下也只能有一个）。
    /// </summary>
    private static ScreenCutSession? _screenCutSession;

    private static readonly object ScreenCutSessionGate = new();

    private static ScreenCutSession GetOrCreateScreenCutSession(Dispatcher dispatcher)
    {
        lock (ScreenCutSessionGate)
        {
            if (_screenCutSession is null)
            {
                _screenCutSession = new ScreenCutSession(dispatcher);
            }

            return _screenCutSession;
        }
    }

    /// <summary>
    /// 开始一次截图会话：最小化宿主窗口 → 抓整屏冻结快照 → 弹全屏覆盖层。
    /// </summary>
    /// <remarks>
    /// 本方法**不等用户完成**，只负责把覆盖层弹出来。用户点「完成」后宿主回推
    /// <see cref="HostMessageNames.ScreenCutDone"/>（含 PNG Base64 与剪贴板状态）。
    /// </remarks>
    public Task<string> ScreenCutBegin()
    {
        try
        {
            ScreenCutSession session = GetOrCreateScreenCutSession(_dispatcher);
            session.Finished -= OnScreenCutFinished;
            session.Finished += OnScreenCutFinished;

            if (session.IsActive)
            {
                return Task.FromResult(BridgeResult.FailJson("Busy", string.Empty, "pages.host.errors.Busy"));
            }

            // 🔴 BeginAsync 在调用线程上同步走到第一个 await 之前（含建窗口/抓快照），
            //    必须整段切到 UI 线程，否则在线程池线程上创建 WPF 窗口会直接抛。
            _ = _dispatcher.InvokeAsync(() => _ = AwaitScreenCutSessionAsync(session));

            return Task.FromResult(BridgeResult.OkJson(new { started = true }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("BeginFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }

    private async Task AwaitScreenCutSessionAsync(ScreenCutSession session)
    {
        try
        {
            await session.BeginAsync(MinimizeScreenCutHostWindow).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write($"[截图] 会话异常：{ex.Message}");
        }
    }

    /// <summary>
    /// 最小化 / 还原发起本次会话的宿主窗口（在 UI 线程上执行）。
    /// </summary>
    private void MinimizeScreenCutHostWindow(bool minimized) => _window.SetMinimized(minimized);

    /// <summary>
    /// 取消本次截图（等同覆盖层上的 Esc / 右键 / 「退出」）。
    /// </summary>
    public Task<string> ScreenCutCancel() => InvokeScreenCutSessionAsync(session =>
    {
        session.Abort();
        return BridgeResult.OkJson(new { canceled = true });
    });

    /// <summary>
    /// 取当前会话状态（页面挂载时对齐界面用）。
    /// </summary>
    public Task<string> ScreenCutState()
    {
        lock (ScreenCutSessionGate)
        {
            bool active = _screenCutSession?.IsActive ?? false;
            return Task.FromResult(BridgeResult.OkJson(new { active }));
        }
    }

    /// <summary>
    /// 释放本页持有的会话（页面卸载）。
    /// </summary>
    /// <remarks>
    /// 与 GIF 不同，这里**可以**无脑掐掉：覆盖层处于选区内/标注中都没有"必须让它跑完"的
    /// 后台工作，用户离开页面就视为放弃。
    /// </remarks>
    public Task<string> ScreenCutReset() => ScreenCutCancel();

    private Task<string> InvokeScreenCutSessionAsync(Func<ScreenCutSession, string> action)
    {
        try
        {
            string result = _dispatcher.Invoke(() =>
            {
                ScreenCutSession session = GetOrCreateScreenCutSession(_dispatcher);
                return session.IsActive
                    ? action(session)
                    : BridgeResult.OkJson(new { canceled = false });
            });
            return Task.FromResult(result);
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("ScreenCutActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }

    // ---------------------------------------------------------------------
    // 事件回推
    // ---------------------------------------------------------------------

    private void OnScreenCutFinished(ScreenCutResult result) =>
        _eventHub.Publish(HostMessageNames.ScreenCutDone, new
        {
            canceled = result.Canceled,
            savedPath = result.SavedPath ?? string.Empty,
            base64 = result.PngBase64 ?? string.Empty,
            width = result.Width,
            height = result.Height,
            clipboardCopied = result.ClipboardCopied,
            noticeKey = result.NoticeKey,
            noticeParams = result.NoticeParams,
        });
}
