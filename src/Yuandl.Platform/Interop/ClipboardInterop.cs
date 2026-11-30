// 【模块】src/Yuandl.Platform/Interop/ClipboardInterop.cs
// 【前端入口】经宿主桥接 NativeBridge 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Yuandl.Platform.Interop;

/// <summary>
/// 剪贴板相关 Win32 入口与"谁占用了剪贴板"诊断。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么需要这组调用</b>：剪贴板可能被外部进程独占，裸 Win32 与 WPF 都会失败，
/// 换 API 绕不过去；这组调用用于探测可用性并给出归因信息（见 <c>tools/oracle-clipboard</c>）。
/// </para>
/// <list type="bullet">
/// <item>失败发生在外部进程占用剪贴板时 —— <c>GetOpenClipboardWindow()</c> 指向持有者窗口，
///       <c>GetLastError</c> 为 <c>ERROR_ACCESS_DENIED (5)</c>，即 <c>OpenClipboard</c> 被挡下。</item>
/// <item>占用可能是突发的：连续调用前一次失败、下一次可能成功，也可能持续数秒。
///       因此"重试"有效，但<b>不能保证</b>成功。</item>
/// <item>被占用时 <b>WPF 与裸 Win32 一起失败</b> —— 换 API 绕不过去，
///       "WPF 失败就改用 Win32"的兜底只是多一层保险。</item>
/// </list>
/// <para>
/// 兜底写入用 <c>CF_UNICODETEXT</c> 而非 ANSI 文本，避免非 ASCII 内容变成问号。
/// </para>
/// </remarks>
internal static class ClipboardInterop
{
    /// <summary>
    /// <c>CF_TEXT</c>：ANSI 文本格式。
    /// </summary>
    public const uint CF_TEXT = 1;

    /// <summary>
    /// <c>CF_UNICODETEXT</c>：Unicode 文本格式。
    /// </summary>
    public const uint CF_UNICODETEXT = 13;

