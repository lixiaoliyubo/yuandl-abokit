// 【模块】Yuandl.Services/System/ScreenGammaService.cs
// 【前端入口】经宿主桥接 NativeBridge.ScreenAdjust 暴露 —— 前端 hostApi.screenAdjust.*（Yuandl.Web/src/api/host.ts）
// 🔴 命名空间刻意叫 ScreenAdjust 而非 Yuandl.Services.System：后者会遮蔽全局 System
//    （System.Text / System.Threading 等全部解析失败），同目录其它文件都用 SystemInfo /
//    SystemTools 等变体规避。
// 【前端入口】经宿主桥接 NativeBridge.ScreenAdjust 暴露 —— 前端 hostApi.screenAdjust.*（Yuandl.Web/src/api/host.ts）
using System.Runtime.InteropServices;
using System.Threading;

namespace Yuandl.Services.ScreenAdjust;

/// <summary>
/// 屏幕调节参数。
/// </summary>
/// <param name="Brightness">亮度 0–100（默认 100 = 原始）。</param>
/// <param name="Contrast">对比度 -100–100（默认 0）。</param>
/// <param name="Gamma">伽马 0.1–5（默认 1；&lt;1 提亮 &gt;1 压暗，与显示设置口径一致）。</param>
/// <param name="Kelvin">色温 1500–12000 K（默认 6500 = 中性）。</param>
/// <param name="Saturation">饱和度 -100–100（默认 0；曲线近似实现，见服务类 remarks）。</param>
/// <param name="Red">红通道增益 -100–100（默认 0）。</param>
/// <param name="Green">绿通道增益 -100–100（默认 0）。</param>
/// <param name="Blue">蓝通道增益 -100–100（默认 0）。</param>
public sealed record ScreenAdjustParams(
    double Brightness,
    double Contrast,
    double Gamma,
    double Kelvin,
    double Saturation,
    double Red,
    double Green,
    double Blue)
{
    /// <summary>
    /// 是否为全中性参数（全部滑杆处于默认值，等于还原原始曲线）。
    /// </summary>
    public bool IsNeutral =>
        Brightness >= 100 && Contrast == 0 && Math.Abs(Gamma - 1) < 0.001 &&
        Kelvin == 6500 && Saturation == 0 && Red == 0 && Green == 0 && Blue == 0;
}

/// <summary>
/// 全屏明暗 / 对比度 / 伽马 / 色温 / 饱和度调节（GDI Gamma Ramp 实现）。
/// </summary>
/// <remarks>
/// <para>
/// <b>原理</b>：每块显示器的显卡查找表（Gamma Ramp）是 3 条 256 项 16 位曲线，
/// GPU 合成后逐通道过表输出。把亮度 / 对比度 / 伽马 / 色温增益 / 饱和度曲线
/// 预乘进这张表，就得到系统级全屏调节 —— 不依赖显示器 DDC/CI 支持。
/// </para>
/// <para>
/// 🔴 <b>饱和度是近似实现</b>：Gamma Ramp 逐通道独立映射，数学上无法做跨通道混合
/// （真正的饱和度需要 R 输出依赖 G/B 输入）。这里用「按当前中间调拉伸通道分布」近似 ——
/// 灰阶不动、彩色拉开，视觉上等效提饱和；与滤镜级精确效果有差别。
/// </para>
/// <para>
/// 🔴 <b>驱动安全阀</b>：GDI 会拒绝过激的曲线（防止用户把自己锁在黑屏外）。
/// 应用失败时按 2.5% → 5% → 10% 逐级抬底重试，并把最终成功档回传给前端展示。
/// </para>
/// </remarks>
public static class ScreenGammaService
{
    /// <summary>
    /// 中性色温（该温度下通道增益恰好为 1，作为归一化基准）。
    /// </summary>
    private const double NeutralKelvin = 6500;

    /// <summary>
    /// 驱动拒绝时的抬底档（0–65535 尺度）。
    /// </summary>
    private static readonly int[] Floors = [0, 1638, 3277, 6554];

    /// <summary>
    /// 各显示器应用前的原始曲线（复位用；键 = 显示器设备名，值为 GDI 扁平 3×256 布局）。
    /// </summary>
    /// <remarks>
    /// 🔴 必须存扁平数组：<c>GetDeviceGammaRamp</c> 填的是传入的那个数组本体——
    /// 若存锯齿数组、把 <see cref="Flatten"/> 产出的**临时副本**喂给它，副本被填了、
    /// 正主还是全零，reset 就会拿全零曲线被驱动拒绝（首版真实踩坑）。
    /// </remarks>
    private static readonly Dictionary<string, ushort[]> Originals = [];

