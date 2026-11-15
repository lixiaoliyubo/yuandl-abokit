// 【模块】Yuandl.Services.Desktop/Interop/ColorPickerSession.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.Diagnostics;
using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Yuandl.Services.Desktop.Views;

namespace Yuandl.Platform.Interop;

/// <summary>
/// 屏幕取色会话 —— 一次"点取色按钮 → 选一个像素 → 结束"的完整生命周期。
/// </summary>
/// <remarks>
/// <para>
/// 本类把取色引擎里"必须串起来"的四件事编在一起：全局鼠标钩子、屏幕像素采样、
/// 两个浮窗（放大镜 + 取色浮窗）、系统光标替换，
/// **状态机集中在一处**推进。
/// </para>
/// <para>
/// 🔴 <b>线程分工（性能关键，改动前请先读 tools/oracle-gdi-speed 的实测数据）</b>
/// </para>
/// <para>
/// 实测事实：在 3440×1440 本地会话上，**任何一次屏幕读回都要 16.7ms**
/// （= 一个显示刷新周期），且与图元（<c>GetPixel</c>/<c>BitBlt</c>）、
/// 区域大小（1×1 / 50×50）、是否连读都无关 —— 连读 32 次仍是每次 16.667ms，
/// 吞吐硬顶 60 次/秒。这是显示栈强加的垂直同步等待，不是带宽问题。
/// </para>
/// <para>
/// 由此推出三条铁律（读屏若放在钩子回调里、每次鼠标移动都读一次，
/// 系统鼠标输入会有 ~95% 的时间被挂起 —— 那就是"移动时卡"的根因）：
/// <list type="number">
/// <item><b>钩子回调里绝不读屏</b>：回调期间系统会挂起鼠标输入并等待返回，
/// 里面只许做"记下位置 + 通知采样线程"这种纳秒级的事。</item>
/// <item><b>UI 线程上不读屏</b>：一次读 = 一个刷新周期，放在 UI 线程就是 100% 占用，
/// 浮窗反而跟不动。读屏固定放在 <see cref="SamplerLoop"/> 这条专用线程上。</item>
/// <item><b>位置每变一次只读一次屏</b>：一次 <c>BitBlt</c> 同时供出
/// ①光标下的颜色 ②放大镜的图像 —— 靠 DIB 段（像素在本进程内存里）一次读屏产两样东西。</item>
/// </list>
/// </para>
/// <para>
/// 于是数据流变成三段，各自跑在自己的节奏上：
/// <c>钩子（µs 级）→ 采样线程（每 16.7ms 读一次屏）→ UI 线程（挪浮窗 + 回推前端，~1ms）</c>。
/// </para>
/// </remarks>
internal sealed class ColorPickerSession : IDisposable
{
    /// <summary>
    /// 放大镜抓图边长（与 <see cref="ColorPickerZoomWindow"/> 一致）。
    /// </summary>
    private const int SourceSize = 50;

    /// <summary>
    /// 两次采样之间的最小间隔（毫秒）。60Hz —— 与显示器刷新率对齐。
    /// </summary>
    /// <remarks>
    /// 本机读屏一次就要 16.7ms，这个下限等于不起作用；它的意义在**高刷屏**上：
    /// 240Hz 显示器读屏只要 ~4ms，没有下限就会 240 次/秒地挪窗口、推消息，纯属浪费。
    /// </remarks>
    private const int MinSampleIntervalMs = 16;

    private readonly Dispatcher _dispatcher;
    private readonly IBridgeEventPublisher _eventHub;
    private readonly GlobalMouseHook _hook = new();
    private readonly ColorPickerHudWindow _hud = new();
    private readonly ColorPickerZoomWindow _magnifier = new();

    /// <summary>
    /// 唤醒采样线程的自动复位事件（<c>Set</c> 幂等，可以从钩子回调里安全调用）。
    /// </summary>
    private readonly AutoResetEvent _sampleSignal = new(false);

    /// <summary>
    /// 采样线程。
    /// </summary>
    private Thread? _samplerThread;

    /// <summary>
    /// 采样循环开关（跨线程读写）。
    /// </summary>
    private volatile bool _sampling;

