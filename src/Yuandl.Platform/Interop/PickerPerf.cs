// 【模块】src/Yuandl.Platform/Interop/PickerPerf.cs
// 【前端入口】经宿主桥接 NativeBridge.Ai、FileBridge、NativeBridge、NativeBridge.Data 暴露 —— 前端 hostApi.native.*、hostApi.file.*（Yuandl.Web/src/api/host.ts）
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Yuandl.Platform.Interop;

/// <summary>
/// 取色会话的性能采样器 —— **只在环境变量 <c>YUANDL_PICKER_PERF=1</c> 时启用**，默认零开销。
/// </summary>
/// <remarks>
/// <para>
/// 为什么要有它："取色时跟随鼠标有点卡"这类反馈，靠读代码猜瓶颈命中率很低。
/// 实测下来真正的瓶颈是**屏幕读回的固定代价**（本机一次 16.7ms = 一个显示刷新周期，
/// 见 <c>tools/oracle-gdi-speed</c>），而它落在哪条线程上决定了用户是否感觉到卡：
/// 落在钩子回调上会挂起整个系统的鼠标输入，落在 UI 线程上会拖住浮窗。
/// 所以采样器按"**哪条线程花了多久**"分段，而不是按功能分段。
/// </para>
/// <para>
/// 产物：会话结束时把原始采样写成 <c>picker-perf.log</c>（与 exe 同目录），
/// 每行一条记录，字段用逗号分隔，交由 <c>tools/analyze-picker-perf.mjs</c> 汇总。
/// **不做任何聚合/平均**，因为"偶发的长帧"恰恰是卡顿的观感来源，平均值会把它抹平。
/// </para>
/// <para>
/// 记录类型（首字段即类型名）：
/// <list type="bullet">
/// <item><c>hook</c> —— 一次全局钩子回调的**全部**耗时（🔴 这段时间系统鼠标输入被挂起）</item>
/// <item><c>sample</c> —— 采样线程一次"读屏 + 出帧"的耗时</item>
/// <item><c>apply</c> —— UI 线程应用一帧的分段耗时（浮窗定位 / 放大镜 / 前端回推）</item>
/// <item><c>monitor</c> —— 一次「点在哪个显示器上」的查询（<c>EnumDisplayMonitors</c>）</item>
/// <item><c>overlay</c> —— 前端回填浮窗文案的往返时延</item>
/// </list>
/// </para>
/// </remarks>
internal static class PickerPerf
{
    /// <summary>
    /// 是否启用（读一次环境变量，避免热路径上反复查）。
    /// </summary>
    private static readonly bool Active =
        Environment.GetEnvironmentVariable("YUANDL_PICKER_PERF") == "1";

    /// <summary>
    /// 原始采样行。
    /// </summary>
    /// <remarks>
    /// 写入端跨线程（钩子 / 采样线程 / UI 线程都有），但**同一时刻只有一个写入者**：
    /// 采样线程产出时 UI 线程只在等它，反之亦然。为稳妥再加一道锁 —— 采样频率是 60Hz，
    /// 锁的开销完全可以忽略，不该为这点开销赌内存可见性。
    /// </remarks>
    private static readonly List<string> Records = [];

    /// <summary>
    /// 保护 <see cref="Records"/> 的锁。
    /// </summary>
    private static readonly object Gate = new();

    private static int _hookCount;
    private static long _hookUs;
    private static int _sampleCount;
    private static long _readUs;
    private static int _forcedSamples;
    private static int _applyCount;
    private static long _applyUs;
    private static long _hudUs;
    private static long _magnifierUs;
    private static long _publishUs;
    private static int _publishCount;
    private static int _overlayCount;
    private static long _overlayUs;
    private static int _monitorCount;
    private static long _monitorUs;

    /// <summary>
    /// 本轮 <c>Publish</c> 发出的序号 → 发出时刻（TickCount64），用于量前端往返时延。
    /// </summary>
    private static long _lastPublishTick;
    private static int _lastPublishId;

    /// <summary>
    /// 采样是否启用（对应环境变量 <c>YUANDL_PICKER_PERF=1</c>）。
    /// </summary>
    /// <value>启用返回 <c>true</c>；未设置该环境变量时为 <c>false</c>，此时所有采样方法都是空操作。</value>
    internal static bool IsActive => Active;

    /// <summary>
    /// 清空上一轮会话的采样与累计计数（新一轮取色开始时调用）。
    /// </summary>
    internal static void Reset()
    {
        if (!Active)
        {
            return;
        }

        lock (Gate)
        {
            Records.Clear();
        }

        _hookCount = 0;
        _hookUs = 0;
        _sampleCount = 0;
        _readUs = 0;
        _forcedSamples = 0;
        _applyCount = 0;
        _applyUs = 0;
        _hudUs = 0;
        _magnifierUs = 0;
        _publishUs = 0;
        _publishCount = 0;
        _overlayCount = 0;
        _overlayUs = 0;
        _monitorCount = 0;
        _monitorUs = 0;
        _lastPublishTick = 0;
        _lastPublishId = 0;
    }

    /// <summary>
    /// 一次全局钩子回调的总耗时（微秒）。🔴 这段时间整个系统的鼠标输入被挂起。
    /// </summary>
    /// <param name="elapsedUs">本次回调耗时（微秒）。</param>
    internal static void Hook(long elapsedUs)
    {
        if (!Active)
        {
            return;
        }

        _hookCount++;
        _hookUs += elapsedUs;
        Add($"hook,{_hookCount},{elapsedUs}");
    }

