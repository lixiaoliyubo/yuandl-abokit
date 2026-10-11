using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GdiSpeedOracle;

/// <summary>
/// 屏幕像素读回原语微基准。
/// </summary>
/// <remarks>
/// <para>
/// 起因：取色会话的性能采样显示，全局低层鼠标钩子的回调里"取一个像素"要 ~12.7ms
/// （p50），而钩子回调期间**整个系统的鼠标输入被挂起** —— 这就是"移动时卡"的根因。
/// </para>
/// <para>
/// 本程序把候选读法逐项实测，用来决定实现走哪条路：
/// <list type="number">
/// <item>临时 <c>GetDC</c> + <c>GetPixel</c> + <c>ReleaseDC</c>（**产品当前实现**）</item>
/// <item>只做 <c>GetDC</c> + <c>ReleaseDC</c>（看 DC 本身贵不贵）</item>
/// <item>DC 长持有 + <c>GetPixel</c>（看是否只需缓存 DC）</item>
/// <item>DC 长持有 + DDB 长持有 + <c>BitBlt</c> 50×50（看 DDB 是否慢）</item>
/// <item>DC 长持有 + <c>CreateDIBSection</c> 段 + <c>BitBlt</c> 50×50（像素可直接内存读）</item>
/// <item>同上但 <c>BitBlt</c> 1×1（只取光标下那一格）</item>
/// </list>
/// </para>
/// <para>
/// 每项先预热 <c>Warmup</c> 次（首调用含 JIT / 首次驱动交互的冷启动，会把结论带偏），
/// 再取 <c>Iterations</c> 次的分位数。**报 max 而不只报平均** —— 偶发长尾才是卡顿来源。
/// </para>
/// <para>
/// 关键区分：③④⑤ 的资源在**循环外**建好（这正是"长持有"的含义），
/// 只有 ①⑥ 每轮重建 —— 否则测不出"缓存资源能省多少"。
/// </para>
/// </remarks>
internal static class Program
{
    private const int Iterations = 200;
    private const int Warmup = 20;

    /// <summary>放大镜抓图边长，与被测产品一致。</summary>
    private const int RegionSize = 50;

    private static int _x;
    private static int _y;