    /// <summary>
    /// 要求采样线程忽略"位置没变"直接采一次（滚轮进入放大镜时用）。
    /// </summary>
    private volatile bool _forceSample;

    /// <summary>
    /// 放大镜是否处于展开状态（决定采样线程要不要做图像；跨线程读写）。
    /// </summary>
    private volatile bool _magnifierOpen;

    /// <summary>
    /// 最新光标位置，打包成一个 <see cref="long"/>：高 32 位 X、低 32 位 Y。
    /// </summary>
    /// <remarks>
    /// 打包是为了让"写位置"在钩子回调和采样线程之间**无锁且原子** ——
    /// x64 上 8 字节对齐的 <c>long</c> 读写是原子的，不会出现
    /// "x 属于这一次移动、y 属于上一次"的错位帧。用锁的话，钩子回调
    /// 万一撞上采样线程持锁，就会把系统鼠标输入多挂一会儿，正是要避免的事。
    /// </remarks>
    private long _latestPoint;

    /// <summary>
    /// 最近一帧采样图像（UI 线程读写；只增不减地替换引用）。
    /// </summary>
    private BitmapSource? _lastFrame;

    private Rgba32 _lastColor;
    private POINT _lastPoint;

    public ColorPickerSession(Dispatcher dispatcher, IBridgeEventPublisher eventHub)
    {
        _dispatcher = dispatcher;
        _eventHub = eventHub;
        _hook.MouseEvent += OnMouseEvent;
    }

    /// <summary>
    /// 会话是否进行中。
    /// </summary>
    public bool IsActive { get; private set; }

    /// <summary>
    /// 自带取色光标的路径（随 exe 复制到输出目录）。
    /// </summary>
    private static string CursorFilePath => Path.Combine(
        AppContext.BaseDirectory, "Resources", "ColorPicker", "colorPicker.cur");

    /// <summary>
    /// 开始取色：装钩子、换光标、显示浮窗、启动采样线程，并**立即采一次当前光标下的颜色**。
    /// </summary>
    /// <returns>是否成功进入取色状态。</returns>
    /// <remarks>
    /// 必须在 UI 线程调用（窗口 + 钩子都归 UI 线程）。
    /// </remarks>
    public bool Start()
    {
        if (IsActive)
        {
            return true;
        }

        try
        {
            _hook.Start();
        }
        catch (Exception ex)
        {
            AppLog.Info($"[取色] 启动失败：{ex.Message}");
            return false;
        }

        PickerPerf.Reset();
        IsActive = true;
        // 🔴 取色期间抑制灵动岛（2026-11-15 用户反馈）：岛悬浮在屏幕顶部中央，
        //    会挡住用户想拾色的屏幕区域 —— 会话收尾（TearDown）还原。
        Yuandl.Services.Desktop.DynamicIsland.DynamicIslandManager.Current.SetCaptureSuppressed(true);
        SystemCursors.TryApply(CursorFilePath);

        POINT cursor = GetCursor();
        Volatile.Write(ref _latestPoint, PackPoint(cursor.X, cursor.Y));
        _lastPoint = cursor;

        // 会话开始这一次读屏可以留在 UI 线程上：整场只此一次 16.7ms，
        // 换来"浮窗一出现就有正确颜色"（用户看到的第一眼不能是空的）。
        _lastColor = DesktopSampler.GetPixel(cursor.X, cursor.Y);

        _hud.SetColor(_lastColor);
        _hud.SetText(string.Empty, string.Empty);
        _hud.ShowNear(cursor.X, cursor.Y);

        StartSampler();

        // 让浮窗文案立刻有内容（前端收到后算好回填）
        long publishStart = Stopwatch.GetTimestamp();
        PublishColor(cursor.X, cursor.Y, _lastColor, HostMessageNames.ColorPickerColor);
        PickerPerf.Publish(ElapsedUs(publishStart, Stopwatch.GetTimestamp()));

        return true;
    }

