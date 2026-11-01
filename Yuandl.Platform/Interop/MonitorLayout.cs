// 【模块】Yuandl.Platform/Interop/MonitorLayout.cs
// 【前端入口】经宿主桥接 NativeBridge.Duplicate 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;

namespace Yuandl.Platform.Interop;

/// <summary>
/// 显示器矩形（**物理**像素，多屏拼成的虚拟桌面坐标系）。
/// </summary>
/// <param name="Left">左边界 X（物理像素，可为负，副屏在主屏左侧时为负）。</param>
/// <param name="Top">上边界 Y（物理像素，可为负）。</param>
/// <param name="Right">右边界 X（物理像素，不含在矩形内）。</param>
/// <param name="Bottom">下边界 Y（物理像素，不含在矩形内）。</param>
internal readonly record struct ScreenRect(int Left, int Top, int Right, int Bottom)
{
    /// <summary>
    /// 显示器宽度（物理像素）。
    /// </summary>
    public int Width => Right - Left;

    /// <summary>
    /// 显示器高度（物理像素）。
    /// </summary>
    public int Height => Bottom - Top;

    /// <summary>
    /// 点是否落在本显示器内（右下开区间，与 <c>MonitorFromPoint</c> 左闭右开一致）。
    /// </summary>
    /// <param name="x">物理像素横坐标。</param>
    /// <param name="y">物理像素纵坐标。</param>
    /// <returns>落在本显示器内返回 <see langword="true"/>。</returns>
    public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;
}

/// <summary>
/// 显示器布局查询（浮窗避让 + 多屏命中 + DPI 换算）。
/// </summary>
/// <remarks>
/// <para>
/// 基于 <c>EnumDisplayMonitors</c> + <c>GetMonitorInfo</c> 查询显示器信息，
/// 并补回 <c>rcWork</c>（工作区，排除任务栏等停靠区域）——
/// 钉图窗（§6.61）的"最大化"必须贴工作区而不是整屏，否则会盖住任务栏。
/// </para>
/// <para>
/// <b>DPI</b>：WPF 的 <c>Window.Left/Top</c> 是**设备无关像素**，其换算比例由该窗口
/// 所在显示器的 DPI 决定；因此这里取的是**浮窗自身**的 DPI ——
/// 多屏不同缩放时前者才是正确的，且窗口一移动 WPF 就会更新它。
/// </para>
/// </remarks>
internal static class MonitorLayout
{
    /// <summary>
    /// 显示器布局缓存的有效期（毫秒）。
    /// </summary>
    /// <remarks>
    /// 显示器插拔是低频事件，而取色时**每一帧**都要问一次"光标在哪个显示器上"。
    /// 不缓存的话每帧都要 <c>EnumDisplayMonitors</c> + 每个显示器一次 <c>GetMonitorInfo</c>
    /// 外加一个 <see cref="List{T}"/> 分配（实测 p50 15µs、max 1.2ms）。
    /// 命中不到缓存时会立刻重枚举一次，所以插拔显示器不会被这个 TTL 卡住。
    /// </remarks>
    private const long CacheTtlMs = 2000;

    private static readonly object Gate = new();

    /// <summary>
    /// 缓存条目：同一显示器的整屏矩形与工作区矩形（索引一一对应）。
    /// </summary>
    private sealed class MonitorCache
    {
        /// <summary>
        /// 各显示器的整屏矩形（物理像素，顺序由枚举决定）。
        /// </summary>
        public required ScreenRect[] Monitors { get; init; }

        /// <summary>
        /// 各显示器的工作区矩形，索引与 <see cref="Monitors"/> 一一对应。
        /// </summary>
        public required ScreenRect[] WorkAreas { get; init; }
    }

    private static MonitorCache? _cached;
    private static long _cachedAtMs;