    /// <summary>
    /// 保护 <see cref="Originals"/> 的锁。
    /// </summary>
    private static readonly object Gate = new();

    /// <summary>
    /// 把参数应用到全部显示器。
    /// </summary>
    /// <param name="p">调节参数。</param>
    /// <returns>应用结果：<c>Ok</c> 成功（<c>AppliedFloor</c> 记录最终抬底档），失败含原因。</returns>
    public static ScreenApplyResult Apply(ScreenAdjustParams p)
    {
        if (p.IsNeutral)
        {
            return Reset();
        }

        ushort[][] ramp = BuildRamp(p);
        string[] monitors = EnumerateMonitors();
        var failures = new List<string>();
        bool any = false;
        int bestFloor = int.MaxValue;

        foreach (string device in monitors)
        {
            IntPtr dc = CreateDCW(device);
            if (dc == IntPtr.Zero)
            {
                failures.Add($"{device}: CreateDC failed");
                continue;
            }

            try
            {
                // 首次触碰该显示器时留档原始曲线（精确复位用）
                lock (Gate)
                {
                    if (!Originals.ContainsKey(device))
                    {
                        var original = new ushort[768];
                        if (GetDeviceGammaRamp(dc, original))
                        {
                            Originals[device] = original;
                        }
                    }
                }

                bool ok = false;
                foreach (int floor in Floors)
                {
                    if (TrySetRamp(dc, Flatten(RaiseFloor(ramp, floor))))
                    {
                        ok = true;
                        if (floor < bestFloor)
                        {
                            bestFloor = floor;
                        }

                        break;
                    }
                }

                if (ok)
                {
                    any = true;
                }
                else
                {
                    failures.Add($"{device}: SetDeviceGammaRamp rejected");
                }
            }
            finally
            {
                DeleteDC(dc);
            }
        }

        int appliedFloor = bestFloor == int.MaxValue ? Floors[^1] : bestFloor;
        return failures.Count == 0 && any
            ? new ScreenApplyResult(true, appliedFloor, null)
            : new ScreenApplyResult(any, appliedFloor, string.Join("; ", failures));
    }

    /// <summary>
    /// 还原全部显示器为应用前的原始曲线（没改过就是恒等曲线，安全幂等）。
    /// </summary>
    /// <returns>应用结果。</returns>
    public static ScreenApplyResult Reset()
    {
        string[] monitors = EnumerateMonitors();
        var failures = new List<string>();
        bool any = false;

        foreach (string device in monitors)
        {
            IntPtr dc = CreateDCW(device);
            if (dc == IntPtr.Zero)
            {
                continue;
            }

            try
            {
                lock (Gate)
                {
                    ushort[]? original = Originals.GetValueOrDefault(device);
                    ushort[] target = original ?? Flatten(IdentityRamp());
                    if (TrySetRamp(dc, target))
                    {
                        any = true;
                        Originals.Remove(device);
                    }
                    else
                    {
                        failures.Add($"{device}: reset rejected");
                    }
                }
            }
            finally
            {
                DeleteDC(dc);
            }
        }

        return failures.Count == 0
            ? new ScreenApplyResult(true, 0, null)
            : new ScreenApplyResult(any, 0, string.Join("; ", failures));
    }

    /* 曲线计算                                                                   */

