using System.Runtime.InteropServices;
using System.Text;

namespace Yuandl.Platform.Interop;

/// <summary>
/// 本工程用到的 Win32 入口（集中放置，便于审计）。
/// </summary>
/// <remarks>
/// 只收录**实际用到**的函数 —— 不做"大而全"的 Win32 封装。
/// 每一个 P/Invoke 都是一处需要人工核对的签名（类型宽度、字符集、返回值语义、
/// 谁负责释放句柄），摊开来比散落在各处的零散声明更容易审。
/// </remarks>
internal static class NativeMethods
{
    /// <summary>
    /// <c>WH_KEYBOARD_LL</c> —— 低层键盘钩子 id。
    /// </summary>
    internal const int WhKeyboardLl = 13;

    /// <summary>
    /// <c>WH_MOUSE_LL</c> —— 低层鼠标钩子 id。
    /// </summary>
    internal const int WhMouseLl = 14;

    /// <summary>
    /// <c>SM_CXSCREEN</c> / <c>SM_CYSCREEN</c> —— 主显示器宽高（回放坐标归一化用）。
    /// </summary>
    internal const int SmCxScreen = 0;
    internal const int SmCyScreen = 1;

    // ------------------------------------------------------------------
    // 前台拖窗（前端标题栏的拖拽：WM_NCLBUTTONDOWN + HTCAPTION）
    // ------------------------------------------------------------------

    /// <summary>
    /// <c>WM_NCLBUTTONDOWN</c> —— 在非客户区按下左键（系统据此进入拖窗模态循环）。
    /// </summary>
    internal const int WmNcLButtonDown = 0x00A1;

    /// <summary>
    /// <c>HTCAPTION</c> —— 命中测试结果：标题栏区域。
    /// </summary>
    internal const int HtCaption = 2;

    /// <summary>
    /// 释放鼠标捕获（发 WM_NCLBUTTONDOWN 前必须先释放，否则拖窗不会启动）。
    /// </summary>
    /// <returns>释放成功返回 <see langword="true"/>。</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ReleaseCapture();

    /// <summary>
    /// <c>VK_LBUTTON</c> —— 鼠标左键虚拟键码（边缘缩放的"带内按下"检测用）。
    /// </summary>
    internal const int VkLButton = 0x01;

    /// <summary>
    /// <c>IDC_ARROW</c> —— 默认箭头光标的资源常量。
    /// </summary>
    internal const int IdcArrow = 32512;

    /// <summary>
    /// 查询物理按键当前状态（最高位为 1 表示按下；返回值 <see langword="short"/> 转换后 &lt; 0 即按下）。
    /// </summary>
    /// <remarks>
    /// 用途：边缘缩放控制器在轮询里检测"光标在边缘带内且左键刚按下"，
    /// 以复用 <see cref="WmNcLButtonDown"/> 进入系统缩放模态循环。
    /// </remarks>
    /// <param name="vKey">虚拟键码。</param>
    /// <returns>短整数，最高位 = 按下，最低位 = 自上次调用以来按过。</returns>
    [DllImport("user32.dll")]
    public static extern short GetAsyncKeyState(int vKey);

    /// <summary>
    /// 加载标准系统光标（<paramref name="cursorId"/> 传 <c>IDC_*</c> 资源常量，句柄无需销毁）。
    /// </summary>
    /// <param name="hInstance">传 <see cref="IntPtr.Zero"/> 表示加载系统标准光标。</param>
    /// <param name="cursorId"><c>IDC_*</c> 资源常量。</param>
    /// <returns>光标句柄；失败返回 <see cref="IntPtr.Zero"/>。</returns>
    [DllImport("user32.dll", EntryPoint = "LoadCursorW")]
    public static extern IntPtr LoadCursor(IntPtr hInstance, int cursorId);

    /// <summary>
    /// 设置当前线程的光标形状（与全局热键/子窗口设置光标相互覆盖，后设者生效）。
    /// </summary>
    /// <param name="hCursor">光标句柄（一般来自 <see cref="LoadCursor"/>）。</param>
    /// <returns>上一个光标句柄。</returns>
    [DllImport("user32.dll")]
    public static extern IntPtr SetCursor(IntPtr hCursor);