    /// <summary>
    /// 左键点选：把当前像素作为结果回推，然后收尾。
    /// </summary>
    /// <returns>是否确实结束了一次会话。</returns>
    /// <remarks>
    /// 必须在 UI 线程调用。
    /// </remarks>
    public bool Finish()
    {
        if (!IsActive)
        {
            return false;
        }

        POINT cursor = GetCursor();
        Rgba32 color = DesktopSampler.GetPixel(cursor.X, cursor.Y);

        TearDown();
        PublishColor(cursor.X, cursor.Y, color, HostMessageNames.ColorPickerDone);

        // 灵动岛「取色器」瞬态场景：取到颜色立即展示（岛自己再提供复制按钮）
        PushIslandColor(color);
        return true;
    }

    /// <summary>
    /// 把取色结果推给灵动岛管理器（失败静默 —— 岛是增强能力，不能影响取色收尾）。
    /// </summary>
    /// <param name="color">取到的颜色。</param>
    private void PushIslandColor(Rgba32 color)
    {
        try
        {
            Yuandl.Services.Desktop.DynamicIsland.DynamicIslandManager.Current.ShowPickedColor(
                new Yuandl.Services.Desktop.DynamicIsland.IslandColorInfo(
                    $"#{color.R:X2}{color.G:X2}{color.B:X2}",
                    $"RGB {color.R}, {color.G}, {color.B}",
                    System.Windows.Media.Color.FromRgb(color.R, color.G, color.B)));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[灵动岛] 推送取色结果失败（已忽略）：{ex.Message}");
        }
    }

    /// <summary>
    /// 取消取色（右键等）：不产生结果，只收尾。
    /// </summary>
    /// <returns>是否确实结束了一次会话。</returns>
    /// <remarks>
    /// 必须在 UI 线程调用。
    /// </remarks>
    public bool Cancel()
    {
        if (!IsActive)
        {
            return false;
        }

        TearDown();
        _eventHub.Publish(HostMessageNames.ColorPickerCancel);
        return true;
    }

    /// <summary>
    /// 前端算好浮窗文案后回填（十六进制 + 中文色名）。
    /// </summary>
    /// <remarks>
    /// 必须在 UI 线程调用。
    /// </remarks>
    /// <param name="hex">十六进制颜色文本（如 <c>#FF8800</c>）；<see langword="null"/> 按空串处理。</param>
    /// <param name="name">中文色名（如 <c>橙色</c>）；<see langword="null"/> 按空串处理。</param>
    public void ApplyOverlayText(string? hex, string? name)
    {
        if (!IsActive)
        {
            return;
        }

        long start = Stopwatch.GetTimestamp();
        _hud.SetText(hex ?? string.Empty, name ?? string.Empty);
        PickerPerf.OverlayBack(ElapsedUs(start, Stopwatch.GetTimestamp()));
    }

    // 钩子事件（UI 线程、且系统正在等待返回 —— 只做纳秒级的事）

    /// <summary>
    /// 全局鼠标钩子回调：只记录位置/投递动作，**绝不读屏**（读屏放采样线程）。
    /// </summary>
    /// <param name="sender">事件源（钩子服务，未使用）。</param>
    /// <param name="e">鼠标事件参数：按键类型、屏幕坐标与滚轮增量。</param>
    private void OnMouseEvent(object? sender, GlobalMouseHookEventArgs e)
    {
        long hookStart = Stopwatch.GetTimestamp();

        switch (e.Button)
        {
            case GlobalMouseButton.Move:
                // 🔴 只记位置，**不读屏**：读一次就是 16.7ms，而这段时间
                // 整个系统的鼠标输入都被挂起 —— 在钩子回调里取像素正是"移动时卡"的根因。
                Volatile.Write(ref _latestPoint, PackPoint(e.Position.X, e.Position.Y));
                _sampleSignal.Set();
                break;

            case GlobalMouseButton.LeftDown:
                // 立即收尾（但收尾要在 UI 线程的消息循环里做，回调里只投递）
                _dispatcher.BeginInvoke(DispatcherPriority.Input, () => Finish());
                break;

            case GlobalMouseButton.RightUp:
                _dispatcher.BeginInvoke(DispatcherPriority.Input, () => Cancel());
                break;

            case GlobalMouseButton.Wheel:
                int delta = e.WheelDelta;
                int x = e.Position.X;
                int y = e.Position.Y;
                _dispatcher.BeginInvoke(DispatcherPriority.Input, () => OnWheel(delta, x, y));
                break;

            default:
                break;
        }

        PickerPerf.Hook(ElapsedUs(hookStart, Stopwatch.GetTimestamp()));
    }