    /// <summary>
    /// 枚举全部显示器整屏矩形（物理像素）。枚举失败时返回空列表，调用方需容忍。
    /// </summary>
    /// <returns>各显示器的整屏矩形；取缓存，最多滞后 <see cref="CacheTtlMs"/> 毫秒。</returns>
    public static IReadOnlyList<ScreenRect> GetAll()
    {
        lock (Gate)
        {
            return GetCacheLocked().Monitors;
        }
    }

    /// <summary>
    /// 丢掉缓存并立刻重枚举（命不中任何显示器时用）。
    /// </summary>
    /// <returns>重枚举后的新缓存（缓存时间戳已刷新）。</returns>
    private static MonitorCache Refresh()
    {
        lock (Gate)
        {
            _cached = Enumerate();
            _cachedAtMs = Environment.TickCount64;
            return _cached;
        }
    }

    /// <summary>
    /// 在已持有 <see cref="Gate"/> 的前提下取缓存，超过 <see cref="CacheTtlMs"/> 则重枚举。
    /// </summary>
    /// <returns>当前有效的显示器缓存，永不为 <c>null</c>。</returns>
    private static MonitorCache GetCacheLocked()
    {
        long now = Environment.TickCount64;
        if (_cached is null || now - _cachedAtMs >= CacheTtlMs)
        {
            _cached = Enumerate();
            _cachedAtMs = now;
        }

        return _cached;
    }

