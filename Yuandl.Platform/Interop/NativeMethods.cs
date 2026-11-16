// 【模块】Yuandl.Platform/Interop/NativeMethods.cs
// 【前端入口】经宿主桥接 NativeBridge、NativeBridge.FontZoom 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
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

    // 前台拖窗（前端标题栏的拖拽：WM_NCLBUTTONDOWN + HTCAPTION）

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

    // 全局热键（GlobalHotkeyService）

    /// <summary>
    /// 注册系统级热键（窗口收到 <c>WM_HOTKEY</c> 后自行分发）。
    /// </summary>
    /// <param name="hWnd">接收热键消息的窗口句柄。</param>
    /// <param name="id">热键标识（同一窗口内唯一，回调里按它区分）。</param>
    /// <param name="fsModifiers">修饰键位组合（<c>MOD_ALT</c> / <c>MOD_CONTROL</c> / <c>MOD_SHIFT</c> / <c>MOD_WIN</c>）。</param>
    /// <param name="vk">主键虚拟键码（<c>VK_*</c>）。</param>
    /// <returns>注册成功返回 <see langword="true"/>；被其它程序占用时返回 <see langword="false"/>。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    /// <summary>
    /// 注销系统级热键。
    /// </summary>
    /// <param name="hWnd">注册时传入的窗口句柄。</param>
    /// <param name="id">注册时使用的热键标识。</param>
    /// <returns>注销成功返回 <see langword="true"/>。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    // 托盘图标（TrayIcon）

    /// <summary>
    /// 添加 / 修改 / 删除托盘图标。
    /// </summary>
    /// <param name="dwMessage">操作类型：<c>NIM_ADD</c>(0) / <c>NIM_MODIFY</c>(1) / <c>NIM_DELETE</c>(2)。</param>
    /// <param name="lpData">托盘图标数据（<c>cbSize</c> 须先赋值）。</param>
    /// <returns>操作成功返回 <see langword="true"/>。</returns>
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool Shell_NotifyIcon(int dwMessage, ref NOTIFYICONDATA lpData);

    /// <summary>
    /// 从可执行文件提取图标。返回提取到的图标数，句柄由调用方负责 <see cref="DestroyIcon"/>。
    /// </summary>
    /// <param name="lpszFile">可执行文件或 DLL 的路径。</param>
    /// <param name="nIconIndex">图标索引，0 = 第一个图标；-1 表示只返回图标总数。</param>
    /// <param name="phiconLarge">接收 32×32 大图标句柄；不需要时传 <see cref="IntPtr.Zero"/> 对应重载。</param>
    /// <param name="phiconSmall">接收 16×16 小图标句柄。</param>
    /// <param name="nIcons">要提取的图标个数。</param>
    /// <returns>实际提取到的图标数；0 表示文件无图标或路径无效。</returns>
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern uint ExtractIconEx(
        string lpszFile,
        int nIconIndex,
        out IntPtr phiconLarge,
        out IntPtr phiconSmall,
        uint nIcons);

    /// <summary>
    /// 销毁 <c>HICON</c> 句柄（<see cref="ExtractIconEx"/> 等返回的句柄必须显式释放）。
    /// </summary>
    /// <param name="hIcon">要销毁的图标句柄。</param>
    /// <returns>销毁成功返回 <see langword="true"/>。</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyIcon(IntPtr hIcon);

    // 图标提取（进程管理 / 软件管理 / 启动项的图标列）

    /// <summary>
    /// 取文件关联图标（<c>SHGFI_ICON</c>）。返回值为 0 表示失败，否则 <c>psfi.hIcon</c>
    /// 是待释放的图标句柄（调用方负责 <see cref="DestroyIcon"/>）。
    /// </summary>
    /// <remarks>
    /// 这条是<b>最后一级兜底</b>：<c>Icon.ExtractAssociatedIcon</c> 与 <see cref="ExtractIconEx"/>
    /// 只懂"文件里有嵌入图标"的情况，而 SHGetFileInfo 走的是 shell 的关联解析，
    /// 对 <c>.lnk</c>、目录、无扩展名文件同样有效。
    /// </remarks>
    /// <param name="pszPath">文件、目录或 <c>.lnk</c> 的路径。</param>
    /// <param name="dwFileAttributes">文件属性过滤位，一般传 0。</param>
    /// <param name="psfi">接收结果的 <see cref="SHFILEINFO"/>（调用方先清空）。</param>
    /// <param name="cbFileInfo"><see cref="SHFILEINFO"/> 的字节数（<c>Marshal.SizeOf</c>）。</param>
    /// <param name="uFlags">取什么信息，本工程用 <see cref="SHGFI_ICON"/> | <see cref="SHGFI_LARGEICON"/>。</param>
    /// <returns>成功返回非 0（值与 <paramref name="uFlags"/> 有关）；失败返回 0。</returns>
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
    /// 🔴 <paramref name="szValueBuf"/> 的容量是<b>字符数（含结尾 <c>\0</c>）</b>，属 in/out 参数：
    /// 缓冲区不够时返回 <c>ERROR_MORE_DATA</c> 并把所需容量写回。故必须先给足容量再调用。
    /// </remarks>
    /// <param name="szProduct">产品 GUID（带花括号，如 <c>{...}</c>）。</param>
    /// <param name="szAttribute">属性名，如 <c>DisplayIcon</c> / <c>ProductIcon</c> / <c>InstallLocation</c>。</param>
    /// <param name="szValueBuf">接收属性值的缓冲区（容量见 <paramref name="pcchValueBuf"/>）。</param>
    /// <param name="pcchValueBuf">入参为缓冲区字符数（含结尾 <c>\0</c>），出参为实际写入长度。</param>
    /// <returns>0（<c>ERROR_SUCCESS</c>）表示成功，其余为 Win32 错误码（<c>ERROR_MORE_DATA</c> = 缓冲区不足）。</returns>
    [DllImport("msi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    public static extern uint MsiGetProductInfoW(
        string szProduct,
        string szAttribute,
        StringBuilder szValueBuf,
        ref uint pcchValueBuf);

    // 托盘右键菜单（Win32 原生菜单）
    // 为什么不用 WPF 的 ContextMenu：托盘菜单可能在主窗口隐藏时弹出，
    // 而 WPF 弹出菜单依赖一个可见的 PlacementTarget；原生菜单没有这个约束。

    /// <summary>
    /// 创建一个空的弹出菜单对象。
    /// </summary>
    /// <returns>菜单句柄；失败返回 <see cref="IntPtr.Zero"/>（须在结束时 <see cref="DestroyMenu"/>）。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr CreatePopupMenu();

    /// <summary>
    /// 向菜单追加一项（文本 / 分隔线）。
    /// </summary>
    /// <param name="hMenu">菜单句柄。</param>
    /// <param name="uFlags">项类型与状态位（<c>MF_STRING</c> / <c>MF_SEPARATOR</c>）。</param>
    /// <param name="uIDNewItem">菜单项命令 ID（分隔线传 <see cref="IntPtr.Zero"/>）。</param>
    /// <param name="lpNewItem">菜单项文本（分隔线传 <c>null</c>）。</param>
    /// <returns>追加成功返回 <see langword="true"/>。</returns>
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool AppendMenu(IntPtr hMenu, uint uFlags, IntPtr uIDNewItem, string? lpNewItem);

    /// <summary>
    /// 销毁菜单对象并释放其占用的系统资源。
    /// </summary>
    /// <param name="hMenu">要销毁的菜单句柄。</param>
    /// <returns>销毁成功返回 <see langword="true"/>。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyMenu(IntPtr hMenu);

    /// <summary>
    /// 在指定坐标弹出菜单并跟踪用户选择。
    /// </summary>
    /// <param name="hMenu">菜单句柄。</param>
    /// <param name="uFlags">对齐方式与行为位（本工程用 <c>TPM_RIGHTBUTTON</c> | <c>TPM_RETURNCMD</c>）。</param>
    /// <param name="x">弹出点屏幕 X（物理像素）。</param>
    /// <param name="y">弹出点屏幕 Y（物理像素）。</param>
    /// <param name="nReserved">保留，传 0。</param>
    /// <param name="hWnd">拥有菜单的窗口句柄（菜单消失前须为前台窗口）。</param>
    /// <param name="prcRect">不溢出屏幕的矩形，传 <see cref="IntPtr.Zero"/> 表示不限制。</param>
    /// <returns><c>TPM_RETURNCMD</c> 下为选中项的命令 ID；用户取消时为 0。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern int TrackPopupMenu(
        IntPtr hMenu,
        uint uFlags,
        int x,
        int y,
        int nReserved,
        IntPtr hWnd,
        IntPtr prcRect);

    /// <summary>
    /// 把窗口设为前台窗口并激活（托盘菜单弹出前必须调用，否则菜单不会自动消失）。
    /// </summary>
    /// <param name="hWnd">目标窗口句柄。</param>
    /// <returns>成功返回 <see langword="true"/>；被前台锁拒绝时返回 <see langword="false"/>。</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    /// <summary>
    /// 取光标当前的屏幕物理像素坐标。
    /// </summary>
    /// <param name="lpPoint">接收坐标的 <see cref="POINT"/>。</param>
    /// <returns>成功返回 <see langword="true"/>。</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorPos(out POINT lpPoint);

    /// <summary>
    /// 用于在菜单关闭后发一条空消息，确保前台窗口状态复位（MSDN 对 TrackPopupMenu 的推荐做法）。
    /// </summary>
    /// <param name="hWnd">目标窗口句柄。</param>
    /// <param name="msg">消息号（<c>WM_NULL</c> 等）。</param>
    /// <param name="wParam">消息附带参数。</param>
    /// <param name="lParam">消息附带参数。</param>
    /// <returns>消息处理结果，取决于具体消息（<c>WM_NULL</c> 时恒为 0）。</returns>
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    // 取色引擎（§6.52）：全局低层鼠标钩子
    // 为什么必须用 WH_MOUSE_LL：取色期间用户操作的是**别的窗口**，宿主窗口收不到任何
    // 鼠标消息；只有全局钩子能在系统把消息投递出去之前看到它（位置 + 按键 + 滚轮）。

    /// <summary>
    /// 安装低层鼠标钩子（<c>WH_MOUSE_LL</c>）。
    /// </summary>
    /// <param name="idHook">钩子类型，本重载只用 <see cref="WhMouseLl"/>。</param>
    /// <param name="lpfn">鼠标钩子回调。</param>
    /// <param name="hMod">模块句柄，低层钩子传 <see langword="null"/>/<see cref="IntPtr.Zero"/> 即可。</param>
    /// <param name="dwThreadId">线程 Id，0 表示全局钩子。</param>
    /// <returns>钩子句柄；失败返回 <see cref="IntPtr.Zero"/>。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    /// <summary>
    /// 安装低层键盘钩子（<c>WH_KEYBOARD_LL</c>）。
    /// </summary>
    /// <remarks>
    /// 与鼠标钩子同理，需要一个**独立的**重载：<see cref="SetWindowsHookEx(int, LowLevelMouseProc, IntPtr, uint)"/>
    /// 的委托类型是鼠标回调，混用会在封送时抛 <c>MarshalDirectiveException</c>。
    /// </remarks>
    /// <param name="idHook">钩子类型，固定传 <see cref="WhKeyboardLl"/>。</param>
    /// <param name="lpfn">键盘钩子回调。</param>
    /// <param name="hMod">模块句柄，低层钩子传 <see cref="IntPtr.Zero"/>。</param>
    /// <param name="dwThreadId">线程 Id，0 表示全局钩子。</param>
    /// <returns>钩子句柄；失败返回 <see cref="IntPtr.Zero"/>。</returns>
    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    public static extern IntPtr SetWindowsHookExKeyboard(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    /// <summary>
    /// 卸载钩子并释放其资源。
    /// </summary>
    /// <param name="hhk">钩子句柄（<c>SetWindowsHookEx*</c> 的返回值）。</param>
    /// <returns>卸载成功返回 <see langword="true"/>。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnhookWindowsHookEx(IntPtr hhk);

    /// <summary>
    /// 把钩子消息传给链中的下一个钩子（不调用则后续钩子与系统都收不到消息）。
    /// </summary>
    /// <param name="hhk">当前钩子句柄。</param>
    /// <param name="nCode">钩子回调收到的 <c>nCode</c>（小于 0 时须直接透传）。</param>
    /// <param name="wParam">钩子回调收到的 <c>wParam</c>。</param>
    /// <param name="lParam">钩子回调收到的 <c>lParam</c>（指向钩子结构体）。</param>
    /// <returns>链中下一个钩子的返回值。</returns>
    [DllImport("user32.dll")]
    public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    /// <summary>
    /// 合成键鼠输入（回放用）。
    /// </summary>
    /// <param name="nInputs"><paramref name="pInputs"/> 数组的元素个数。</param>
    /// <param name="pInputs">待注入的事件数组。</param>
    /// <param name="cbSize"><see cref="INPUT"/> 的字节数（<c>Marshal.SizeOf</c>）。</param>
    /// <returns>成功注入的事件数；与 <paramref name="cbSize"/> 不符时说明被 UIPI 拦截（目标进程权限更高）。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    /// <summary>
    /// 设置光标位置（物理屏幕像素）。
    /// </summary>
    /// <param name="x">目标屏幕 X（物理像素，虚拟桌面坐标系）。</param>
    /// <param name="y">目标屏幕 Y（物理像素，虚拟桌面坐标系）。</param>
    /// <returns>移动成功返回 <see langword="true"/>。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetCursorPos(int x, int y);

    /// <summary>
    /// 取模块句柄。低层钩子传 <see langword="null"/> 即可（该参数对 <c>WH_MOUSE_LL</c> 无意义）。
    /// </summary>
    /// <param name="lpModuleName">模块名（不带路径与扩展名）；<see langword="null"/> 表示当前进程主模块。</param>
    /// <returns>模块基址；模块未加载时返回 <see cref="IntPtr.Zero"/>。</returns>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr GetModuleHandle(string? lpModuleName);

    /// <summary>
    /// 取主显示器屏幕尺寸（回放时把绝对坐标换算成归一化值）。
    /// </summary>
    /// <param name="nIndex">度量项，本工程用 <c>SM_CXSCREEN</c>(0) / <c>SM_CYSCREEN</c>(1)。</param>
    /// <returns>对应度量的像素值；失败（含 DPI 虚拟化场景）返回 0。</returns>
    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int nIndex);

    // 取色引擎（§6.52）：屏幕像素采样（纯 GDI，不引 System.Drawing.Common）
    // 这里直接用等价的 GDI 调用 —— 少一个包，且语义更直白（屏幕 DC 上取一点就是取一点）。

    /// <summary>
    /// 取屏幕设备上下文（<c>hWnd</c> 传 <see cref="IntPtr.Zero"/> 表示整个屏幕）。
    /// </summary>
    /// <param name="hWnd">目标窗口句柄；<see cref="IntPtr.Zero"/> 表示屏幕 DC。</param>
    /// <returns>设备上下文句柄；用完必须 <see cref="ReleaseDC"/>。</returns>
    [DllImport("user32.dll")]
    public static extern IntPtr GetDC(IntPtr hWnd);

    /// <summary>
    /// 释放 <see cref="GetDC"/> 取得的设备上下文。
    /// </summary>
    /// <param name="hWnd">调用 <see cref="GetDC"/> 时的窗口句柄。</param>
    /// <param name="hDC">要释放的设备上下文。</param>
    /// <returns>1 表示释放成功，0 表示失败。</returns>
    [DllImport("user32.dll")]
    public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    /// <summary>
    /// 取设备上下文上一点的 <c>COLORREF</c>；失败返回 <c>CLR_INVALID</c>(0xFFFFFFFF)。
    /// </summary>
    /// <param name="hdc">设备上下文。</param>
    /// <param name="nXPos">屏幕物理像素 X。</param>
    /// <param name="nYPos">屏幕物理像素 Y。</param>
    /// <returns><c>0x00BBGGRR</c> 形式的颜色值；越界或失败返回 <c>0xFFFFFFFF</c>。</returns>
    [DllImport("gdi32.dll")]
    public static extern uint GetPixel(IntPtr hdc, int nXPos, int nYPos);

    /// <summary>
    /// 创建与源 DC 兼容的内存 DC（用于离屏绘制）。
    /// </summary>
    /// <param name="hdc">源设备上下文。</param>
    /// <returns>内存 DC 句柄；用完须 <see cref="DeleteDC"/>。</returns>
    [DllImport("gdi32.dll")]
    public static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    /// <summary>
    /// 把 GDI 对象（位图 / 画笔等）选入设备上下文。
    /// </summary>
    /// <param name="hdc">设备上下文。</param>
    /// <param name="hgdiobj">要选入的 GDI 对象句柄。</param>
    /// <returns>被替换掉的旧对象句柄（须选回后释放，否则泄漏）。</returns>
    [DllImport("gdi32.dll")]
    public static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

    /// <summary>
    /// 删除内存 DC（不要用它删除 <see cref="GetDC"/> 返回的 DC）。
    /// </summary>
    /// <param name="hdc">要删除的设备上下文。</param>
    /// <returns>删除成功返回 <see langword="true"/>。</returns>
    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeleteDC(IntPtr hdc);

    /// <summary>
    /// 删除 GDI 对象（位图 / 字体等）并释放其内存。
    /// </summary>
    /// <param name="hObject">要删除的 GDI 对象句柄。</param>
    /// <returns>删除成功返回 <see langword="true"/>。</returns>
    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeleteObject(IntPtr hObject);

    /// <summary>
    /// 位块传输：把源 DC 的一块像素拷到目标 DC。
    /// </summary>
    /// <param name="hdcDest">目标设备上下文。</param>
    /// <param name="xDest">目标左上角 X（逻辑单位）。</param>
    /// <param name="yDest">目标左上角 Y（逻辑单位）。</param>
    /// <param name="wDest">目标宽度（像素）。</param>
    /// <param name="hDest">目标高度（像素）。</param>
    /// <param name="hdcSrc">源设备上下文。</param>
    /// <param name="xSrc">源左上角 X。</param>
    /// <param name="ySrc">源左上角 Y。</param>
    /// <param name="dwRop">光栅操作码（<c>SRCCOPY</c> = 0x00CC0020 表示直接拷贝）。</param>
    /// <returns>成功返回 <see langword="true"/>。</returns>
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
    /// <param name="hdcDest">目标设备上下文。</param>
    /// <param name="xDest">目标左上角 X。</param>
    /// <param name="yDest">目标左上角 Y。</param>
    /// <param name="wDest">目标宽度（像素）。</param>
    /// <param name="hDest">目标高度（像素）。</param>
    /// <param name="hdcSrc">源设备上下文。</param>
    /// <param name="xSrc">源左上角 X。</param>
    /// <param name="ySrc">源左上角 Y。</param>
    /// <param name="wSrc">源宽度（像素）。</param>
    /// <param name="hSrc">源高度（像素）。</param>
    /// <param name="rop">光栅操作码（<c>SRCCOPY</c> = 0x00CC0020）。</param>
    /// <returns>成功返回 <see langword="true"/>。</returns>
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
    /// <param name="hDc">源设备上下文。</param>
    /// <param name="width">位图宽度（像素）。</param>
    /// <param name="height">位图高度（像素）。</param>
    /// <returns>位图句柄；用完须 <see cref="DeleteObject"/>。</returns>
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
    /// <param name="hdc">参考设备上下文（取像素格式）。</param>
    /// <param name="pbmi">位图格式头（32bpp 时 <c>biHeight</c> 取负表示自顶向下）。</param>
    /// <param name="usage"><c>DIB_RGB_COLORS</c>(0) 表示带调色板颜色。</param>
    /// <param name="bits">出参：本进程内存中像素区的首地址。</param>
    /// <param name="hSection">文件映射句柄，传 <see cref="IntPtr.Zero"/>。</param>
    /// <param name="offset">像素区在映射中的偏移，传 0。</param>
    /// <returns>位图句柄；用完须 <see cref="DeleteObject"/>。</returns>
    [DllImport("gdi32.dll")]
    public static extern IntPtr CreateDIBSection(
        IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr bits, IntPtr hSection, uint offset);

    // 取色引擎（§6.52）：显示器枚举（浮窗避让 + 多屏命中）

    /// <summary>
    /// 枚举显示器（每个显示器回调一次）。
    /// </summary>
    /// <param name="hdc">设备上下文；传 <see cref="IntPtr.Zero"/> 表示不裁剪到某个 DC。</param>
    /// <param name="lprcClip">裁剪矩形指针，传 <see cref="IntPtr.Zero"/> 表示全部。</param>
    /// <param name="lpfnEnum">每个显示器调用的回调（回调返回 <see langword="false"/> 可提前结束）。</param>
    /// <param name="dwData">原样传给回调的自定义数据。</param>
    /// <returns>枚举完成返回 <see langword="true"/>。</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    /// <summary>
    /// 取显示器信息（整屏矩形 / 工作区矩形 / 是否主屏）。
    /// </summary>
    /// <param name="hMonitor">显示器句柄（来自 <see cref="EnumDisplayMonitors"/>）。</param>
    /// <param name="lpmi"><see cref="MONITORINFO"/>，调用前须置 <c>cbSize</c>。</param>
    /// <returns>成功返回 <see langword="true"/>。</returns>
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    // 取色引擎（§6.52）：系统光标替换

    /// <summary>
    /// 广播系统参数变更。<c>SPI_SETCURSORS</c> 后必须带 <c>SPIF_SENDCHANGE</c> 才会立刻生效。
    /// </summary>
    /// <param name="uiAction">操作码（<c>SPI_*</c> 常量）。</param>
    /// <param name="uiParam">与该操作相关的整型参数，无则传 0。</param>
    /// <param name="pvParam">与该操作相关的指针参数，无则传 <see cref="IntPtr.Zero"/>。</param>
    /// <param name="fWinIni">是否写注册表 / 广播变更（<c>SPIF_UPDATEINIFILE</c> / <c>SPIF_SENDCHANGE</c>）。</param>
    /// <returns>成功返回 <see langword="true"/>。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);

    // 取色引擎（§6.52）：把浮窗从屏幕捕获中排除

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
    /// <param name="hWnd">目标窗口句柄。</param>
    /// <param name="dwAffinity"><c>WDA_*</c>，本工程用 0x11（<c>WDA_EXCLUDEFROMCAPTURE</c>）。</param>
    /// <returns>设置成功返回 <see langword="true"/>；系统版本过旧（低于 Win10 2004）返回 <see langword="false"/>。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

    // 顶层窗口枚举（TopLevelWindows：GIF 录制选区覆盖层的"悬停高亮窗口"）

    /// <summary>
    /// 枚举顶层窗口（每个窗口回调一次）。
    /// </summary>
    /// <param name="lpEnumFunc">窗口回调（返回 <see langword="false"/> 可提前结束枚举）。</param>
    /// <param name="lParam">原样传给回调的自定义数据。</param>
    /// <returns>枚举完成返回 <see langword="true"/>。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, int lParam);

    /// <summary>
    /// 窗口当前是否可见（<c>WS_VISIBLE</c> 且祖先链可见）。
    /// </summary>
    /// <param name="hWnd">窗口句柄。</param>
    /// <returns>可见返回 <see langword="true"/>。</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    /// <summary>
    /// 取窗口矩形（屏幕物理像素，含非客户区与 DWM 阴影）。
    /// </summary>
    /// <param name="hWnd">窗口句柄。</param>
    /// <param name="lpRect">接收矩形。</param>
    /// <returns>成功返回 <see langword="true"/>。</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    /// <summary>
    /// 按类名/标题找顶层窗口。
    /// </summary>
    /// <param name="lpClassName">窗口类名（如桌面宿主 <c>Progman</c>）；<see langword="null"/> 表示不按类名过滤。</param>
    /// <param name="lpWindowName">窗口标题；<see langword="null"/> 表示不按标题过滤。</param>
    /// <returns>窗口句柄；找不到返回 <see cref="IntPtr.Zero"/>。</returns>
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    /// <summary>
    /// 把窗口（含其 DWM 合成内容）渲染到指定 DC。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 <c>PW_RENDERFULLCONTENT</c>(0x2) 必须带上：Win 8.1+ 的窗口由 DWM 合成，
    /// 不带这个标志只能拿到窗口自己 GDI 绘制的部分（对 <c>Progman</c> 桌面宿主
    /// 就是全黑/空白）。目标 DC 选中的位图用 <see cref="CreateCompatibleBitmap"/>
    /// （DDB）创建 —— 实测（2026-11-16）DIB 段会让 <c>PrintWindow</c> 直接返回失败。
    /// </para>
    /// <para>
    /// 对桌面宿主 <c>Progman</c> 调用即得「壁纸 + 桌面图标」层的像素快照，
    /// **不含任何覆盖在上面的普通窗口** —— 日历挂件毛玻璃用它做背景，
    /// 才不会把当时盖在挂件上的窗口烤进玻璃里。
    /// </para>
    /// </remarks>
    /// <param name="hWnd">源窗口句柄。</param>
    /// <param name="hdcBlt">目标 DC（已选入尺寸足够的位图）。</param>
    /// <param name="nFlags">渲染标志；本工程恒用 <c>PW_RENDERFULLCONTENT</c>(0x2)。</param>
    /// <returns>成功返回 <see langword="true"/>。</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);

    /// <summary>
    /// 把 GDI 位图的像素按 <c>BITMAPINFO</c> 描述的格式读进托管/本机缓冲。
    /// </summary>
    /// <param name="hdc">设备上下文（与位图兼容的 DC 即可）。</param>
    /// <param name="hBitmap">源位图（DDB 或 DIB 段）。</param>
    /// <param name="startScan">起始扫描行（0 = 从顶开始）。</param>
    /// <param name="scanLines">读取的行数。</param>
    /// <param name="lpBits">接收像素的缓冲区；为 <see cref="IntPtr.Zero"/> 时仅填充 <paramref name="lpbmi"/>。</param>
    /// <param name="lpbmi">位图格式描述（入参出参两用）。</param>
    /// <param name="usage">调色板用法；<c>BI_RGB</c> 恒传 0。</param>
    /// <returns>成功返回实际读取的行数；失败返回 0。</returns>
    [DllImport("gdi32.dll")]
    public static extern int GetDIBits(IntPtr hdc, IntPtr hBitmap, uint startScan, uint scanLines, byte[] lpBits, ref BITMAPINFO lpbmi, uint usage);

    /// <summary>
    /// 创建圆角矩形区域（GDI）。
    /// </summary>
    /// <param name="left">左边界（含）。</param>
    /// <param name="top">上边界（含）。</param>
    /// <param name="right">右边界（不含；圆角外扩 1px 的惯例见调用方）。</param>
    /// <param name="bottom">下边界（不含）。</param>
    /// <param name="ellipseWidth">圆角椭圆宽（= 直径视觉半径的 2 倍）。</param>
    /// <param name="ellipseHeight">圆角椭圆高。</param>
    /// <returns>区域句柄；用 <see cref="SetWindowRgn"/> 交给系统后归系统所有，不要 <c>DeleteObject</c>。</returns>
    [DllImport("gdi32.dll")]
    public static extern IntPtr CreateRoundRectRgn(
        int left, int top, int right, int bottom, int ellipseWidth, int ellipseHeight);

    /// <summary>
    /// 设置窗口区域（区域外的部分——含子窗口——不再绘制、不响应鼠标）。
    /// </summary>
    /// <param name="hWnd">窗口句柄。</param>
    /// <param name="hRgn">区域句柄；传 <see cref="IntPtr.Zero"/> 恢复矩形窗口。</param>
    /// <param name="redraw">是否立即重绘。</param>
    /// <returns>成功返回非零。</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowRgn(IntPtr hWnd, IntPtr hRgn, [MarshalAs(UnmanagedType.Bool)] bool redraw);

    /// <summary>
    /// 取窗口当前 DPI（每逻辑英寸点数；用于把 DIP 半径换算成物理像素）。
    /// </summary>
    /// <param name="hWnd">窗口句柄。</param>
    /// <returns>DPI 值；失败（如句柄无效）返回 0，调用方应兜底 96。</returns>
    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr hWnd);

    /// <summary>扩展样式：<c>WS_EX_TOOLWINDOW</c>，工具窗（不进 Alt-Tab / 任务视图）。</summary>
    public const long WsExToolWindow = 0x00000080L;

    /// <summary>扩展样式：<c>WS_EX_NOACTIVATE</c>，点击时不激活窗口。</summary>
    public const long WsExNoActivate = 0x08000000L;

    /// <summary>扩展样式：<c>WS_EX_TRANSPARENT</c>，鼠标 / 命中穿透（点击落到下层窗口）。</summary>
    public const long WsExTransparent = 0x00000020L;

    /// <summary>虚拟键码：<c>VK_CONTROL</c>（挂件"按住 Ctrl 临时取消穿透"用）。</summary>
    public const int VkControl = 0x11;

    /// <summary>窗口属性索引：<c>GWL_EXSTYLE</c>（扩展样式）。</summary>
    public const int GwlExStyle = -20;

    /// <summary><c>SetWindowPos</c> 标志：<c>SWP_NOSIZE</c>，忽略 cx/cy。</summary>
    public const uint SwpNoSize = 0x0001;

    /// <summary><c>SetWindowPos</c> 标志：<c>SWP_NOMOVE</c>，忽略 x/y。</summary>
    public const uint SwpNoMove = 0x0002;

    /// <summary><c>SetWindowPos</c> 标志：<c>SWP_NOACTIVATE</c>，不抢激活。</summary>
    public const uint SwpNoActivate = 0x0010;

    /// <summary><c>SetWindowPos</c> 标志：<c>SWP_NOZORDER</c>，忽略 z 序参数。</summary>
    public const uint SwpNoZOrder = 0x0004;

    /// <summary>
    /// <c>HWND_BOTTOM</c>：把窗口放到 z 序最底层（桌面挂件置底用）。
    /// </summary>
    /// <remarks>
    /// 🔴 该值不是 0 —— 0 是 <c>HWND_TOP</c> 的语义对立面（<c>NULL</c> 传给
    /// <c>hWndInsertAfter</c> 表示"置顶"）。<c>HWND_BOTTOM</c> 实际是 <c>(HWND)1</c>。
    /// </remarks>
    public static readonly IntPtr HwndBottom = new(1);

    /// <summary>
    /// <c>HWND_TOPMOST</c>：把窗口放到最顶层并保持 <c>TOPMOST</c> 标记
    /// （灵动岛这类悬浮胶囊要盖在普通窗口之上，但不抢激活）。
    /// </summary>
    public static readonly IntPtr HwndTopmost = new(-1);

    /// <summary>
    /// 把窗口注册进剪贴板观察链（内容变化时该窗口收到 <c>WM_CLIPBOARDUPDATE</c>）。
    /// </summary>
    /// <param name="hWnd">要接收消息的窗口句柄。</param>
    /// <returns>成功返回非零。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool AddClipboardFormatListener(IntPtr hWnd);

    /// <summary>
    /// 把窗口移出剪贴板观察链（与 <see cref="AddClipboardFormatListener"/> 配对）。
    /// </summary>
    /// <param name="hWnd">此前注册过的窗口句柄。</param>
    /// <returns>成功返回非零。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool RemoveClipboardFormatListener(IntPtr hWnd);

    /// <summary>窗口消息：<c>WM_CLIPBOARDUPDATE</c>（剪贴板内容变化，观察链窗口收到）。</summary>
    public const int WmClipboardUpdate = 0x031D;

    /// <summary>
    /// 设置窗口的位置 / 尺寸 / z 序。
    /// </summary>
    /// <param name="hWnd">窗口句柄。</param>
    /// <param name="hWndInsertAfter">z 序锚点（<c>HWND_TOPMOST=-1</c> 等或另一窗口句柄）。</param>
    /// <param name="x">左上角 X（屏幕物理像素）。</param>
    /// <param name="y">左上角 Y。</param>
    /// <param name="cx">宽度。</param>
    /// <param name="cy">高度。</param>
    /// <param name="uFlags"><c>SWP_*</c> 标志组合（可忽略位置 / 尺寸 / 激活等）。</param>
    /// <returns>成功返回非零。</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    /// <summary>
    /// 取窗口的一个 32 位属性（本工程只用 <c>GWL_EXSTYLE</c>）。
    /// </summary>
    /// <remarks>
    /// 🔴 名字里的 <c>Ptr</c> 是**必须**的：<c>GetWindowLong</c> 与 <c>GetWindowLongPtr</c>
    /// 在 32 位系统上是同一个导出，但 64 位下只有后者存在。用 <c>int</c> 版会把
    /// 高 32 位的扩展样式截断 —— 恰好本工程要看的是**低**位（<c>WS_EX_TOOLWINDOW</c>），
    /// 截断在这一个用途上不出错，但既然要声明就声明对的那个。
    /// </remarks>
    /// <param name="hWnd">窗口句柄。</param>
    /// <param name="nIndex">属性索引（<c>GWL_*</c> / <c>GWLP_*</c>）。</param>
    /// <returns>属性值；失败返回 <see cref="IntPtr.Zero"/>（须用 <c>SetLastError</c> 区分真实值 0）。</returns>
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    public static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    /// <summary>
    /// 写窗口的一个 32 位属性。
    /// </summary>
    /// <param name="hWnd">窗口句柄。</param>
    /// <param name="nIndex">属性索引（<c>GWL_*</c> / <c>GWLP_*</c>）。</param>
    /// <param name="dwNewLong">新值。</param>
    /// <returns>属性原值；失败返回 <see cref="IntPtr.Zero"/>。</returns>
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    public static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    /// <summary>
    /// 按关系取窗口（本工程用 <c>GW_OWNER</c> 过滤掉对话框/属主窗口）。
    /// </summary>
    /// <param name="hWnd">起始窗口句柄。</param>
    /// <param name="uCmd"><c>GW_*</c> 关系码。</param>
    /// <returns>符合关系的窗口句柄；没有则返回 <see cref="IntPtr.Zero"/>。</returns>
    [DllImport("user32.dll")]
    public static extern IntPtr GetWindow(IntPtr hWnd, int uCmd);

    /// <summary>
    /// 取窗口标题文本。
    /// </summary>
    /// <param name="hWnd">窗口句柄。</param>
    /// <param name="lpString">接收缓冲区（长度至少 <paramref name="nMaxCount"/>）。</param>
    /// <param name="nMaxCount">缓冲区字符数（含结尾 <c>\0</c>）。</param>
    /// <returns>实际复制的字符数（不含结尾 <c>\0</c>）。</returns>
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder lpString, int nMaxCount);

    /// <summary>
    /// 取创建该窗口的线程与进程 Id。
    /// </summary>
    /// <param name="hWnd">窗口句柄。</param>
    /// <param name="lpdwProcessId">接收进程 Id；窗口无效时写 0。</param>
    /// <returns>创建窗口的线程 Id；窗口无效时返回 0。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int lpdwProcessId);

    // DWM：窗口的"扩展框架边界"与悬挂状态

    /// <summary>
    /// DWM 窗口属性读取（重载 <c>RECT</c> 与标量两种取值）。
    /// </summary>
    /// <remarks>
    /// 属性号见 <c>DWMWA_*</c>：<c>9</c> = <c>EXTENDED_FRAME_BOUNDS</c>、<c>14</c> = <c>CLOAKED</c>。
    /// </remarks>
    /// <param name="hwnd">窗口句柄。</param>
    /// <param name="attribute"><c>DWMWA_*</c> 属性号。</param>
    /// <param name="value">接收矩形（本重载）。</param>
    /// <param name="size"><paramref name="value"/> 的字节数。</param>
    /// <returns><c>HRESULT</c>；0 表示成功，非 0 表示该属性不被系统支持。</returns>
    [DllImport("dwmapi.dll", PreserveSig = true)]
    public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, ref RECT value, int size);

    /// <summary>
    /// DWM 窗口属性读取（标量重载，用于 <c>CLOAKED</c> 这类 32 位属性）。
    /// </summary>
    /// <param name="hwnd">窗口句柄。</param>
    /// <param name="attribute"><c>DWMWA_*</c> 属性号。</param>
    /// <param name="value">接收整型属性值。</param>
    /// <param name="size"><see langword="sizeof"/>(<see langword="int"/>)。</param>
    /// <returns><c>HRESULT</c>；0 表示成功。</returns>
    [DllImport("dwmapi.dll", PreserveSig = true)]
    public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    // DWM：窗口外观（圆角 / 投影）—— 见 WindowEffects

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
    /// <c>DWMWA_SYSTEMBACKDROP_TYPE</c>（Windows 11 build 22621+）。
    /// </summary>
    internal const int DwmwaSystemBackdropType = 38;

    /// <summary>
    /// <c>DWMSBT_TRANSIENTWINDOW</c> —— 系统级**亚克力**背景（抽屉/浮窗用的那种）。
    /// </summary>
    /// <remarks>
    /// 🔴 这是 Windows 11 22H2 起官方推荐的亚克力路径；老配方
    /// <c>SetWindowCompositionAttribute</c> 的 ACRYLICBLURBEHIND 在
    /// Windows 11 24H2（build 26100，本机）上已失效。
    /// </remarks>
    internal const int DwmBackdropTransientWindow = 3;

    /// <summary>
    /// <c>DWMWA_BORDER_COLOR</c>（Windows 11 build 22000+）。
    /// </summary>
    internal const int DwmwaBorderColor = 34;

    /// <summary>
    /// 显示亲和性：<c>WDA_NONE</c>（恢复正常捕获行为）。
    /// </summary>
    public const uint WdaNone = 0;

    /// <summary>
    /// 显示亲和性：<c>WDA_EXCLUDEFROMCAPTURE</c>（屏幕上照常显示，任何屏幕捕获都拍不到）。
    /// </summary>
    /// <remarks>
    /// 🔴 需要 Windows 10 2004 及以上；更早的系统调用失败（返回 <see langword="false"/>），
    /// 调用方须自行降级（例如临时把窗口设为全透明再抓屏）。
    /// </remarks>
    public const uint WdaExcludeFromCapture = 0x11;

    /// <summary>
    /// 写一个整型值的 DWM 窗口属性。
    /// </summary>

    /// <summary>
    /// <c>DWMWA_COLOR_NONE</c> —— 让 DWM 不画窗口边框线。
    /// </summary>
    /// <remarks>
    /// 🔴 取值是 <c>0xFFFFFFFE</c>，按 <c>int</c> 传必须写成 unchecked 常量：
    /// 直接写 <c>0xFFFFFFFE</c> 会超出 <c>int</c> 范围而编译失败。
    /// 无边框玻璃窗口上，DWM 默认那圈 1px 描边会把"整块玻璃"切成"带框的方块"。
    /// </remarks>
    internal const int DwmColorNone = unchecked((int)0xFFFFFFFE);

    /// <summary>
    /// 写一个整型值的 DWM 窗口属性。
    /// </summary>
    /// <remarks>
    /// ⚠️ <c>PreserveSig</c> 保留原始 <c>HRESULT</c>：DWM 属性"系统不认识"时返回
    /// <c>E_INVALIDARG</c> 而非抛异常，调用方必须自行判 0 —— 这正是 Windows 10 上
    /// 请求圆角时的路径（见 <c>WindowEffects</c>）。
    /// </remarks>
    /// <param name="hwnd">窗口句柄。</param>
    /// <param name="attribute"><c>DWMWA_*</c> 属性号。</param>
    /// <param name="value">要写入的整型值（圆角偏好 / 深色模式开关等）。</param>
    /// <param name="size"><see langword="sizeof"/>(<see langword="int"/>)。</param>
    /// <returns><c>HRESULT</c>；0 表示成功，<c>E_INVALIDARG</c> 表示系统不认识该属性（降级即可）。</returns>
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
    /// <param name="hwnd">窗口句柄。</param>
    /// <param name="margins">四边延伸宽度（像素）。</param>
    /// <returns><c>HRESULT</c>；0 表示成功。</returns>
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
    /// <param name="idAttach">要被挂接的线程 Id。</param>
    /// <param name="idAttachTo">挂接目标线程 Id。</param>
    /// <param name="fAttach"><see langword="true"/> 挂接，<see langword="false"/> 解除。</param>
    /// <returns>成功返回 <see langword="true"/>。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    /// <summary>
    /// 取当前前台窗口句柄。
    /// </summary>
    /// <returns>前台窗口句柄；无前台窗口时返回 <see cref="IntPtr.Zero"/>。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr GetForegroundWindow();

    /// <summary>
    /// 取当前线程 ID（<c>AttachThreadInput</c> 的实参）。
    /// </summary>
    /// <returns>调用线程的系统线程 Id。</returns>
    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();

    // 窗口合成属性（SetWindowCompositionAttribute）—— 见 WindowEffects.ApplyAcrylic

    /// <summary>
    /// <c>WCA_ACCENT_POLICY</c> —— <c>SetWindowCompositionAttribute</c> 的属性号。
    /// </summary>
    /// <remarks>
    /// 这是未公开的 Win32 API：属性号、<c>ACCENT_POLICY</c> 布局都是社区逆向出来的
    /// 稳定布局（Windows 10 1809 至今未变），系统不认识该属性时返回 <c>false</c>，
    /// 调用方据此降级为不透明底色即可。
    /// </remarks>
    internal const int WcaAccentPolicy = 19;

    /// <summary>
    /// 亚克力模糊背景（Windows 10 1809+）：模糊窗口后面的桌面 + 叠一层 <c>GradientColor</c> 着色。
    /// </summary>
    /// <remarks>
    /// 🔴 需要窗口背景透明（WPF 窗口 <c>Background="Transparent"</c>，**不要**开
    /// <c>AllowsTransparency</c> —— 分层窗口上 WebView2 无法合成）；
    /// 拖动时系统会短暂丢失模糊层，属已知系统行为。
    /// </remarks>
    internal const int AccentEnableAcrylicBlurBehind = 4;

    /// <summary>
    /// 启用窗口合成属性（未公开 API，供无边框窗口做亚克力/模糊背景）。
    /// </summary>
    /// <param name="hwnd">窗口句柄。</param>
    /// <param name="data">属性描述（属性号 + 策略结构体指针 + 大小）。</param>
    /// <returns>成功返回 <see langword="true"/>；系统不支持时返回 <see langword="false"/>。</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowCompositionAttribute(IntPtr hwnd, ref WINDOWCOMPOSITIONATTRIBDATA data);
}