    // ------------------------------------------------------------------
    // 全局热键（GlobalHotkeyService）
    // ------------------------------------------------------------------

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    // ------------------------------------------------------------------
    // 托盘图标（TrayIcon）
    // ------------------------------------------------------------------

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool Shell_NotifyIcon(int dwMessage, ref NOTIFYICONDATA lpData);

    /// <summary>
    /// 从可执行文件提取图标。返回提取到的图标数，句柄由调用方负责 <see cref="DestroyIcon"/>。
    /// </summary>
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern uint ExtractIconEx(
        string lpszFile,
        int nIconIndex,
        out IntPtr phiconLarge,
        out IntPtr phiconSmall,
        uint nIcons);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyIcon(IntPtr hIcon);

    // ------------------------------------------------------------------
    // 图标提取（进程管理 / 软件管理 / 启动项的图标列）
    // ------------------------------------------------------------------

    /// <summary>
    /// 取文件关联图标（<c>SHGFI_ICON</c>）。返回值为 0 表示失败，否则 <c>psfi.hIcon</c>
    /// 是待释放的图标句柄（调用方负责 <see cref="DestroyIcon"/>）。
    /// </summary>
    /// <remarks>
    /// 这条是<b>最后一级兜底</b>：<c>Icon.ExtractAssociatedIcon</c> 与 <see cref="ExtractIconEx"/>
    /// 只懂"文件里有嵌入图标"的情况，而 SHGetFileInfo 走的是 shell 的关联解析，
    /// 对 <c>.lnk</c>、目录、无扩展名文件同样有效。
    /// </remarks>
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SHGetFileInfo(
        string pszPath,
        uint dwFileAttributes,
        ref SHFILEINFO psfi,
        uint cbFileInfo,
        uint uFlags);

    /// <summary>
    /// <c>SHGetFileInfo</c> 的出参结构（字段顺序不可改）。
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    /// <summary>
    /// 让 <c>psfi.hIcon</c> 返回大图标（16px 会糊，此处只要 32px 档）。
    /// </summary>
    public const uint SHGFI_ICON = 0x000000100;

    /// <summary>
    /// 配合 <see cref="SHGFI_ICON"/> 取 32×32 图标。
    /// </summary>
    public const uint SHGFI_LARGEICON = 0x000000000;

