// 【宿主桥接】Yuandl.DevTools/Bridge/media/NativeBridge.Gif.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Text.Json;
using System.Windows.Threading;
using Yuandl.Platform.Interop;
using Yuandl.Services.Gif;
using Yuandl.DevTools.Web;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象——GIF 录制（GifGather 页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么全在宿主</b>：屏幕捕获（屏幕 DC 上的 <c>StretchBlt</c>）、全局覆盖层窗口、
/// 鼠标穿透、GIF 的 LZW 量化编码 —— 浏览器一件都做不到；而且<b>产物是文件</b>，
/// 天然属于宿主侧。前端只负责"发起 + 收结果 + 显示成品"。
/// </para>
/// <para>
/// <b>交互形态：一次发起 + 消息回推</b>。录制全程需要用户先在覆盖层上框选区域，
/// 再决定何时开始/暂停/结束 —— 一次调用同步等待会占住 COM 调用线程好几分钟。
/// 因此 <see cref="GifBegin"/> **立刻返回**，之后：
/// 过程状态走 <see cref="HostMessageNames.GifState"/>、
/// 终态走 <see cref="HostMessageNames.GifDone"/>。
/// </para>
/// <para>
/// ⚠️ <b>会话是应用级的</b>（同一时刻只允许一个覆盖层），与页面生命周期解耦：
/// 页面卸载后录制照常进行到收尾，覆盖层窗口独立于页面存活。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 应用级会话单例（覆盖层独占屏幕，多窗口下也只能有一个）。
    /// </summary>
    private static GifRecorderSession? _gifSession;

    /// <summary>
    /// 会话锁（保护合并创建，避免并发桥调用各建一个覆盖层）。
    /// </summary>
    private static readonly object GifSessionGate = new();

    /// <summary>
    /// 取（必要时创建）当前会话。
    /// </summary>
    /// <param name="dispatcher">创建覆盖层窗口所用的 UI 线程调度器。</param>
    /// <returns>应用级唯一的 GIF 录制会话实例。</returns>
    private static GifRecorderSession GetOrCreateGifSession(Dispatcher dispatcher)
    {
        lock (GifSessionGate)
        {
            if (_gifSession is null)
            {
                _gifSession = new GifRecorderSession(dispatcher);
            }

            return _gifSession;
        }
    }

    // 会话控制

    /// <summary>
    /// 开始一次 GIF 录制会话：最小化宿主窗口 → 弹出选区覆盖层。
    /// </summary>
    /// <param name="optionsJson">JSON：<c>{ includeCursor: bool, fps: number, outputDirectory: string }</c>。参数走 JSON 是因为桥接参数只支持字符串。</param>
    /// <remarks>
    /// 本方法**不等录制结束**，只负责把覆盖层弹出来。用户点"完成"后宿主回推
    /// <see cref="HostMessageNames.GifDone"/>。
    /// </remarks>
    /// <returns>成功时为 <c>{ started: true }</c>；参数非法（<c>InvalidOptions</c>）或已有会话在跑（<c>Busy</c>）时 <c>ok=false</c>。</returns>
    public async Task<string> GifBegin(string optionsJson)
    {
        GifBeginOptions? options;
        try
        {
            options = BridgeJson.Deserialize<GifBeginOptions>(optionsJson) ?? new GifBeginOptions();
        }
        catch (JsonException)
        {
            return BridgeResult.FailJson("InvalidOptions", string.Empty, "pages.host.errors.InvalidOptions");
        }

        GifRecorderSession session = GetOrCreateGifSession(_dispatcher);

        // 事件只在首次挂上（会话单例复用），避免重复推送
        session.StateChanged -= OnGifStateChanged;
        session.Completed -= OnGifCompleted;
        session.StateChanged += OnGifStateChanged;
        session.Completed += OnGifCompleted;

        if (session.IsActive)
        {
            return BridgeResult.FailJson("Busy", string.Empty, "pages.host.errors.Busy");
        }

        try
        {
            // 🔴 BeginAsync 会 **同步地** 在调用线程上走到第一个 await 之前的那段逻辑，
            // 其中就包括"弹出覆盖层窗口" —— 必须整段切到 UI 线程执行，否则
            // 在 WebView2 的线程池线程上创建 WPF 窗口会直接抛。
            _ = _dispatcher.InvokeAsync(() => _ = AwaitGifSessionAsync(session, options));

            return BridgeResult.OkJson(new { started = true });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("BeginFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 在 UI 线程上等待会话走到收尾，异常只记诊断不向前端抛。
    /// </summary>
    /// <param name="session">要驱动的录制会话。</param>
    /// <param name="options">录制参数（是否含鼠标、帧率、输出目录）。</param>
    private async Task AwaitGifSessionAsync(GifRecorderSession session, GifBeginOptions options)
    {
        try
        {
            // 最小化动作：把发起本次会话的窗口收起来。会话是应用级单例，
            // 而"该最小化哪个窗口"取决于谁发起，故把动作作为回调传进去。
            await session
                .BeginAsync(options.IncludeCursor, options.Fps, options.OutputDirectory, MinimizeGifHostWindow)
                .ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write($"[GIF] 会话异常：{ex.Message}");
        }
    }

    /// <summary>
    /// 最小化 / 还原发起本次会话的宿主窗口（在 UI 线程上执行）。
    /// </summary>
    /// <param name="minimized"><c>true</c> 最小化，<c>false</c> 还原。</param>
    private void MinimizeGifHostWindow(bool minimized) => _window.SetMinimized(minimized);

    /// <summary>
    /// 结束录制并保存（等同覆盖层上的"完成"按钮）。
    /// </summary>
    /// <returns><c>{ stopping: true }</c>；成品路径稍后经 <c>gif.done</c> 事件推送。</returns>
    public Task<string> GifStop() => InvokeGifSessionAsync(session =>
    {
        session.Finish();
        return BridgeResult.OkJson(new { stopping = true });
    });

    /// <summary>
    /// 取消本次录制并删除半成品文件（等同"取消"按钮 / Esc）。
    /// </summary>
    /// <returns><c>{ canceled: true }</c>；半成品删除结果同样经 <c>gif.done</c> 回推。</returns>
    public Task<string> GifCancel() => InvokeGifSessionAsync(session =>
    {
        session.Abort();
        return BridgeResult.OkJson(new { canceled = true });
    });

    /// <summary>
    /// 取当前会话快照（页面挂载时对齐界面用）。
    /// </summary>
    /// <returns>含 active / phase / frameCount / 已录时长与选区尺寸的 JSON；读取异常时 <c>ok=false</c>（<c>StateFailed</c>）。</returns>
    public async Task<string> GifState()
    {
        try
        {
            GifRecorderSnapshot snapshot = await _dispatcher
                .InvokeAsync(() => GetOrCreateGifSession(_dispatcher).Snapshot());

            return BridgeResult.OkJson(snapshot);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("StateFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 释放本页持有的会话（页面卸载）。
    /// </summary>
    /// <remarks>
    /// 🔴 与 Socket / 串口那几页不同，这里**不能**无脑把会话掐掉 —— 用户可能正在录。
    /// 因此：选区内（还没开录）就取消；已经在录就放任它继续，
    /// 收尾结果照样经 <c>gif.done</c> 推给（可能已重新挂载的）页面。
    /// </remarks>
    /// <returns><c>{ canceled }</c>：仅在选区阶段被取消时为 <c>true</c>，正在录制时为 <c>false</c>（会话继续）。</returns>
    public async Task<string> GifReset()
    {
        try
        {
            bool canceled = await _dispatcher.InvokeAsync(() =>
            {
                GifRecorderSession session = GetOrCreateGifSession(_dispatcher);

                if (session.Snapshot().Phase == GifRecorderPhase.Selecting.ToString())
                {
                    session.Abort();
                    return true;
                }

                return false;
            });

            return BridgeResult.OkJson(new { canceled });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("ResetFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 在 UI 线程上执行一次会话操作，并把异常转成 <c>ok=false</c> 的 JSON。
    /// </summary>
    /// <param name="action">接收当前会话、返回结果 JSON 的同步操作。</param>
    /// <returns>操作结果的 JSON 字符串（异常时为 <c>GifActionFailed</c>）。</returns>
    private Task<string> InvokeGifSessionAsync(Func<GifRecorderSession, string> action)
    {
        try
        {
            string result = _dispatcher.Invoke(() => action(GetOrCreateGifSession(_dispatcher)));
            return Task.FromResult(result);
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("GifActionFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }

    // 事件回推

    /// <summary>
    /// 会话状态变化时推送 <c>gif.state</c>（前端据此刷新按钮与计时）。
    /// </summary>
    /// <param name="snapshot">变化后的会话快照。</param>
    private void OnGifStateChanged(GifRecorderSnapshot snapshot) =>
        _eventHub.Publish(HostMessageNames.GifState, new
        {
            active = snapshot.Active,
            phase = snapshot.Phase,
            frameCount = snapshot.FrameCount,
            elapsedSeconds = snapshot.ElapsedSeconds,
            regionWidth = snapshot.RegionWidth,
            regionHeight = snapshot.RegionHeight,
        });

    /// <summary>
    /// 会话收尾时推送 <c>gif.done</c>（成品路径或失败词条）。
    /// </summary>
    /// <param name="result">收尾结果。</param>
    private void OnGifCompleted(GifRecorderResult result) =>
        _eventHub.Publish(HostMessageNames.GifDone, new
        {
            canceled = result.Canceled,
            filePath = result.FilePath ?? string.Empty,
            fileName = result.FileName ?? string.Empty,
            frameCount = result.FrameCount,
            sizeBytes = result.SizeBytes,
            width = result.Width,
            height = result.Height,
            durationMs = result.DurationMs,
            error = result.Error ?? string.Empty,
            errorKey = result.ErrorKey ?? string.Empty,
            errorParams = result.ErrorParams,
        });
}

/// <summary>
/// <see cref="NativeBridge.GifBegin"/> 的参数（前端 JSON 反序列化目标）。
/// </summary>
internal sealed class GifBeginOptions
{
    /// <summary>
    /// 是否把鼠标指针画进每一帧。
    /// </summary>
    public bool IncludeCursor { get; set; } = true;

    /// <summary>
    /// 目标帧率。
    /// </summary>
    public int Fps { get; set; } = 20;

    /// <summary>
    /// 输出目录；空串取桌面。
    /// </summary>
    public string? OutputDirectory { get; set; }
}