/// <summary>
/// <c>WINDOWCOMPOSITIONATTRIBDATA</c> —— <c>SetWindowCompositionAttribute</c> 的参数包。
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct WINDOWCOMPOSITIONATTRIBDATA
{
    /// <summary>属性号（<see cref="NativeMethods.WcaAccentPolicy"/>）。</summary>
    public int Attribute;

    /// <summary>指向属性数据（<c>ACCENT_POLICY</c>）的指针。</summary>
    public IntPtr Data;

    /// <summary>属性数据的字节数。</summary>
    public int SizeOfData;
}

/// <summary>
/// <c>ACCENT_POLICY</c> —— 窗口合成的外观策略（亚克力模糊的着色/动画参数）。
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <c>GradientColor</c> 的字节序是 <c>AABBGGRR</c>（不是网页的 RRGGBBAA）：
/// 例如白色 alpha 0x40 写成 <c>0x40FFFFFF</c>。alpha 太小（0x00~0x02）时部分系统
/// 会把模糊层整个丢掉 —— 着色再淡也要给一个可见的最小 alpha。
/// </para>
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
internal struct ACCENT_POLICY
{
    /// <summary>外观状态（<see cref="NativeMethods.AccentEnableAcrylicBlurBehind"/> 等）。</summary>
    public int AccentState;