    /// <summary>
    /// 读取 MSI 产品信息（<c>DisplayIcon</c> 缺失时用它取 <c>ProductIcon</c>）。
    /// 返回 0（<c>ERROR_SUCCESS</c>）表示成功。
    /// </summary>
    /// <remarks>
    /// 🔴 <paramref name="valueBuffer"/> 的容量是<b>字符数（含结尾 <c>\0</c>）</b>，属 in/out 参数：
    /// 缓冲区不够时返回 <c>ERROR_MORE_DATA</c> 并把所需容量写回。故必须先给足容量再调用。
    /// </remarks>
    [DllImport("msi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    public static extern uint MsiGetProductInfoW(
        string szProduct,
        string szAttribute,
        StringBuilder szValueBuf,
        ref uint pcchValueBuf);

    // ------------------------------------------------------------------
    // 托盘右键菜单（Win32 原生菜单）
    // ------------------------------------------------------------------
    // 为什么不用 WPF 的 ContextMenu：托盘菜单可能在主窗口隐藏时弹出，
    // 而 WPF 弹出菜单依赖一个可见的 PlacementTarget；原生菜单没有这个约束。

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool AppendMenu(IntPtr hMenu, uint uFlags, IntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int TrackPopupMenu(
        IntPtr hMenu,
        uint uFlags,
        int x,
        int y,
        int nReserved,
        IntPtr hWnd,
        IntPtr prcRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorPos(out POINT lpPoint);

    /// <summary>
    /// 用于在菜单关闭后发一条空消息，确保前台窗口状态复位（MSDN 对 TrackPopupMenu 的推荐做法）。
    /// </summary>
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    // ------------------------------------------------------------------
    // 取色引擎（§6.52）：全局低层鼠标钩子
    // ------------------------------------------------------------------
    // 为什么必须用 WH_MOUSE_LL：取色期间用户操作的是**别的窗口**，宿主窗口收不到任何
    // 鼠标消息；只有全局钩子能在系统把消息投递出去之前看到它（位置 + 按键 + 滚轮）。

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    /// <summary>
    /// 安装低层键盘钩子（<c>WH_KEYBOARD_LL</c>）。
    /// </summary>
    /// <remarks>
    /// 与鼠标钩子同理，需要一个**独立的**重载：<see cref="SetWindowsHookEx(int, LowLevelMouseProc, IntPtr, uint)"/>
    /// 的委托类型是鼠标回调，混用会在封送时抛 <c>MarshalDirectiveException</c>。
    /// </remarks>
    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    public static extern IntPtr SetWindowsHookExKeyboard(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    /// <summary>
    /// 合成键鼠输入（回放用）。
    /// </summary>
    /// <returns>
    /// 成功注入的事件数；与 <paramref name="cbSize"/> 不符时说明被 UIPI 拦截（目标进程权限更高）。
    /// </returns>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    /// <summary>
    /// 设置光标位置（物理屏幕像素）。
    /// </summary>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetCursorPos(int x, int y);

    /// <summary>
    /// 取模块句柄。低层钩子传 <see langword="null"/> 即可（该参数对 <c>WH_MOUSE_LL</c> 无意义）。
    /// </summary>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr GetModuleHandle(string? lpModuleName);

    /// <summary>
    /// 取主显示器屏幕尺寸（回放时把绝对坐标换算成归一化值）。
    /// </summary>
    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int nIndex);

    // ------------------------------------------------------------------
    // 取色引擎（§6.52）：屏幕像素采样（纯 GDI，不引 System.Drawing.Common）
    // ------------------------------------------------------------------
    // 这里直接用等价的 GDI 调用 —— 少一个包，且语义更直白（屏幕 DC 上取一点就是取一点）。

    [DllImport("user32.dll")]
    public static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    /// <summary>
    /// 取设备上下文上一点的 <c>COLORREF</c>；失败返回 <c>CLR_INVALID</c>(0xFFFFFFFF)。
    /// </summary>
    [DllImport("gdi32.dll")]
    public static extern uint GetPixel(IntPtr hdc, int nXPos, int nYPos);

    [DllImport("gdi32.dll")]
    public static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    public static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool BitBlt(
        IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest,
        IntPtr hdcSrc, int xSrc, int ySrc, uint dwRop);

    /// <summary>
    /// 可缩放版本的 <c>BitBlt</c>。最后一参是光栅操作码（<c>SRCCOPY</c> = 0x00CC0020）。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>GIF 录制用它而不是 <c>BitBlt</c></b>：本实现的源/目标矩形同尺寸，
    /// 两者结果一致，沿用 <c>StretchBlt</c> 作为区域缩放抓屏的入口。
    /// </remarks>
    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool StretchBlt(
        IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest,
        IntPtr hdcSrc, int xSrc, int ySrc, int wSrc, int hSrc, int rop);

    /// <summary>
    /// 创建与源 DC 兼容的位图（DDB）。
    /// </summary>
    /// <remarks>
    /// ⚠️ 与 <c>CreateDIBSection</c> 的区别：DDB 的像素**不可直接内存读**，
    /// 只能靠 <c>Image.FromHbitmap</c> 拷一次。取色引擎因此走 DIB 段；
    /// GIF 录制每帧本来就要把像素交给编码器，多这一次拷贝反而省事，故沿用 DDB。
    /// </remarks>
    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern IntPtr CreateCompatibleBitmap(IntPtr hDc, int width, int height);

    /// <summary>
    /// 建一个 DIB 段（像素在**本进程内存**里，<paramref name="bits"/> 即首地址）。
    /// </summary>
    /// <remarks>
    /// 相比 <c>CreateCompatibleBitmap</c>（DDB）：DIB 段的像素可以直接内存读，
    /// 于是"取光标下那个像素"不必再走第二次读屏 —— 在本机这等于省掉一个 16.7ms
    /// 的刷新周期（见 <c>tools/oracle-gdi-speed</c>）。
    /// </remarks>
    [DllImport("gdi32.dll")]
    public static extern IntPtr CreateDIBSection(
        IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr bits, IntPtr hSection, uint offset);

    // ------------------------------------------------------------------
    // 取色引擎（§6.52）：显示器枚举（浮窗避让 + 多屏命中）
    // ------------------------------------------------------------------

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    // ------------------------------------------------------------------
    // 取色引擎（§6.52）：系统光标替换
    // ------------------------------------------------------------------

    /// <summary>
    /// 广播系统参数变更。<c>SPI_SETCURSORS</c> 后必须带 <c>SPIF_SENDCHANGE</c> 才会立刻生效。
    /// </summary>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);

    // ------------------------------------------------------------------
    // 取色引擎（§6.52）：把浮窗从屏幕捕获中排除
    // ------------------------------------------------------------------

    /// <summary>
    /// 设置窗口的"显示亲和性"。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 <b>为什么必须有它</b>：放大镜正对着光标抓屏，而它自己就画在光标上 ——
    /// 不排除的话抓到的是"自己套自己"的图像。
    /// </para>
    /// <para>
    /// <c>WDA_EXCLUDEFROMCAPTURE</c>(0x11) 自 Windows 10 2004 起可用：窗口照常显示，
    /// 但任何屏幕捕获（含屏幕 DC 上的 <c>BitBlt</c>）都看不到它。
    /// 更早的系统会返回失败 —— 调用方按"降级但可用"处理，不抛异常。
    /// </para>
    /// </remarks>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

    // ------------------------------------------------------------------
    // 顶层窗口枚举（TopLevelWindows：GIF 录制选区覆盖层的"悬停高亮窗口"）
    // ------------------------------------------------------------------

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, int lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    /// <summary>
    /// 取窗口的一个 32 位属性（本工程只用 <c>GWL_EXSTYLE</c>）。
    /// </summary>
    /// <remarks>
    /// 🔴 名字里的 <c>Ptr</c> 是**必须**的：<c>GetWindowLong</c> 与 <c>GetWindowLongPtr</c>
    /// 在 32 位系统上是同一个导出，但 64 位下只有后者存在。用 <c>int</c> 版会把
    /// 高 32 位的扩展样式截断 —— 恰好本工程要看的是**低**位（<c>WS_EX_TOOLWINDOW</c>），
    /// 截断在这一个用途上不出错，但既然要声明就声明对的那个。
    /// </remarks>
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    public static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    /// <inheritdoc cref="GetWindowLongPtr(IntPtr, int)"/>
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    public static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    /// <summary>
    /// 按关系取窗口（本工程用 <c>GW_OWNER</c> 过滤掉对话框/属主窗口）。
    /// </summary>
    [DllImport("user32.dll")]
    public static extern IntPtr GetWindow(IntPtr hWnd, int uCmd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int lpdwProcessId);

    // ------------------------------------------------------------------
    // DWM：窗口的"扩展框架边界"与悬挂状态
    // ------------------------------------------------------------------

    /// <summary>
    /// DWM 窗口属性读取（重载 <c>RECT</c> 与标量两种取值）。
    /// </summary>
    /// <remarks>
    /// 属性号见 <c>DWMWA_*</c>：<c>9</c> = <c>EXTENDED_FRAME_BOUNDS</c>、<c>14</c> = <c>CLOAKED</c>。
    /// </remarks>
    [DllImport("dwmapi.dll", PreserveSig = true)]
    public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, ref RECT value, int size);

    /// <inheritdoc cref="DwmGetWindowAttribute(IntPtr, int, ref RECT, int)"/>
    [DllImport("dwmapi.dll", PreserveSig = true)]
    public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    // ------------------------------------------------------------------
    // DWM：窗口外观（圆角 / 投影）—— 见 WindowEffects
    // ------------------------------------------------------------------

    /// <summary>
    /// <c>DWMWA_WINDOW_CORNER_PREFERENCE</c>（Windows 11 build 22000+）。
    /// </summary>
    internal const int DwmwaWindowCornerPreference = 33;

    /// <summary>
    /// <c>DWMWA_NCRENDERING_POLICY</c>。
    /// </summary>
    internal const int DwmwaNcRenderingPolicy = 2;

    /// <summary>
    /// <c>DWMWA_USE_IMMERSIVE_DARK_MODE</c>。
    /// </summary>
    /// <remarks>
    /// 🔴 该属性号在 Windows 10 build 17763–18984 期间是 <c>19</c>，之后固定为 <c>20</c>。
    /// 本工程只按 <c>20</c> 调；老 build 上返回失败也只是"系统画的 1px 边框用浅色"，
    /// 不影响可用性，故不为那几个预览版做兼容分支。
    /// </remarks>
    internal const int DwmwaUseImmersiveDarkMode = 20;

    /// <summary>
    /// <c>DWMNCRP_ENABLED</c> —— 让 DWM 渲染非客户区。
    /// </summary>
    internal const int DwmNcrpEnabled = 1;

    /// <summary>
    /// <c>DWMWCP_DONOTROUND</c> —— 强制直角（最大化时必须用）。
    /// </summary>
    internal const int DwmWindowCornerDoNotRound = 1;

    /// <summary>
    /// <c>DWMWCP_ROUND</c> —— 系统标准圆角。
    /// </summary>
    internal const int DwmWindowCornerRound = 2;

    /// <summary>
    /// 写一个整型值的 DWM 窗口属性。
    /// </summary>
    /// <remarks>
    /// ⚠️ <c>PreserveSig</c> 保留原始 <c>HRESULT</c>：DWM 属性"系统不认识"时返回
    /// <c>E_INVALIDARG</c> 而非抛异常，调用方必须自行判 0 —— 这正是 Windows 10 上
    /// 请求圆角时的路径（见 <c>WindowEffects</c>）。
    /// </remarks>
    [DllImport("dwmapi.dll", PreserveSig = true)]
    public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>
    /// 把 DWM 框架延伸进客户区。
    /// </summary>
    /// <remarks>
    /// 🔴 这是"无边框窗口重新拿到系统投影"的唯一入口：DWM 只给<b>有框架</b>的窗口画投影，
    /// 而 <c>WindowChrome</c> 把 <c>GlassFrameThickness</c> 设成 0 后框架面积为 0。
    /// 结构体的 <c>-1</c>（<c>MARGINS{-1,-1,-1,-1}</c>）语义是"整窗玻璃"，本工程不用。
    /// </remarks>
    [DllImport("dwmapi.dll", PreserveSig = true)]
    public static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);

    /// <summary>
    /// 把窗口提到最前并激活（覆盖层要立刻拿到键盘焦点，否则 Esc 取消、拖拽都不响应）。
    /// </summary>
    /// <remarks>
    /// ⚠️ 跨线程调用 <c>SetForegroundWindow</c> 会被前台锁拒绝 —— 调用方需先用
    /// <see cref="AttachThreadInput"/> 把两个线程的输入队列接起来，见
    /// <c>GifCaptureWindow.BringToFront</c>。
    /// </remarks>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr GetForegroundWindow();

    /// <summary>
    /// 取当前线程 ID（<c>AttachThreadInput</c> 的实参）。
    /// </summary>
    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();
}

/// <summary>
/// 屏幕坐标点。
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct POINT
{
    public int X;
    public int Y;
}

/// <summary>
/// <c>MARGINS</c> —— DWM 框架延伸的四个方向宽度（像素）。
/// </summary>
/// <remarks>
/// 🔴 字段顺序有讲究：<c>cxLeftWidth / cxRightWidth / cyTopHeight / cyBottomHeight</c>
/// —— 两个宽度在前、两个高度在后。写成 (左,上,右,下) 会静默错位（进程不报错，
/// 只是投影/玻璃出现在错误的方向），这类错误没有任何编译期或运行期提示。
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
internal struct MARGINS
{
    public int Left;
    public int Right;
    public int Top;
    public int Bottom;
}

/// <summary>
/// <c>Shell_NotifyIcon</c> 的数据结构（V3 布局）。
/// </summary>
/// <remarks>
/// ⚠️ 字段顺序与大小**必须**与 <c>NOTIFYICONDATAW</c> 完全一致，<c>cbSize</c> 由
/// <see cref="Marshal.SizeOf{T}"/> 运行时计算 —— 手写常量（如 976）很容易随结构体演进而失配。
/// <para>
/// 本工程**不**调用 <c>NIM_SETVERSION</c>，因此回调消息的 <c>lParam</c> 保持传统语义
/// （直接是鼠标消息，如 <c>WM_LBUTTONUP</c>），无需解析高低位。
/// </para>
/// </remarks>
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct NOTIFYICONDATA
{
    public int cbSize;
    public IntPtr hWnd;
    public int uID;
    public int uFlags;
    public int uCallbackMessage;
    public IntPtr hIcon;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
    public string szTip;

    public int dwState;
    public int dwStateMask;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
    public string szInfo;

    /// <summary>
    /// 与 <c>uTimeout</c> 共用一段存储（union）。
    /// </summary>
    public int uVersion;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
    public string szInfoTitle;

    public int dwInfoFlags;
    public Guid guidItem;
    public IntPtr hBalloonIcon;
}

/// <summary>
/// 低层鼠标钩子过程（<c>WH_MOUSE_LL</c>）。
/// </summary>
/// <remarks>
/// ⚠️ 委托实例**必须**由调用方持有引用直到 <c>UnhookWindowsHookEx</c>：
/// 系统只保存函数指针，委托被 GC 回收后再回调就是访问已释放的跳板（进程直接崩）。
/// <see cref="GlobalMouseHook"/> 用字段持有它正是为了这一点。
/// </remarks>
internal delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

/// <summary>
/// 显示器枚举回调。
/// </summary>
internal delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, IntPtr lprcMonitor, IntPtr dwData);