    /// <summary>
    /// 把文本写入剪贴板（裸 Win32 路径，绕过 WPF/OLE）。
    /// </summary>
    /// <param name="text">要写入的文本（不得为空串）。</param>
    /// <param name="error">失败原因（成功时为空串）。</param>
    /// <returns>是否写入成功。</returns>
    /// <remarks>
    /// 成功时内存所有权交给系统，<b>不能</b>再 <c>FreeHGlobal</c>；失败时由本方法自行释放。
    /// </remarks>
    public static bool TrySetText(string text, out string error)
    {
        error = string.Empty;

        if (!OpenClipboard(IntPtr.Zero))
        {
            error = $"OpenClipboard: {Marshal.GetLastWin32Error()} / holder={DescribeHolder()}";
            return false;
        }

        try
        {
            if (!EmptyClipboard())
            {
                error = $"EmptyClipboard: {Marshal.GetLastWin32Error()}";
                return false;
            }

            IntPtr handle = Marshal.StringToHGlobalUni(text);
            if (SetClipboardData(CF_UNICODETEXT, handle) == IntPtr.Zero)
            {
                error = $"SetClipboardData: {Marshal.GetLastWin32Error()}";
                Marshal.FreeHGlobal(handle);
                return false;
            }

            // 成功：所有权已移交剪贴板，不可再释放
            return true;
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>
    /// 剪贴板当前是否**立刻可打开**（0ms 级探测，用于决定要不要去碰 WPF 接口）。
    /// </summary>
    /// <returns>可打开返回 <c>true</c>。</returns>
    /// <remarks>
    /// 这层探测不是多余：WPF 的 <c>Clipboard.SetText</c> 在"打不开"时内部带一圈 sleep 重试，
    /// 失败路径固定要 ~1 秒；而裸 <c>OpenClipboard</c> 探测是 0ms。
    /// 先用 0ms 的代价判断，能省掉那 1 秒白等。
    /// </remarks>
    public static bool IsAvailable()
    {
        if (!OpenClipboard(IntPtr.Zero))
        {
            return false;
        }

        CloseClipboard();
        return true;
    }

    /// <summary>
    /// 清空剪贴板（裸 Win32 路径）。
    /// </summary>
    /// <param name="error">失败原因（成功时为空串）。</param>
    /// <returns>是否成功。</returns>
    public static bool TryClear(out string error)
    {
        error = string.Empty;

        if (!OpenClipboard(IntPtr.Zero))
        {
            error = $"OpenClipboard: {Marshal.GetLastWin32Error()} / holder={DescribeHolder()}";
            return false;
        }

        try
        {
            if (!EmptyClipboard())
            {
                error = $"EmptyClipboard: {Marshal.GetLastWin32Error()}";
                return false;
            }

            return true;
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>
    /// 读取剪贴板文本（裸 Win32 路径）。
    /// </summary>
    /// <param name="text">读到的文本（失败时为空串）。</param>
    /// <param name="error">失败原因（成功时为空串；剪贴板里没有文本不算失败）。</param>
    /// <returns>是否成功打开了剪贴板并取到数据（"没有文本"返回 <c>true</c> + 空串）。</returns>
    public static bool TryGetText(out string text, out string error)
    {
        text = string.Empty;
        error = string.Empty;

        if (!OpenClipboard(IntPtr.Zero))
        {
            error = $"OpenClipboard: {Marshal.GetLastWin32Error()} / holder={DescribeHolder()}";
            return false;
        }

        try
        {
            IntPtr handle = GetClipboardData(CF_UNICODETEXT);
            if (handle == IntPtr.Zero)
            {
                // 剪贴板里没有 Unicode 文本（可能只有图片/文件等），不是错误
                return true;
            }

            text = Marshal.PtrToStringUni(handle) ?? string.Empty;
            return true;
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>
    /// 描述当前占用剪贴板的窗口所属进程，用于把故障归因写清楚。
    /// </summary>
    /// <returns>剪贴板当前可用时返回空串；否则返回 <c>进程名 (PID=N, "窗口标题")</c>形式的中性技术描述（不含任何界面文案 —— 文案由前端词条渲染）。</returns>
    /// <remarks>
    /// 把占用者结论作为**数据**放进错误参数 —— 否则用户只会看到
    /// 一个 HRESULT，完全无从判断是自己程序坏了还是被别的软件挡了。
    /// 「占用者是本进程自身」这种开发期问题只写诊断日志，不上屏。
    /// </remarks>
    public static string DescribeHolder()
    {
        if (OpenClipboard(IntPtr.Zero))
        {
            CloseClipboard();
            return string.Empty;
        }

        int lastError = Marshal.GetLastWin32Error();
        IntPtr holder = GetOpenClipboardWindow();
        if (holder == IntPtr.Zero)
        {
            // 只有错误码可给：前端词条会把它包进"拿不到持有者窗口"的句子里
            return $"GetLastError={lastError}";
        }

        _ = GetWindowThreadProcessId(holder, out uint pid);
        var title = new StringBuilder(260);
        _ = GetWindowText(holder, title, title.Capacity);

        string name;
        try
        {
            name = Process.GetProcessById((int)pid).ProcessName;
        }
        catch
        {
            // 进程已退出 / 无权限：只留 PID，不编造语言文案
            name = $"PID={pid}";
        }

        if (pid == (uint)Environment.ProcessId)
        {
            AppLog.Info("[剪贴板] 占用者为当前进程自身：有代码 OpenClipboard 后未 CloseClipboard");
        }

        string windowTitle = title.Length > 0 ? $", \"{title}\"" : string.Empty;
        return $"{name} (PID={pid}{windowTitle})";
    }

    // P/Invoke（user32）

    /// <summary>
    /// 打开剪贴板并取得独占权；被其它窗口占用时立即返回 <see langword="false"/>。
    /// </summary>
    /// <param name="hWndNewOwner">关联窗口句柄，传 <see cref="IntPtr.Zero"/> 表示当前任务。</param>
    /// <returns>成功返回 <see langword="true"/>；失败可通过 <c>GetLastError</c> 取原因（常见 <c>5</c> 表示被占用）。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    /// <summary>
    /// 释放剪贴板独占权（成功打开后必须调用）。
    /// </summary>
    /// <returns>成功返回 <see langword="true"/>。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseClipboard();

    /// <summary>
    /// 清空剪贴板中的所有格式（清空后仍需 <c>SetClipboardData</c> 写入新内容）。
    /// </summary>
    /// <returns>成功返回 <see langword="true"/>。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyClipboard();

    /// <summary>
    /// 把一块全局内存句柄挂到指定剪贴板格式上；成功后所有权移交系统。
    /// </summary>
    /// <param name="uFormat">剪贴板格式，如 <c>CF_UNICODETEXT</c>。</param>
    /// <param name="hMem">由 <c>GlobalAlloc</c> / <c>Marshal.StringToHGlobalUni</c> 分配的内存句柄。</param>
    /// <returns>成功返回系统内部句柄；失败返回 <see cref="IntPtr.Zero"/>（此时调用方仍拥有内存）。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

    /// <summary>
    /// 取指定格式的剪贴板数据句柄（只读，不得释放或锁定越界）。
    /// </summary>
    /// <param name="uFormat">剪贴板格式。</param>
    /// <returns>该格式存在时返回数据句柄，否则返回 <see cref="IntPtr.Zero"/>。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetClipboardData(uint uFormat);

    /// <summary>
    /// 返回当前打开剪贴板的窗口句柄；无人打开时返回 <see cref="IntPtr.Zero"/>。
    /// </summary>
    /// <returns>打开剪贴板的窗口句柄；剪贴板未被打开或查询失败时返回 <see cref="IntPtr.Zero"/>（此时须结合 <c>GetLastError</c> 判断原因）。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetOpenClipboardWindow();

    /// <summary>
    /// 读取窗口标题文本。
    /// </summary>
    /// <param name="hWnd">目标窗口句柄。</param>
    /// <param name="lpString">接收缓冲区。</param>
    /// <param name="nMaxCount">缓冲区容量（字符数）。</param>
    /// <returns>实际复制的字符数（不含结尾空字符）；失败返回 <c>0</c>。</returns>
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    /// <summary>
    /// 由窗口句柄取所属进程 ID 与创建该窗口的线程 ID。
    /// </summary>
    /// <param name="hWnd">目标窗口句柄。</param>
    /// <param name="lpdwProcessId">输出：所属进程 ID。</param>
    /// <returns>创建该窗口的线程 ID；句柄无效时返回 <c>0</c>。</returns>
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
}