    /// <summary>标志位（0 即可；0x20 等值是社区经验值，本工程不依赖）。</summary>
    public int AccentFlags;

    /// <summary>叠在模糊层上的着色（AABBGGRR）。</summary>
    public uint GradientColor;

    /// <summary>动画 Id（0 = 无动画）。</summary>
    public int AnimationId;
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
/// <see cref="Marshal.SizeOf{T}()"/> 运行时计算 —— 手写常量（如 976）很容易随结构体演进而失配。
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
/// <param name="nCode">钩子码；小于 0 时必须透传给 <c>CallNextHookEx</c>，不得处理消息。</param>
/// <param name="wParam">鼠标消息号（<c>WM_MOUSEMOVE</c> 等 <c>WM_*</c>）。</param>
/// <param name="lParam">指向 <see cref="MSLLHOOKSTRUCT"/> 的指针（取物理坐标与按键）。</param>
/// <returns>不拦截时返回 <c>CallNextHookEx</c> 的返回值；拦截消息返回 1。</returns>
/// <remarks>
/// ⚠️ 委托实例**必须**由调用方持有引用直到 <c>UnhookWindowsHookEx</c>：
/// 系统只保存函数指针，委托被 GC 回收后再回调就是访问已释放的跳板（进程直接崩）。
/// <see cref="GlobalMouseHook"/> 用字段持有它正是为了这一点。
/// </remarks>
internal delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

/// <summary>
/// 显示器枚举回调。
/// </summary>
/// <param name="hMonitor">当前枚举到的显示器句柄。</param>
/// <param name="hdcMonitor">该显示器关联的设备上下文；可为 <see cref="IntPtr.Zero"/>。</param>
/// <param name="lprcMonitor">指向该显示器虚拟屏幕矩形的 <see cref="RECT"/> 指针。</param>
/// <param name="dwData">调用方经 <c>EnumDisplayMonitors</c> 传入的自定义数据，原样透传。</param>
/// <returns>继续枚举返回 <see langword="true"/>；返回 <see langword="false"/> 提前结束。</returns>
internal delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, IntPtr lprcMonitor, IntPtr dwData);