/// <summary>
/// 顶层窗口枚举回调（<c>EnumWindows</c>）。返回 <see langword="false"/> 可提前终止枚举。
/// </summary>
/// <remarks>
/// 与 <see cref="LowLevelMouseProc"/> 同理：委托实例必须由调用方持有到枚举结束，
/// 否则 GC 可能在回调进行中回收跳板。
/// </remarks>
internal delegate bool EnumWindowsProc(IntPtr hWnd, int lParam);

/// <summary>
/// <c>MSLLHOOKSTRUCT</c> —— 低层鼠标钩子的 <c>lParam</c> 指向的结构。
/// </summary>
/// <remarks>
/// <c>pt</c> 是**物理**屏幕坐标（本进程已在 manifest 中声明 per-monitor v2 DPI 感知）。
/// 屏幕采样与光标位置都按物理像素处理，浮窗定位时再除以 DPI 缩放到 DIP。
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
internal struct MSLLHOOKSTRUCT
{
    public POINT pt;

    /// <summary>
    /// 滚轮增量在高 16 位；X 键在 <c>HIWORD</c>。
    /// </summary>
    public uint mouseData;

    public uint flags;
    public uint time;
    public IntPtr dwExtraInfo;
}

/// <summary>
/// 屏幕矩形（物理像素）。
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RECT
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}

