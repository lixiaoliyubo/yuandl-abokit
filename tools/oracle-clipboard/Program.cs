using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace ClipboardOracle;

/// <summary>
/// 剪贴板写入语义实验台。
/// </summary>
/// <remarks>
/// 用于回答一个具体问题：WPF 写剪贴板抛 <c>CLIPBRD_E_CANT_OPEN (0x800401D0)</c> 时，
/// 内容到底有没有进系统剪贴板？以及"多重重试"是否有意义。
/// <para>
/// 结论见 README.md（本机根因是第三方远控软件 AweSun 长期持有剪贴板）。
/// </para>
/// </remarks>
internal static class Program
{
    private const uint CF_TEXT = 1;
    private const uint CF_UNICODETEXT = 13;

    [STAThread]
    private static void Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        // 子进程模式：只读剪贴板并打印（用于跨进程验证"是否真的写进了系统剪贴板"）
        if (args.Length > 0 && args[0] == "--read")
        {
            string via32 = ReadViaWin32Unicode();
            string viaWpf = TryRead(() => Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty);
            Console.WriteLine($"READ-WIN32:{via32}");
            Console.WriteLine($"READ-WPF:{viaWpf}");
            Console.WriteLine($"READ-HOLDER:{DescribeHolder()}");
            return;
        }

        // 子进程模式：故意持有剪贴板 N 毫秒（用于制造**可控争用**，量被困住的写入耗时）
        if (args.Length > 0 && args[0] == "--hold")
        {
            int holdMs = args.Length > 1 && int.TryParse(args[1], out int h) ? h : 3000;
            if (!OpenClipboard(IntPtr.Zero))
            {
                Console.WriteLine($"HOLD:无法打开剪贴板 GetLastError={GetLastError()}");
                return;
            }
            try
            {
                Console.WriteLine($"HOLD:已持有 {holdMs}ms");
                Console.Out.Flush();
                Thread.Sleep(holdMs);
            }
            finally
            {
                CloseClipboard();
            }
            return;
        }

        int rounds = args.Length > 0 && int.TryParse(args[0], out int r) && r > 0 ? r : 3;

        Console.WriteLine("=== 剪贴板写入语义实验台 ===");
        Console.WriteLine($"线程套间 = {Thread.CurrentThread.GetApartmentState()}  进程PID = {Environment.ProcessId}");

        SampleAvailability();
        MeasureUnderContention();

        for (int i = 1; i <= rounds; i++)
        {
            Console.WriteLine($"---------- 第 {i}/{rounds} 轮 ----------");
            RunCase("A. Clipboard.SetText          ", $"A-{i}-{Guid.NewGuid():N}", Clipboard.SetText);
            RunCase("B. SetDataObject(x)      (copy:false)", $"B-{i}-{Guid.NewGuid():N}", t => Clipboard.SetDataObject(t));
            RunCase("C. SetDataObject(x,true) (copy:true) ", $"C-{i}-{Guid.NewGuid():N}", t => Clipboard.SetDataObject(t, true));
            RunCase("D. 裸 Win32 Empty+SetClipboardData  ", $"D-{i}-{Guid.NewGuid():N}", WriteViaWin32);

            // E. 持久重试：一直等到能打开剪贴板为止（上限 5s），看"等"是否有用
            string value = $"E-{i}-{Guid.NewGuid():N}";
            var sw = Stopwatch.StartNew();
            int attempts = 0;
            string? lastError = null;
            string? firstFailureHolder = null;
            while (sw.ElapsedMilliseconds < 5000)
            {
                attempts++;
                try
                {
                    WriteViaWin32(value);
                    lastError = null;
                    break;
                }
                catch (Exception ex)
                {
                    lastError = ex.Message;
                    firstFailureHolder ??= DescribeHolder();
                    Thread.Sleep(20);
                }
            }
            Console.WriteLine($"E. 裸 Win32 持久重试(上限5s) | 写入值={Short(value)}");
            Console.WriteLine($"   耗时={sw.ElapsedMilliseconds}ms 尝试={attempts} 次");
            Console.WriteLine($"   首次失败时持有者: {firstFailureHolder ?? "-"}");
            Console.WriteLine($"   结果: {(lastError is null ? $"✅ 成功写入（说明『等一等』有效，只需约 {sw.ElapsedMilliseconds}ms）" : $"❌ 5s 内始终失败：{lastError}")}");

            Console.WriteLine($"F. 跨进程读回（子进程 --read，验证是否真进了系统剪贴板）");
            Console.WriteLine($"   {CrossProcessRead()}");
            Console.WriteLine();
        }