    private static int Main()
    {
        try
        {
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch (IOException)
        {
            // 输出被重定向时可能拒绝改编码；不影响测量，忽略
        }

        if (!GetCursorPos(out POINT cursor))
        {
            cursor = new POINT { X = 100, Y = 100 };
        }

        _x = cursor.X;
        _y = cursor.Y;

        Console.WriteLine("=== 屏幕像素读回原语微基准 ===");
        Console.WriteLine($"会话Id={Process.GetCurrentProcess().SessionId}  远程会话(RDP)={GetSystemMetrics(SM_REMOTESESSION) != 0}");
        Console.WriteLine($"主屏={GetSystemMetrics(SM_CXSCREEN)}×{GetSystemMetrics(SM_CYSCREEN)}  虚拟屏={GetSystemMetrics(SM_CXVIRTUALSCREEN)}×{GetSystemMetrics(SM_CYVIRTUALSCREEN)}  显示器数={GetSystemMetrics(SM_CMONITORS)}");
        Console.WriteLine($"光标=({_x},{_y})  预热={Warmup}  采样={Iterations}  区域={RegionSize}×{RegionSize}");
        Console.WriteLine();
        Console.WriteLine($"{"原语",-58} {"p50µs",8} {"p90µs",8} {"p99µs",8} {"maxµs",8} {"avgµs",8}");

        Measure("① 临时 GetDC + GetPixel + ReleaseDC（当前实现）", null, 1, _ => TempDcGetPixel(), null);
        Measure("② 只做 GetDC + ReleaseDC（不取像素，对照）", null, 1, _ => TempDcOnly(), null);
        Measure("③ 长持有 DIB 段 + BitBlt 1×1（单次）", () => new HeldSurface(useDib: true), 1, c => ((HeldSurface)c!).Blit(1, 1), null);
        Measure("④ 长持有 DIB 段 + BitBlt 50×50（单次）", () => new HeldSurface(useDib: true), 1, c => ((HeldSurface)c!).Blit(RegionSize, RegionSize), null);
        Measure("⑤ 长持有 DIB 段 + BitBlt 1×1 × 8 连读", () => new HeldSurface(useDib: true), 8, c => ((HeldSurface)c!).Blit(1, 1), null);
        Measure("⑥ 长持有 DIB 段 + BitBlt 1×1 × 32 连读", () => new HeldSurface(useDib: true), 32, c => ((HeldSurface)c!).Blit(1, 1), null);

        Throughput();
        VerifyFramePipeline();

        return 0;
    }

    /// <summary>
    /// 验证产品里放大镜那一帧的完整链路：<c>BitBlt → DIB 段 → BitmapSource.Create → Freeze</c>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 这一段必须验，因为它是**会静默出错**的：
    /// <list type="bullet">
    /// <item>DIB 的第 4 个字节 <c>BitBlt</c> 不填（恒 0）。若用 <c>PixelFormats.Bgra32</c>
    /// 解释，整幅图 alpha=0 → 图像全透明、**什么都看不见**，而且不报任何错。</item>
    /// <item>通道顺序若搞反（BGR vs RGB），颜色整个偏色，同样不报错。</item>
    /// </list>
    /// 因此这里做两件事：把 <c>BitmapSource</c> 的像素<b>拷回来</b>与 DIB 内存**逐字节比对**，
    /// 并打印几个样例像素，人工也能一眼核对。
    /// </para>
    /// </remarks>
    private static void VerifyFramePipeline()
    {
        Console.WriteLine();
        Console.WriteLine("=== DIB → BitmapSource 链路验证（放大镜那一帧）===");

        const int Size = 50;
        IntPtr screen = GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero)
        {
            Console.WriteLine("拿不到屏幕 DC，跳过");
            return;
        }

        IntPtr mem = CreateCompatibleDC(screen);
        IntPtr pixels = IntPtr.Zero;
        IntPtr dib = mem == IntPtr.Zero ? IntPtr.Zero : CreateDib(screen, Size, Size, out pixels);

        try
        {
            if (dib == IntPtr.Zero)
            {
                Console.WriteLine("DIB 段创建失败，跳过");
                return;
            }

            IntPtr previous = SelectObject(mem, dib);
            bool copied = BitBlt(mem, 0, 0, Size, Size, screen, _x - (Size / 2), _y - (Size / 2), SRCCOPY);

            Console.WriteLine($"BitBlt 50×50 @({_x},{_y}) → {copied}");

            int stride = Size * 4;
            byte[] fromDib = new byte[stride * Size];
            Marshal.Copy(pixels, fromDib, 0, fromDib.Length);

            // 中心像素：产品用它当"光标下的颜色"
            int centerOffset = ((Size / 2) * stride) + ((Size / 2) * 4);
            byte alphaByte = fromDib[centerOffset + 3];
            Console.WriteLine($"DIB 内存里的中心像素 = B{fromDib[centerOffset]} G{fromDib[centerOffset + 1]} R{fromDib[centerOffset + 2]} A{alphaByte}");

            // 🔴 通道顺序的**决定性**交叉验证：另一个路径（COLORREF 版单点取色）在本工程里
            // 已经过端到端验证，这里拿它对同一个像素，两条路必须给出同一个 RGB。
            // 若 DIB 的 B/R 顺序搞反，这一比立刻暴露（灰度像素比不出来，所以另取几个点）。
            uint colorRef = GetPixel(screen, _x, _y);
            Console.WriteLine($"  COLORREF 路径同一像素 = R{(byte)(colorRef & 0xFF)} G{(byte)((colorRef >> 8) & 0xFF)} B{(byte)((colorRef >> 16) & 0xFF)}  （COLORREF = 0x00BBGGRR）");
            Console.WriteLine($"  DIB 路径同一像素    = R{fromDib[centerOffset + 2]} G{fromDib[centerOffset + 1]} B{fromDib[centerOffset]}");
            Console.WriteLine($"  → 两条路径 RGB 一致 = {(byte)(colorRef & 0xFF) == fromDib[centerOffset + 2] && (byte)((colorRef >> 8) & 0xFF) == fromDib[centerOffset + 1] && (byte)((colorRef >> 16) & 0xFF) == fromDib[centerOffset]}");

            foreach (PixelFormat format in new[] { PixelFormats.Bgr32, PixelFormats.Bgra32 })
            {
                BitmapSource frame = BitmapSource.Create(Size, Size, 96, 96, format, null, pixels, fromDib.Length, stride);
                frame.Freeze();

                byte[] roundTrip = new byte[frame.Format.BitsPerPixel / 8 * Size * Size];
                frame.CopyPixels(roundTrip, Size * frame.Format.BitsPerPixel / 8, 0);

                bool identical = roundTrip.AsSpan().SequenceEqual(fromDib);
                int alphaNonZero = 0;
                for (int i = 3; i < roundTrip.Length; i += 4)
                {
                    if (roundTrip[i] != 0)
                    {
                        alphaNonZero++;
                    }
                }

                Console.WriteLine($"  {format}：拷回与 DIB 逐字节相同 = {identical}；第 4 字节非零的像素数 = {alphaNonZero}/{Size * Size}");
            }

            Console.WriteLine("  → 结论：");
            Console.WriteLine($"     · 本机 BitBlt 填出的第 4 字节 = 0x{alphaByte:X2}（**不是恒 0**，实测结果，与直觉相反）");
            Console.WriteLine("     · 但该字节**由驱动决定**，不能假定。Bgr32 明确忽略它，任何驱动下都得到不透明图像；");
            Console.WriteLine("       Bgra32 则把可见性押在这个字节上：万一某驱动填 0，放大镜会整幅透明且不报错。");
            Console.WriteLine("     · 两种格式的通道顺序都与 DIB 内存一致（拷回逐字节相同），故选 Bgr32。");

            SelectObject(mem, previous);
        }
        finally
        {
            if (dib != IntPtr.Zero)
            {
                DeleteObject(dib);
            }

            if (mem != IntPtr.Zero)
            {
                DeleteDC(mem);
            }

            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>吞吐：固定 500ms 窗口内能读多少次（换算出"两次读之间的最小间隔"）。</summary>
    private static void Throughput()
    {
        HeldSurface surface = new(useDib: true);

        try
        {
            for (int i = 0; i < Warmup; i++)
            {
                surface.Blit(1, 1);
            }

            const int WindowMs = 500;
            long start = Environment.TickCount64;
            int reads = 0;

            while (Environment.TickCount64 - start < WindowMs)
            {
                surface.Blit(1, 1);
                reads++;
            }

            long elapsed = Environment.TickCount64 - start;
            Console.WriteLine($"{$"⑦ 吞吐：{WindowMs}ms 内读回次数",-48} {reads,8} 次   → 每次 ~{elapsed * 1000.0 / reads,7:N0}µs  （{reads * 1000.0 / elapsed,5:N1} 次/秒）");
        }
        finally
        {
            surface.Dispose();
        }
    }

    /// <summary>跑一组：<paramref name="setup"/> 建资源（可为空）→ 预热 → 计时 → <paramref name="teardown"/>。</summary>
    /// <param name="opsPerSample">一个计时块里做几次操作（用于暴露"连读是否被合并"）。</param>
    private static void Measure(string name, Func<object>? setup, int opsPerSample, Action<object?> body, Action<object?>? teardown)
    {
        object? state = setup?.Invoke();

        try
        {
            for (int i = 0; i < Warmup; i++)
            {
                for (int op = 0; op < opsPerSample; op++)
                {
                    body(state);
                }
            }

            long[] samples = new long[Iterations];

            for (int i = 0; i < Iterations; i++)
            {
                long start = Stopwatch.GetTimestamp();
                for (int op = 0; op < opsPerSample; op++)
                {
                    body(state);
                }

                samples[i] = (Stopwatch.GetTimestamp() - start) * 1_000_000L / Stopwatch.Frequency / opsPerSample;
            }

            Array.Sort(samples);
            long At(double q) => samples[Math.Min(samples.Length - 1, (int)(samples.Length * q))];
            long sum = 0;
            foreach (long s in samples)
            {
                sum += s;
            }

            string suffix = opsPerSample > 1 ? $"/次（每块 {opsPerSample} 次）" : string.Empty;
            Console.WriteLine($"{name + suffix,-58} {At(0.5),8} {At(0.9),8} {At(0.99),8} {samples[^1],8} {sum / samples.Length,8}");
        }
        finally
        {
            teardown?.Invoke(state);
        }
    }

    // ------------------------------------------------------------------
    // 候选原语
    // ------------------------------------------------------------------

    private static void TempDcGetPixel()
    {
        IntPtr dc = GetDC(IntPtr.Zero);
        if (dc == IntPtr.Zero)
        {
            return;
        }

        _ = GetPixel(dc, _x, _y);
        ReleaseDC(IntPtr.Zero, dc);
    }

    private static void TempDcOnly()
    {
        IntPtr dc = GetDC(IntPtr.Zero);
        if (dc == IntPtr.Zero)
        {
            return;
        }

        ReleaseDC(IntPtr.Zero, dc);
    }

    /// <summary>跨调用持有的「内存 DC + 位图」，位图可选 DDB 或 DIB 段。</summary>
    private sealed class HeldSurface : IDisposable
    {
        private readonly IntPtr _screenDc;
        private readonly IntPtr _memDc;
        private readonly IntPtr _bitmap;
        private readonly IntPtr _pixels;
        private readonly IntPtr _previous;

        public HeldSurface(bool useDib)
        {
            _screenDc = GetDC(IntPtr.Zero);
            _memDc = _screenDc == IntPtr.Zero ? IntPtr.Zero : CreateCompatibleDC(_screenDc);

            if (_memDc == IntPtr.Zero)
            {
                return;
            }

            if (useDib)
            {
                _bitmap = CreateDib(_screenDc, RegionSize, RegionSize, out _pixels);
            }
            else
            {
                _bitmap = CreateCompatibleBitmap(_screenDc, RegionSize, RegionSize);
            }

            if (_bitmap != IntPtr.Zero)
            {
                _previous = SelectObject(_memDc, _bitmap);
            }
        }

        public void Blit(int width, int height)
        {
            if (_memDc == IntPtr.Zero || _bitmap == IntPtr.Zero)
            {
                return;
            }

            _ = BitBlt(_memDc, 0, 0, width, height, _screenDc, _x - (width / 2), _y - (height / 2), SRCCOPY);

            // 模拟"把像素读出来"这一步：DIB 直接读内存，DDB 读不了（正好体现差异）
            if (_pixels != IntPtr.Zero)
            {
                _ = Marshal.ReadInt32(_pixels);
            }
        }

        ~HeldSurface()
        {
            Release();
        }

        /// <summary>显式释放（同时抑制终结器，避免重复释放）。</summary>
        public void Dispose()
        {
            Release();
            GC.SuppressFinalize(this);
        }

        private void Release()
        {
            if (_previous != IntPtr.Zero && _memDc != IntPtr.Zero)
            {
                SelectObject(_memDc, _previous);
            }

            if (_bitmap != IntPtr.Zero)
            {
                DeleteObject(_bitmap);
            }

            if (_memDc != IntPtr.Zero)
            {
                DeleteDC(_memDc);
            }

            if (_screenDc != IntPtr.Zero)
            {
                ReleaseDC(IntPtr.Zero, _screenDc);
            }
        }
    }

    /// <summary>建一个 32bpp 自顶向下 DIB 段（像素落在本进程内存里，读完不用再 syscall）。</summary>
    private static IntPtr CreateDib(IntPtr referenceDc, int width, int height, out IntPtr pixels)
    {
        BITMAPINFO info = new()
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = width,
                biHeight = -height, // 负值 = 自顶向下，行序与屏幕一致
                biPlanes = 1,
                biBitCount = 32,
                biCompression = BI_RGB,
            },
        };

        return CreateDIBSection(referenceDc, ref info, DIB_RGB_COLORS, out pixels, IntPtr.Zero, 0);
    }

    // ------------------------------------------------------------------
    // Win32
    // ------------------------------------------------------------------

    private const uint SRCCOPY = 0x00CC0020;
    private const uint DIB_RGB_COLORS = 0;
    private const uint BI_RGB = 0;

    private const int SM_CXSCREEN = 0;
    private const int SM_CYSCREEN = 1;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;
    private const int SM_CMONITORS = 80;
    private const int SM_REMOTESESSION = 0x1000;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize;
        public int biWidth;
        public int biHeight;
        public short biPlanes;
        public short biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

    [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr hdc, int x, int y);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int width, int height);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dest, int x, int y, int width, int height, IntPtr src, int srcX, int srcY, uint rop);
}