    /// <summary>
    /// 采样线程一次"读屏 + 出帧"的耗时（微秒）。
    /// </summary>
    /// <param name="elapsedUs">本帧读屏 + 出帧耗时（微秒）。</param>
    /// <param name="forced">是否由滚轮/进入放大镜触发的补采（位置没变也采）。</param>
    internal static void Sample(long elapsedUs, bool forced)
    {
        if (!Active)
        {
            return;
        }

        _sampleCount++;
        _readUs += elapsedUs;
        if (forced)
        {
            _forcedSamples++;
        }

        Add(FormattableString.Invariant($"sample,{_sampleCount},{elapsedUs},{(forced ? 1 : 0)}"));
    }

    /// <summary>
    /// UI 线程应用一帧的分段耗时（微秒）。
    /// </summary>
    /// <param name="totalUs">整帧应用耗时（微秒）。</param>
    /// <param name="hudUs">浮窗定位耗时（微秒）。</param>
    /// <param name="magnifierUs">放大镜绘制耗时（微秒）。</param>
    /// <param name="publishUs">向前端回推的耗时（微秒）。</param>
    /// <param name="positionChanged">本帧位置是否变化。</param>
    /// <param name="colorChanged">本帧取到的颜色是否变化。</param>
    internal static void Apply(long totalUs, long hudUs, long magnifierUs, long publishUs, bool positionChanged, bool colorChanged)
    {
        if (!Active)
        {
            return;
        }

        _applyCount++;
        _applyUs += totalUs;
        _hudUs += hudUs;
        _magnifierUs += magnifierUs;

        Add(FormattableString.Invariant(
            $"apply,{_applyCount},{totalUs},{hudUs},{magnifierUs},{publishUs},{(positionChanged ? 1 : 0)},{(colorChanged ? 1 : 0)}"));
    }

    /// <summary>
    /// 一次「点在哪个显示器上」的查询耗时（微秒）。
    /// </summary>
    /// <param name="elapsedUs">本次查询耗时（微秒）。</param>
    internal static void MonitorLookup(long elapsedUs)
    {
        if (!Active)
        {
            return;
        }

        _monitorCount++;
        _monitorUs += elapsedUs;
        Add(FormattableString.Invariant($"monitor,{_monitorCount},{elapsedUs}"));
    }

    /// <summary>
    /// 一次颜色发布（宿主 → 前端）。
    /// </summary>
    /// <param name="elapsedUs">本次发布耗时（微秒）。</param>
    internal static void Publish(long elapsedUs)
    {
        if (!Active)
        {
            return;
        }

        _publishCount++;
        _publishUs += elapsedUs;
        _lastPublishTick = Environment.TickCount64;
        _lastPublishId = _publishCount;
    }

    /// <summary>
    /// 前端回填浮窗文案（前端 → 宿主）；记录它与最近一次发布的时延。
    /// </summary>
    /// <param name="elapsedUs">前端回填动作本身的耗时（微秒）。</param>
    internal static void OverlayBack(long elapsedUs)
    {
        if (!Active)
        {
            return;
        }

        _overlayCount++;
        _overlayUs += elapsedUs;

        long roundTripMs = _lastPublishTick == 0 ? -1 : Environment.TickCount64 - _lastPublishTick;
        Add(FormattableString.Invariant($"overlay,{_lastPublishId},{roundTripMs},{elapsedUs}"));
    }

    /// <summary>
    /// 会话结束：把原始采样落盘。
    /// </summary>
    internal static void Flush()
    {
        if (!Active)
        {
            return;
        }

        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "picker-perf.log");
            StringBuilder builder = new();

            // 全是整数计数与微秒累加，与区域性无关 —— 但仍逐段走 Invariant，
            // 免得日后有人往这里塞 double 时被当前区域性的小数点带偏。
            builder.AppendLine(
                FormattableString.Invariant($"# summary hooks={_hookCount} hookUs={_hookUs} samples={_sampleCount} readUs={_readUs} forcedSamples={_forcedSamples}")
                + FormattableString.Invariant($" applies={_applyCount} applyUs={_applyUs} hudUs={_hudUs} magnifierUs={_magnifierUs}")
                + FormattableString.Invariant($" publishes={_publishCount} publishUs={_publishUs} overlays={_overlayCount} overlayUs={_overlayUs}")
                + FormattableString.Invariant($" monitors={_monitorCount} monitorUs={_monitorUs}"));

            lock (Gate)
            {
                foreach (string record in Records)
                {
                    builder.AppendLine(record);
                }

                Records.Clear();
            }

            File.WriteAllText(path, builder.ToString(), Encoding.UTF8);
            AppLog.Info($"[取色] 性能采样已写入 {path}（{_hookCount} 次钩子回调 / {_sampleCount} 次采样 / {_applyCount} 次应用）");
        }
        catch (Exception ex)
        {
            AppLog.Info($"[取色] 性能采样落盘失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 追加一条原始采样行（加锁）。
    /// </summary>
    /// <param name="record">已格式化好的 CSV 行（首字段为记录类型）。</param>
    private static void Add(string record)
    {
        lock (Gate)
        {
            Records.Add(record);
        }
    }
}