    /// <summary>
    /// 按参数计算三条 0–65535 曲线。
    /// </summary>
    /// <param name="p">调节参数。</param>
    /// <returns>3 × 256 曲线（R/G/B）。</returns>
    private static ushort[][] BuildRamp(ScreenAdjustParams p)
    {
        double brightness = Math.Clamp(p.Brightness, 0, 100) / 100.0;
        double contrast = Math.Clamp(p.Contrast, -100, 100) / 100.0;
        double gamma = Math.Clamp(p.Gamma, 0.1, 5);
        double sat = Math.Clamp(p.Saturation, -100, 100) / 100.0;

        (double kr, double kg, double kb) = KelvinGains(p.Kelvin);
        double gainR = kr * (1 + Math.Clamp(p.Red, -100, 100) / 100.0);
        double gainG = kg * (1 + Math.Clamp(p.Green, -100, 100) / 100.0);
        double gainB = kb * (1 + Math.Clamp(p.Blue, -100, 100) / 100.0);
        double[] gains = [gainR, gainG, gainB];

        var ramp = NewRamp();
        for (int c = 0; c < 3; c++)
        {
            // 饱和度近似的中点：当前参数下输入 0.5 的输出值（灰阶基准）
            double mid = MidOut(0.5, brightness, contrast, gamma, gains[c]);

            ushort prev = 0;
            for (int i = 0; i < 256; i++)
            {
                double v = i / 255.0;
                v = MidOut(v, brightness, contrast, gamma, gains[c]);
                // 饱和度近似：绕中间调拉伸（灰阶 in==mid 不动）
                v = mid + (v - mid) * (1 + sat);
                v = Math.Clamp(v, 0, 1) * 65535;

                ushort word = (ushort)Math.Clamp((int)Math.Round(v), 0, 65535);
                // 🔴 逐通道单调不减：部分驱动把非单调曲线直接判非法
                if (i > 0 && word < prev)
                {
                    word = prev;
                }
                prev = word;
                ramp[c][i] = word;
            }
        }

        return ramp;
    }

    /// <summary>
    /// 单输入值过「对比度 → 伽马 → 亮度 → 通道增益」链。
    /// </summary>
    /// <param name="v">归一化输入 0–1。</param>
    /// <param name="brightness">亮度因子 0–1。</param>
    /// <param name="contrast">对比度 -1–1。</param>
    /// <param name="gamma">伽马值。</param>
    /// <param name="gain">本通道增益。</param>
    /// <returns>归一化输出（可为负/超 1，调用方截断）。</returns>
    private static double MidOut(double v, double brightness, double contrast, double gamma, double gain)
    {
        v = 0.5 + (v - 0.5) * (1 + contrast);
        v = Math.Clamp(v, 0, 1);
        v = Math.Pow(v, 1 / gamma);
        v = v * brightness * gain;
        return v;
    }

    /// <summary>
    /// 色温 → 归一化 RGB 增益（Tanner Helland 近似，以 6500K 为 1 基准归一）。
    /// </summary>
    /// <param name="kelvin">色温 K（1500–12000）。</param>
    /// <returns>三通道增益（6500K 恰为 1,1,1）。</returns>
    private static (double R, double G, double B) KelvinGains(double kelvin)
    {
        double t = Math.Clamp(kelvin, 1500, 12000) / 100.0;
        double r = t <= 66 ? 1 : Math.Clamp(1.292936 * Math.Pow(t - 60, -0.1332047), 0, 1);
        double g = t <= 66
            ? Math.Clamp(0.3900816 * Math.Log(t) - 0.6318414, 0, 1)
            : Math.Clamp(1.129891 * Math.Pow(t - 60, -0.0755148), 0, 1);
        double b = t >= 66 ? 1 : (t <= 19 ? 0 : Math.Clamp(0.5432068 * Math.Log(t - 10) - 1.1962540, 0, 1));

        (double nr, double ng, double nb) = RawKelvin(NeutralKelvin);
        return (r / nr, g / ng, b / nb);
    }

    /// <summary>
    /// Tanner Helland 原始近似（未归一化，供 6500K 基准用）。
    /// </summary>
    /// <param name="kelvin">色温 K。</param>
    /// <returns>原始三通道 0–1 值。</returns>
    private static (double R, double G, double B) RawKelvin(double kelvin)
    {
        double t = kelvin / 100.0;
        double r = t <= 66 ? 1 : Math.Clamp(1.292936 * Math.Pow(t - 60, -0.1332047), 0, 1);
        double g = t <= 66
            ? Math.Clamp(0.3900816 * Math.Log(t) - 0.6318414, 0, 1)
            : Math.Clamp(1.129891 * Math.Pow(t - 60, -0.0755148), 0, 1);
        double b = t >= 66 ? 1 : (t <= 19 ? 0 : Math.Clamp(0.5432068 * Math.Log(t - 10) - 1.1962540, 0, 1));
        return (r, g, b);
    }

    /// <summary>
    /// 曲线抬底（把整条曲线按「抬高下限」线性重映射，用于驱动拒绝时的降级重试）。
    /// </summary>
    /// <param name="ramp">原始曲线。</param>
    /// <param name="floor">下限（0–65535）。</param>
    /// <returns>抬底后的曲线。</returns>
    private static ushort[][] RaiseFloor(ushort[][] ramp, int floor)
    {
        if (floor == 0)
        {
            return ramp;
        }

        ushort[][] result = NewRamp();
        for (int c = 0; c < 3; c++)
        {
            for (int i = 0; i < 256; i++)
            {
                result[c][i] = (ushort)Math.Min(65535, floor + ((65535 - floor) * ramp[c][i] / 65535));
            }
        }
        return result;
    }