/// <summary>
/// 顶层窗口枚举回调（<c>EnumWindows</c>）。返回 <see langword="false"/> 可提前终止枚举。
/// </summary>
/// <param name="hWnd">当前枚举到的顶层窗口句柄。</param>
/// <param name="lParam">调用方经 <c>EnumWindows</c> 传入的自定义数据，原样透传。</param>
/// <returns>继续枚举返回 <see langword="true"/>；返回 <see langword="false"/> 提前终止。</returns>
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

// 键鼠回放（§6.58 MouseKeyPage）：SendInput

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
/// <param name="nCode">钩子码；小于 0 时必须透传给 <c>CallNextHookEx</c>，不得处理消息。</param>
/// <param name="wParam">键盘消息号（<c>WM_KEYDOWN</c> / <c>WM_KEYUP</c> / <c>WM_SYSKEYDOWN</c> / <c>WM_SYSKEYUP</c>）。</param>
/// <param name="lParam">指向 <see cref="KBDLLHOOKSTRUCT"/> 的指针（取虚拟键码与扫描码）。</param>
/// <returns>不拦截时返回 <c>CallNextHookEx</c> 的返回值；拦截按键返回 1。</returns>
internal delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

/// <summary>
/// 窗口过程（子类化用）。委托实例必须被调用方持有，否则 GC 回收后系统回调即崩溃。
/// </summary>
/// <param name="hWnd">接收消息的窗口句柄。</param>
/// <param name="msg">消息号（<c>WM_*</c>）。</param>
/// <param name="wParam">消息附加参数，含义随 <paramref name="msg"/> 而定。</param>
/// <param name="lParam">消息附加参数，含义随 <paramref name="msg"/> 而定。</param>
/// <returns>消息处理结果，含义随 <paramref name="msg"/> 而定；子类化时通常返回 <c>CallWindowProc</c> 的返回值。</returns>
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