    /// <summary>
    /// 滚轮：进入/退出放大镜（在 UI 线程上跑 —— 它会挪分层窗口）。
    /// </summary>
    /// <param name="delta">滚轮增量：大于 0 逐级放大，小于 0 逐级缩小，0 不动作。</param>
    /// <param name="x">滚轮发生时鼠标的屏幕 X 坐标（物理像素）。</param>
    /// <param name="y">滚轮发生时鼠标的屏幕 Y 坐标（物理像素）。</param>
    private void OnWheel(int delta, int x, int y)
    {
        if (!IsActive)
        {
            return;
        }

        if (delta > 0)
        {
            bool entering = _magnifier.Level == ColorPickerZoomWindow.MinZoomLevel;
            if (entering)
            {
                // 先置位再放大：放大镜要用到采样线程产出的图像
                _magnifierOpen = true;
                _forceSample = true;
                _sampleSignal.Set();
            }

            _magnifier.ZoomIn(x, y, _lastFrame);
        }
        else if (delta < 0)
        {
            _magnifier.ZoomOut(x, y, _lastFrame);
        }

        _magnifierOpen = _magnifier.Level > ColorPickerZoomWindow.MinZoomLevel;
    }

    // 采样线程：唯一读屏的地方

    private void StartSampler()
    {
        _sampling = true;
        _samplerThread = new Thread(SamplerLoop)
        {
            IsBackground = true,
            Name = "取色屏幕采样",
        };

        _samplerThread.Start();
    }

    /// <summary>
    /// 采样循环：等位置变化 → 读一次屏 → 把结果丢给 UI 线程。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 这条线程存在的唯一理由，就是让那 16.7ms 的读屏**不阻塞任何人**：
    /// 它自己慢慢等垂直同步，UI 线程和钩子回调都不受影响。
    /// </para>
    /// <para>
    /// 位置没变就不读 —— 鼠标停着的时候整场零读屏，这是白捡的。
    /// </para>
    /// </remarks>
    private void SamplerLoop()
    {
        using ScreenSampleSurface? surface = ScreenSampleSurface.TryCreate(SourceSize, SourceSize);
        if (surface is null)
        {
            // 拿不到 DC/DIB：退回"只有颜色、没有放大镜"的降级形态。
            // 仍然在采样线程上读，所以 UI 与钩子照样不被拖累。
            AppLog.Info("[取色] 采样面创建失败，放大镜图像将不可用（颜色仍可采）");
        }

        int lastX = int.MinValue;
        int lastY = int.MinValue;

        while (_sampling)
        {
            _sampleSignal.WaitOne(50);
            if (!_sampling)
            {
                break;
            }

            long started = Stopwatch.GetTimestamp();

            bool force = _forceSample;
            _forceSample = false;

            long packed = Volatile.Read(ref _latestPoint);
            int x = (int)(packed >> 32);
            int y = (int)packed;

            if (!force && x == lastX && y == lastY)
            {
                continue;
            }

            lastX = x;
            lastY = y;

            Rgba32 color;
            BitmapSource? frame = null;

            if (surface is not null && surface.Capture(x - (SourceSize / 2), y - (SourceSize / 2)))
            {
                // 一次 BitBlt 出两样东西：中心像素就是光标下的颜色
                color = surface.ReadPixel(SourceSize / 2, SourceSize / 2);

                if (_magnifierOpen)
                {
                    frame = surface.CreateFrame();
                }
            }
            else if (surface is not null && surface.CapturePixel(x, y))
            {
                // 贴屏幕边时整块区域拷不了（源矩形出界），只取光标那一格
                color = surface.ReadPixel(0, 0);
            }
            else
            {
                // 连一个像素都拿不到（整块区域与单点都在屏幕外）：保留上一次的颜色，不上报。
                // 这里跨线程读 _lastColor 是**故意**的：4 字节结构体读不会撕裂出崩溃，
                // 最坏也只是拿到一个混合值，而"屏幕外"本来就是异常路径。
                color = _lastColor;
            }

            PickerPerf.Sample(ElapsedUs(started, Stopwatch.GetTimestamp()), force);

            SampleSnapshot snapshot = new(x, y, color, frame);
            PostToUi(snapshot);

            PauseToMinInterval(started);
        }
    }