    /// <summary>
    /// 新建 3 × 256 空曲线。
    /// </summary>
    /// <returns>空曲线。</returns>
    private static ushort[][] NewRamp() => [new ushort[256], new ushort[256], new ushort[256]];

    /// <summary>
    /// 恒等曲线（线性 0–65535）。
    /// </summary>
    /// <returns>恒等曲线。</returns>
    private static ushort[][] IdentityRamp()
    {
        ushort[][] ramp = NewRamp();
        for (int c = 0; c < 3; c++)
        {
            for (int i = 0; i < 256; i++)
            {
                ramp[c][i] = (ushort)(i * 257);
            }
        }
        return ramp;
    }

    /// <summary>
    /// 交错为 GDI 要求的 3×256 连续 WORD 布局（R 256 项、G 256 项、B 256 项）。
    /// </summary>
    /// <param name="ramp">曲线。</param>
    /// <returns>扁平数组。</returns>
    private static ushort[] Flatten(ushort[][] ramp) => [.. ramp[0], .. ramp[1], .. ramp[2]];

    /* Win32 互操作                                                               */

    /// <summary>
    /// 设曲线（带重试）。
    /// </summary>
    /// <remarks>
    /// 🔴 GDI/DWM 怪癖（对照实验实测，见 .workbuddy/tmp/gamma-probe.ps1）：
    /// <b>一次成功的 SetDeviceGammaRamp 之后，~300ms 内的下一次设置会被拒绝</b>
    /// （内容无关：原曲线/恒等曲线都过，唯独紧跟成功调用后必拒）。
    /// 重试间隔取 100/300/600ms（覆盖 DWM 处理窗口），成功立即返回零延迟。
    /// </remarks>
    /// <param name="dc">显示器 DC。</param>
    /// <param name="ramp">曲线（3×256 扁平）。</param>
    /// <returns>是否设置成功。</returns>
    private static bool TrySetRamp(IntPtr dc, ushort[] ramp)
    {
        for (int attempt = 0; ; attempt++)
        {
            if (SetDeviceGammaRamp(dc, ramp))
            {
                return true;
            }

            if (attempt >= 3)
            {
                return false;
            }

            Thread.Sleep(100 * (1 << attempt));
        }
    }

    /// <summary>
    /// 枚举全部活动显示器的 GDI 设备名。
    /// </summary>
    /// <returns>设备名数组（如 <c>\\.\DISPLAY1</c>）。</returns>
    private static string[] EnumerateMonitors()
    {
        var devices = new List<string>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMonitor, hdc, rect, data) =>
        {
            var info = new MONITORINFOEX();
            info.cbSize = Marshal.SizeOf(info);
            if (GetMonitorInfoW(hMonitor, ref info))
            {
                devices.Add(info.szDevice);
            }
            return true;
        }, IntPtr.Zero);
        return [.. devices];
    }

    /// <summary>
    /// 枚举显示器回调（返回 <c>true</c> 继续）。rect 只是 LPRECT 透传（本服务不关心显示器矩形），
    /// 声明成 <see cref="IntPtr"/> 避免委托参数 ref 匹配问题。
    /// </summary>
    /// <param name="hMonitor">显示器句柄。</param>
    /// <param name="hdc">无关 DC。</param>
    /// <param name="rect">无关矩形（LPRECT 透传）。</param>
    /// <param name="data">无关参数。</param>
    /// <returns>是否继续枚举。</returns>
    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFOEX info);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateDCW(string device, string? driver = null, string? output = null, IntPtr initData = default);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool GetDeviceGammaRamp(IntPtr hdc, ushort[] ramp);

    [DllImport("gdi32.dll")]
    private static extern bool SetDeviceGammaRamp(IntPtr hdc, ushort[] ramp);
}

/// <summary>
/// 应用结果。
/// </summary>
/// <param name="Ok">是否至少应用到一台显示器。</param>
/// <param name="AppliedFloor">最终生效的抬底档（0 表示未降级）。</param>
/// <param name="Error">失败原因（部分显示器失败时也非空）。</param>
public sealed record ScreenApplyResult(bool Ok, int AppliedFloor, string? Error);