// ---------------------------------------------------------------------------
// 键鼠回放（§6.58 MouseKeyPage）：SendInput
// ---------------------------------------------------------------------------

/// <summary>
/// <c>KEYBDINPUT</c> —— 键盘注入参数。
/// </summary>
/// <remarks>
/// 🔴 结构体布局必须是 <c>dwExtraInfo</c> + <c>UIntPtr</c>（x64 下 8 字节对齐）。
/// 用 <c>int</c> 声明会让整个 <c>INPUT</c> 尺寸算错、<see cref="NativeMethods.SendInput"/>
/// 直接返回 0（静默失败），回放表现为"点了执行但什么都没发生"。
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
internal struct KEYBDINPUT
{
    public ushort wVk;
    public ushort wScan;
    public uint dwFlags;
    public uint time;
    public UIntPtr dwExtraInfo;
}

/// <summary>
/// <c>MOUSEINPUT</c> —— 鼠标注入参数（坐标是**绝对归一化** 0..65535，见 <c>MOUSEEVENTF_ABSOLUTE</c>）。
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MOUSEINPUT
{
    public int dx;
    public int dy;
    public uint mouseData;
    public uint dwFlags;
    public uint time;
    public UIntPtr dwExtraInfo;
}

/// <summary>
/// <c>INPUT</c> —— <see cref="NativeMethods.SendInput"/> 的数组元素。
/// </summary>
/// <remarks>
/// 🔴 <b>必须是显式布局（<see cref="LayoutKind.Explicit"/>）</b>：Win32 的 <c>INPUT</c>
/// 是一个 <c>union</c>（<c>MOUSEINPUT</c> / <c>KEYBDINPUT</c> / <c>HARDWAREINPUT</c> 共用同一段内存）。
/// 用 <c>Sequential</c> + 并列字段会把三者尺寸**相加**，数组步长就错了。
/// </remarks>
[StructLayout(LayoutKind.Explicit)]
internal struct INPUT
{
    /// <summary>
    /// 输入类型：0 = 鼠标，1 = 键盘。
    /// </summary>
    [FieldOffset(0)]
    public uint type;