    /// <summary>
    /// 把采样结果丢回 UI 线程应用（不等待 —— 采样节奏不该被 UI 拖慢）。
    /// </summary>
    /// <param name="snapshot">本次采样得到的坐标、颜色与截帧。</param>
    private void PostToUi(SampleSnapshot snapshot)
    {
        try
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Render, () => ApplySnapshot(snapshot));
        }
        catch (Exception ex) when (ex is TaskCanceledException or InvalidOperationException)
        {
            // 调度器正在关闭（应用退出路径），丢弃这一帧即可
        }
    }

    /// <summary>
    /// 把两次采样之间的间隔补到 <see cref="MinSampleIntervalMs"/>（只对高刷屏有意义）。
    /// </summary>
    /// <param name="started">本轮采样开始的 <c>Stopwatch</c> 时间戳。</param>
    private static void PauseToMinInterval(long started)
    {
        long spentMs = ElapsedUs(started, Stopwatch.GetTimestamp()) / 1000;
        int remaining = (int)(MinSampleIntervalMs - spentMs);

        if (remaining > 0)
        {
            Thread.Sleep(remaining);
        }
    }

    // UI 线程：应用一帧采样

    /// <summary>
    /// 在 UI 线程上应用一帧采样：挪浮窗/放大镜、颜色变化时才推事件。
    /// </summary>
    /// <param name="snapshot">采样线程产出的一帧结果（坐标、颜色、截帧）。</param>
    private void ApplySnapshot(SampleSnapshot snapshot)
    {
        if (!IsActive)
        {
            return;
        }

        long applyStart = Stopwatch.GetTimestamp();

        if (snapshot.Frame is not null)
        {
            // 记住最近一帧：滚轮进放大镜时"先显形再补采"要用它，避免空窗
            _lastFrame = snapshot.Frame;
        }

        bool positionChanged = _lastPoint.X != snapshot.X || _lastPoint.Y != snapshot.Y;
        long hudUs = 0;
        long magnifierUs = 0;

        if (positionChanged)
        {
            _lastPoint = new POINT { X = snapshot.X, Y = snapshot.Y };

            long t0 = Stopwatch.GetTimestamp();
            _hud.PlaceNear(snapshot.X, snapshot.Y);
            long t1 = Stopwatch.GetTimestamp();
            _magnifier.Follow(snapshot.X, snapshot.Y, snapshot.Frame);
            long t2 = Stopwatch.GetTimestamp();

            hudUs = ElapsedUs(t0, t1);
            magnifierUs = ElapsedUs(t1, t2);
        }
        else if (snapshot.Frame is not null)
        {
            // 位置没动但内容变了（滚轮刚进入放大镜时的补采）—— 只刷图像，不挪窗
            _magnifier.SetFrame(snapshot.Frame);
        }

        bool colorChanged = !SameColor(_lastColor, snapshot.Color);
        long publishUs = 0;

        if (colorChanged)
        {
            _lastColor = snapshot.Color;
            _hud.SetColor(snapshot.Color);

            long p0 = Stopwatch.GetTimestamp();
            PublishColor(snapshot.X, snapshot.Y, snapshot.Color, HostMessageNames.ColorPickerColor);
            long p1 = Stopwatch.GetTimestamp();

            publishUs = ElapsedUs(p0, p1);
            PickerPerf.Publish(publishUs);
        }

        PickerPerf.Apply(ElapsedUs(applyStart, Stopwatch.GetTimestamp()), hudUs, magnifierUs, publishUs, positionChanged, colorChanged);
    }

    // 收尾

    /// <summary>
    /// 停钩子、还原光标、收浮窗（UI 线程）。
    /// </summary>
    private void TearDown()
    {
        IsActive = false;
        // 解除灵动岛抑制（Start 时设上的；收尾/取消/落点三条路径都经这里）
        Yuandl.Services.Desktop.DynamicIsland.DynamicIslandManager.Current.SetCaptureSuppressed(false);

        // 先停采样线程：它可能正卡在 16.7ms 的读屏里，等它出来再卸钩子/收窗，
        // 免得它把一帧结果投递到一个已经收掉的会话上（ApplySnapshot 有 IsActive 兜底，这里只是干净）。
        StopSampler();

        _hook.Stop();
        SystemCursors.Restore();

        _magnifierOpen = false;
        _lastFrame = null;
        _magnifier.Reset();
        _hud.HideOverlay();

        // 采样只在会话结束时落盘（默认未开启时是空操作）
        PickerPerf.Flush();
    }

    private void StopSampler()
    {
        Thread? thread = _samplerThread;
        if (thread is null)
        {
            return;
        }

        _sampling = false;
        _sampleSignal.Set();

        // 采样线程最多阻塞在一个读屏周期上（本机 ~16.7ms），给足余量
        if (!thread.Join(500))
        {
            AppLog.Info("[取色] 采样线程未在 500ms 内退出（已标记停止，不再阻塞收尾）");
        }

        _samplerThread = null;
    }

    /// <summary>
    /// 向前端推一条颜色事件（ARGB + 屏幕坐标）。
    /// </summary>
    /// <param name="x">取色点的屏幕 X 坐标（物理像素）。</param>
    /// <param name="y">取色点的屏幕 Y 坐标（物理像素）。</param>
    /// <param name="color">取到的颜色（含 Alpha）。</param>
    /// <param name="messageName">事件名，取 <see cref="HostMessageNames.ColorPickerColor"/> 或 <see cref="HostMessageNames.ColorPickerDone"/>。</param>
    private void PublishColor(int x, int y, Rgba32 color, string messageName) =>
        _eventHub.Publish(messageName, new
        {
            a = color.A,
            r = color.R,
            g = color.G,
            b = color.B,
            x,
            y,
        });

    /// <summary>
    /// 判断两色是否完全相同（含 Alpha，逐通道比较）。
    /// </summary>
    /// <param name="left">左值颜色。</param>
    /// <param name="right">右值颜色。</param>
    /// <returns><c>true</c> = ARGB 四个通道全部相等。</returns>
    private static bool SameColor(Rgba32 left, Rgba32 right) =>
        left.A == right.A && left.R == right.R && left.G == right.G && left.B == right.B;

    /// <summary>
    /// 读当前鼠标的屏幕坐标。
    /// </summary>
    /// <returns>光标位置（物理像素）；<c>GetCursorPos</c> 失败时返回 (0,0)。</returns>
    private static POINT GetCursor() =>
        NativeMethods.GetCursorPos(out POINT point) ? point : default;

    /// <summary>
    /// 把 x/y 打包进一个 <c>long</c>（见 <see cref="_latestPoint"/> 的注释）。
    /// </summary>
    /// <param name="x">屏幕 X 坐标（32 位有符号）。</param>
    /// <param name="y">屏幕 Y 坐标，写入低 32 位。</param>
    /// <returns>高位为 X、低位为 Y 的 64 位值，可被 <see cref="Volatile"/> 原子读写。</returns>
    private static long PackPoint(int x, int y) => ((long)x << 32) | (uint)y;

    /// <summary>
    /// 两个时间戳之间的微秒数（<c>Stopwatch.Frequency</c> 换算，无分配）。
    /// </summary>
    /// <param name="from">起始 <c>Stopwatch</c> 时间戳。</param>
    /// <param name="to">结束 <c>Stopwatch</c> 时间戳。</param>
    /// <returns>时间间隔的微秒数（整数截断，可能为负若 <paramref name="to"/> 早于 <paramref name="from"/>）。</returns>
    private static long ElapsedUs(long from, long to) =>
        (to - from) * 1_000_000L / Stopwatch.Frequency;

    public void Dispose()
    {
        TearDown();
        _hook.MouseEvent -= OnMouseEvent;
        _hook.Dispose();
        _sampleSignal.Dispose();
    }

    /// <summary>
    /// 一帧采样结果（不可变，可安全跨线程传递）。
    /// </summary>
    private readonly record struct SampleSnapshot(int X, int Y, Rgba32 Color, BitmapSource? Frame);
}