        ReportHolder();
    }

    // ------------------------------------------------------------------
    // 剪贴板可用性采样：量化 AweSun 的占用规律
    // ------------------------------------------------------------------

    private static void SampleAvailability()
    {
        const int samples = 200;
        const int intervalMs = 20;

        int available = 0;
        int longestBlockedRun = 0;
        int currentBlockedRun = 0;
        var timeline = new StringBuilder();

        for (int i = 0; i < samples; i++)
        {
            bool ok = OpenClipboard(IntPtr.Zero);
            if (ok)
            {
                available++;
                CloseClipboard();
                currentBlockedRun = 0;
                timeline.Append('.');
            }
            else
            {
                currentBlockedRun++;
                longestBlockedRun = Math.Max(longestBlockedRun, currentBlockedRun);
                timeline.Append('X');
            }
            Thread.Sleep(intervalMs);
        }

        Console.WriteLine();
        Console.WriteLine($"=== 剪贴板可用性采样（每 {intervalMs}ms 一次 × {samples} 次 ≈ {samples * intervalMs / 1000}s）===");
        Console.WriteLine($"  可用 {available}/{samples} ({available * 100.0 / samples:F1}%)，最长连续不可用 {longestBlockedRun} 次 ≈ {longestBlockedRun * intervalMs}ms");
        Console.WriteLine($"  时间线(. = 可打开, X = 打不开)：");
        for (int i = 0; i < timeline.Length; i += 100)
        {
            Console.WriteLine($"    {timeline.ToString(i, Math.Min(100, timeline.Length - i))}");
        }
        Console.WriteLine();
    }

    // ------------------------------------------------------------------
    // 可控争用：自己持有剪贴板，量"被困住的写入"到底多慢
    // ------------------------------------------------------------------

    /// <summary>
    /// 用子进程故意持有剪贴板，然后分别计时 WPF 写入与裸 Win32 写入。
    /// </summary>
    /// <remarks>
    /// 本机现实中的占用来自第三方软件（AweSun），出没随机、无法复现 —— 靠它测量等于靠运气。
    /// 这里改成自己制造占用：结果可复现，且能直接回答"桥接里那 30 次重试会不会把一次复制
    /// 拖成几十秒"。
    /// </remarks>
    private static void MeasureUnderContention()
    {
        const int holdMs = 4000;
        Console.WriteLine($"=== 可控争用测量（子进程持有剪贴板 {holdMs}ms）===");

        using var holder = Process.Start(new ProcessStartInfo
        {
            FileName = Environment.ProcessPath!,
            Arguments = $"--hold {holdMs}",
            RedirectStandardOutput = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
        })!;

        string holdLine = holder.StandardOutput.ReadLine() ?? "<无输出>";
        Console.WriteLine($"  持有者: {holdLine}");
        Thread.Sleep(150); // 留出窗口

        var swWpf = Stopwatch.StartNew();
        string? wpfError = null;
        try
        {
            Clipboard.SetText("contention-wpf");
        }
        catch (Exception ex)
        {
            wpfError = $"0x{(uint)ex.HResult:X8} {ex.Message}";
        }
        swWpf.Stop();

        var sw32 = Stopwatch.StartNew();
        string? win32Error = null;
        try
        {
            WriteViaWin32("contention-win32");
        }
        catch (Exception ex)
        {
            win32Error = ex.Message;
        }
        sw32.Stop();

        Console.WriteLine($"  WPF Clipboard.SetText  : {swWpf.ElapsedMilliseconds}ms  {(wpfError is null ? "成功" : "失败 " + wpfError)}");
        Console.WriteLine($"  裸 Win32 SetClipboardData: {sw32.ElapsedMilliseconds}ms  {(win32Error is null ? "成功" : "失败 " + win32Error)}");

        holder.WaitForExit(holdMs + 3000);

        var swAfter = Stopwatch.StartNew();
        try
        {
            Clipboard.SetText("contention-after");
            swAfter.Stop();
            Console.WriteLine($"  释放后 WPF 写入        : {swAfter.ElapsedMilliseconds}ms 成功");
        }
        catch (Exception ex)
        {
            swAfter.Stop();
            Console.WriteLine($"  释放后 WPF 写入        : {swAfter.ElapsedMilliseconds}ms 失败 {ex.Message}");
        }
        Console.WriteLine();
    }

    // ------------------------------------------------------------------
    // 写入用例
    // ------------------------------------------------------------------

    private static void RunCase(string label, string value, Action<string> write)
    {
        string? error = null;
        var sw = Stopwatch.StartNew();
        try
        {
            write(value);
        }
        catch (Exception ex)
        {
            error = Describe(ex);
        }
        sw.Stop();

        string wpfRead = TryRead(() => Clipboard.ContainsText() ? Clipboard.GetText() : "<无文本>");
        string win32Read = TryRead(() => ReadViaWin32Unicode() is { Length: > 0 } s ? s : "<无文本>");

        Console.WriteLine($"{label} | 写入值={Short(value)}");
        Console.WriteLine($"   耗时={sw.ElapsedMilliseconds}ms");
        Console.WriteLine($"   异常: {error ?? "无"}");
        if (error is not null)
        {
            // 🔴 失败瞬间的持有者：这是分辨"外部进程占用" vs "WPF 自己泄漏未 CloseClipboard" 的唯一手段
            Console.WriteLine($"   失败瞬间持有者: {DescribeHolder()}");
        }
        Console.WriteLine($"   本进程读回 WPF={Short(wpfRead)}  Win32={Short(win32Read)}");
        Console.WriteLine($"   → 结论: {(error is null ? "正常写入" : "🔴 报错（内容是否落盘见 F 行）")}");
    }

    /// <summary>描述当前剪贴板持有者（若打不开）。</summary>
    private static string DescribeHolder()
    {
        if (OpenClipboard(IntPtr.Zero))
        {
            CloseClipboard();
            return "无（当前可打开）";
        }

        uint lastError = GetLastError();
        IntPtr hwndHolder = GetOpenClipboardWindow();
        if (hwndHolder == IntPtr.Zero)
        {
            return $"打不开 GetLastError={lastError}，但 GetOpenClipboardWindow 返回 0（原因不是『被占用』）";
        }

        _ = GetWindowThreadProcessId(hwndHolder, out uint pid);
        var sb = new StringBuilder(501);
        _ = GetWindowText(hwndHolder, sb, 500);
        string name;
        try
        {
            name = Process.GetProcessById((int)pid).ProcessName;
        }
        catch
        {
            name = "<取不到>";
        }

        string self = pid == Environment.ProcessId ? "  ⚠️ 是**本进程自己**（说明有代码 OpenClipboard 后没 CloseClipboard）" : string.Empty;
        return $"hwnd={hwndHolder} pid={pid} 进程={name} 标题=\"{sb}\"{self}";
    }

    /// <summary>用子进程（独立 OLE/剪贴板状态）读回，判断内容是否真的进了系统剪贴板。</summary>
    private static string CrossProcessRead()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = Environment.ProcessPath!,
                Arguments = "--read",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                StandardOutputEncoding = Encoding.UTF8,
            };
            using var p = Process.Start(psi)!;
            string output = p.StandardOutput.ReadToEnd().Trim();
            p.WaitForExit(5000);
            return output.Replace("\n", " | ");
        }
        catch (Exception ex)
        {
            return $"<子进程失败 {ex.Message}>";
        }
    }

    private static void ReportHolder()
    {
        Console.WriteLine("=== 全部用例结束后，剪贴板持有者 ===");
        Console.WriteLine($"  {DescribeHolder()}");
        Console.WriteLine($"  （对照：写入前的可用性采样见上方时间线）");
    }

    private static string Describe(Exception ex)
    {
        string frames = ex.StackTrace?.Split('\n').FirstOrDefault(f => f.Contains("System.Windows"))?.Trim()
            ?? ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim()
            ?? "-";
        return $"{ex.GetType().FullName} HResult=0x{(uint)ex.HResult:X8} Message=\"{ex.Message}\" 首帧={frames}";
    }

    private static string TryRead(Func<string> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex)
        {
            return $"<读失败 {ex.GetType().Name} 0x{(uint)ex.HResult:X8}>";
        }
    }

    private static string Short(string s) => s.Length <= 46 ? s : s[..46] + "…";

    // ------------------------------------------------------------------
    // 裸 Win32（旧 ClipboardHelper.SetClipBoardText 的兜底思路）
    // ------------------------------------------------------------------

    private static void WriteViaWin32(string text)
    {
        if (!OpenClipboard(IntPtr.Zero))
        {
            throw new InvalidOperationException($"OpenClipboard 失败 GetLastError={GetLastError()}");
        }
        try
        {
            if (!EmptyClipboard())
            {
                throw new InvalidOperationException($"EmptyClipboard 失败 GetLastError={GetLastError()}");
            }
            IntPtr hGlobal = Marshal.StringToHGlobalUni(text);
            if (SetClipboardData(CF_UNICODETEXT, hGlobal) == IntPtr.Zero)
            {
                Marshal.FreeHGlobal(hGlobal);
                throw new InvalidOperationException($"SetClipboardData 失败 GetLastError={GetLastError()}");
            }
            // 成功时所有权已移交系统，不可 FreeHGlobal
        }
        finally
        {
            CloseClipboard();
        }
    }

    private static string ReadViaWin32Unicode()
    {
        if (!OpenClipboard(IntPtr.Zero))
        {
            return string.Empty;
        }
        try
        {
            IntPtr h = GetClipboardData(CF_UNICODETEXT);
            return h == IntPtr.Zero ? string.Empty : Marshal.PtrToStringUni(h) ?? string.Empty;
        }
        finally
        {
            CloseClipboard();
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetOpenClipboardWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("kernel32.dll")]
    private static extern uint GetLastError();
}