    [FieldOffset(8)]
    public MOUSEINPUT mi;

    [FieldOffset(8)]
    public KEYBDINPUT ki;
}

/// <summary>
/// <c>KBDLLHOOKSTRUCT</c> —— 低层键盘钩子的 <c>lParam</c> 指向的结构。
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct KBDLLHOOKSTRUCT
{
    /// <summary>
    /// 虚拟键码（<c>VK_*</c>）。
    /// </summary>
    public uint vkCode;

    /// <summary>
    /// 硬件扫描码。
    /// </summary>
    public uint scanCode;

    public uint flags;
    public uint time;
    public IntPtr dwExtraInfo;
}

/// <summary>
/// 低层键盘钩子回调。委托实例必须被调用方持有，否则 GC 回收后系统回调即崩溃。
/// </summary>
internal delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

/// <summary>
/// 窗口过程（子类化用）。委托实例必须被调用方持有，否则 GC 回收后系统回调即崩溃。
/// </summary>
internal delegate IntPtr WindowProc(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

/// <summary>
/// <c>MONITORINFO</c>（<c>cbSize</c> 必须先赋值）。
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MONITORINFO
{
    public int cbSize;
    public RECT rcMonitor;
    public RECT rcWork;
    public uint dwFlags;
}

/// <summary>
/// <c>BITMAPINFOHEADER</c>（DIB 段头部）。
/// </summary>
/// <remarks>
/// 字段名保留 Win32 原名（而非 .NET 命名的 PascalCase 化），是为了让声明与文档一一对得上 ——
/// 这个结构体的字段语义不直观（例如 <c>biHeight</c> 为**负值**表示自顶向下）。
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
internal struct BITMAPINFOHEADER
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

/// <summary>
/// <c>BITMAPINFO</c>（单色板项；32bpp 不用调色板，但结构体必须带这一项）。
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct BITMAPINFO
{
    public BITMAPINFOHEADER bmiHeader;

    /// <summary>
    /// 调色板首项（<c>RGBQUAD</c>）；<c>BI_RGB</c> 32bpp 下不使用，但占位不能省。
    /// </summary>
    public uint bmiColors;
}