    /// <summary>
    /// 调用 <c>EnumDisplayMonitors</c> 实际枚举一次，收集整屏矩形与工作区矩形。
    /// </summary>
    /// <returns>新建的缓存对象；一个显示器都没枚举到时两个数组均为空。</returns>
    private static MonitorCache Enumerate()
    {
        List<ScreenRect> monitors = [];
        List<ScreenRect> workAreas = [];

        // 回调委托必须在调用期间保持存活（P/Invoke 只传函数指针）
        MonitorEnumProc callback = (monitor, _, _, _) =>
        {
            MONITORINFO info = new() { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (NativeMethods.GetMonitorInfo(monitor, ref info))
            {
                monitors.Add(new ScreenRect(
                    info.rcMonitor.Left,
                    info.rcMonitor.Top,
                    info.rcMonitor.Right,
                    info.rcMonitor.Bottom));
                workAreas.Add(new ScreenRect(
                    info.rcWork.Left,
                    info.rcWork.Top,
                    info.rcWork.Right,
                    info.rcWork.Bottom));
            }

            return true;
        };

        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        GC.KeepAlive(callback);

        return new MonitorCache { Monitors = [.. monitors], WorkAreas = [.. workAreas] };
    }

    /// <summary>
    /// 找出包含指定点的显示器；都命中不到时回退到（0,0,1920,1080）这样一个"最小可用"矩形。
    /// </summary>
    /// <param name="x">物理像素横坐标（虚拟桌面坐标系）。</param>
    /// <param name="y">物理像素纵坐标（虚拟桌面坐标系）。</param>
    /// <returns>命中的显示器整屏矩形；全部落空时为回退矩形。</returns>
    /// <remarks>
    /// 找不到时回退到主屏尺寸而不是 <c>new Rect(0,0,0,0)</c>：
    /// 后者会让避让判断里 <c>左边界 + 285 &gt; 0</c> 恒成立、浮窗被推到光标左侧，
    /// 是失败路径上的怪行为（正常多屏/单屏下两者都不会走到）。
    /// </remarks>
    public static ScreenRect FindContaining(int x, int y)
    {
        long start = Stopwatch.GetTimestamp();

        if (!TryFind(x, y, GetAll(), out ScreenRect result))
        {
            // 缓存里一个都没命中 —— 可能刚插了显示器，重枚举一次通常就救回来了。
            // （光标落在所有显示器之外时重枚举也救不回来，那时用回退矩形。）
            if (!TryFind(x, y, Refresh().Monitors, out result))
            {
                result = FallbackMonitor;
            }
        }

        PickerPerf.MonitorLookup((Stopwatch.GetTimestamp() - start) * 1_000_000L / Stopwatch.Frequency);
        return result;
    }

    /// <summary>
    /// 在给定矩形集合里查包含该点的第一个显示器。
    /// </summary>
    /// <param name="x">物理像素横坐标。</param>
    /// <param name="y">物理像素纵坐标。</param>
    /// <param name="monitors">待匹配的显示器矩形集合。</param>
    /// <param name="result">命中时写回该显示器矩形，否则写回 <c>default</c>。</param>
    /// <returns>命中返回 <see langword="true"/>；全部不含该点时返回 <see langword="false"/>。</returns>
    private static bool TryFind(int x, int y, IReadOnlyList<ScreenRect> monitors, out ScreenRect result)
    {
        foreach (ScreenRect monitor in monitors)
        {
            if (monitor.Contains(x, y))
            {
                result = monitor;
                return true;
            }
        }

        result = default;
        return false;
    }

    /// <summary>
    /// 命中不到任何显示器时的回退矩形（主屏默认尺寸）。
    /// </summary>
    private static readonly ScreenRect FallbackMonitor = new(0, 0, 1920, 1080);

    /// <summary>
    /// 找出包含指定物理像素点的显示器<b>工作区</b>（<c>rcWork</c>，排除任务栏等停靠区域）。
    /// 命中不到时回退到整屏矩形（与 <see cref="FindContaining"/> 的回退一致）。
    /// </summary>
    /// <param name="x">物理像素横坐标（虚拟桌面坐标系）。</param>
    /// <param name="y">物理像素纵坐标（虚拟桌面坐标系）。</param>
    /// <returns>该显示器的工作区矩形；全部落空时为回退矩形。</returns>
    /// <remarks>
    /// 钉图窗（§6.61）"最大化"用：最大化应贴工作区而不是整屏，否则盖住任务栏。
    /// </remarks>
    public static ScreenRect GetWorkArea(int x, int y)
    {
        lock (Gate)
        {
            MonitorCache cache = GetCacheLocked();
            int index = IndexOfContaining(cache.Monitors, x, y);
            if (index < 0)
            {
                // 同 FindContaining：可能刚插了显示器，重枚举一次通常就救回来
                cache = Refresh();
                index = IndexOfContaining(cache.Monitors, x, y);
            }

            return index >= 0 ? cache.WorkAreas[index] : FallbackMonitor;
        }
    }

    /// <summary>
    /// 在矩形集合里查包含该点的显示器下标。
    /// </summary>
    /// <param name="monitors">待匹配的显示器矩形集合。</param>
    /// <param name="x">物理像素横坐标。</param>
    /// <param name="y">物理像素纵坐标。</param>
    /// <returns>命中项的下标（从 0 起）；全部不含该点时返回 <c>-1</c>。</returns>
    private static int IndexOfContaining(IReadOnlyList<ScreenRect> monitors, int x, int y)
    {
        for (int i = 0; i < monitors.Count; i++)
        {
            if (monitors[i].Contains(x, y))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// 取某个窗口当前的 DPI 缩放比例（取不到时按 1.0 处理）。
    /// </summary>
    /// <param name="visual">窗口的可视元素；为 <c>null</c> 时直接返回 1.0。</param>
    /// <returns>横向 DPI 缩放比例（1.0 = 96 DPI，1.5 = 150%）。</returns>
    public static double GetDpiScale(Visual? visual)
    {
        if (visual is null)
        {
            return 1.0;
        }

        try
        {
            DpiScale dpi = VisualTreeHelper.GetDpi(visual);
            return dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        }
        catch (Exception)
        {
            return 1.0;
        }
    }

    /// <summary>
    /// 把物理像素坐标换算成窗口所用的 DIP 坐标。
    /// </summary>
    /// <param name="x">物理像素横坐标。</param>
    /// <param name="y">物理像素纵坐标。</param>
    /// <param name="dpiScale">目标窗口的缩放比例（由 <see cref="GetDpiScale"/> 取得，须大于 0）。</param>
    /// <returns>设备无关像素坐标。</returns>
    public static Point ToDips(int x, int y, double dpiScale) => new(x / dpiScale, y / dpiScale);
}
