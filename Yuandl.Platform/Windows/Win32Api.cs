// 【模块】Yuandl.Platform/Windows/Win32Api.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Yuandl.Entity.Enums;

namespace Yuandl.Platform.Windows;

/// <summary>
/// Win32 API 的托管声明集合：窗口、显示器、输入、剪切板、GDI 与钩子等。
/// </summary>
public partial class Win32Api
{

    // 表示主显示器的常量
    public const int MonitorinfofPrimary = 0x00000001;
    // 枚举当前设置的常量
    public const uint ENUM_CURRENT_SETTINGS = 4294967295;

    // 低级别键盘钩子常量
    public const int WH_KEYBOARD_LL = 13;
    // 虚拟键码：Shift 键
    public const int VK_SHIFT = 0x10;

    // 虚拟键码：Control 键
    public const int VK_CONTROL = 0x11;

    // 虚拟键码：Alt 键
    public const int VK_MENU = 0x12;

    // 虚拟键码：左 Windows 键
    public const int VK_LWIN = 0x5B;

    // 虚拟键码：右 Windows 键
    public const int VK_RWIN = 0x5C;

    // 虚拟键码：Escape 键
    public const int VK_ESCAPE = 0x1B;

    #region MyRegion

    /// <summary>
    /// 系统预定义 GDI 对象（画刷、画笔、字体）的索引。
    /// </summary>
    public enum StockObjects
    {
        WHITE_BRUSH = 0,
        LTGRAY_BRUSH = 1,
        GRAY_BRUSH = 2,
        DKGRAY_BRUSH = 3,
        BLACK_BRUSH = 4,
        NULL_BRUSH = 5,
        HOLLOW_BRUSH = NULL_BRUSH,
        WHITE_PEN = 6,
        BLACK_PEN = 7,
        NULL_PEN = 8,
        OEM_FIXED_FONT = 10,
        ANSI_FIXED_FONT = 11,
        ANSI_VAR_FONT = 12,
        SYSTEM_FONT = 13,
        DEVICE_DEFAULT_FONT = 14,
        DEFAULT_PALETTE = 15,
        SYSTEM_FIXED_FONT = 16,
        DEFAULT_GUI_FONT = 17,
        DC_BRUSH = 18,
        DC_PEN = 19,
    }
    /// <summary>
    /// <c>DrawIconEx</c> 的绘制方式标志。
    /// </summary>
    public enum DrawIconExFlags
    {
        Compat = 0x04,
        DefaultSize = 0x08,
        Image = 0x02,
        Mask = 0x01,
        NoMirror = 0x10,
        Normal = Image | Mask
    }
    /// <summary>
    /// <c>SetWindowPos</c> 的行为标志。
    /// </summary>
    public enum SetWindowPositionFlags
    {
        ShowWindow = 0x400,
        NoActivate = 0x0010
    }

    /// <summary>
    /// <c>GetWindowLong</c> / <c>SetWindowLong</c> 的取值索引。
    /// </summary>
    public enum GetWindowLongValue
    {
        Style = -16,
        ExStyle = -20,

        /// <summary>
        /// 控件 Id（对话框模板里 <c>IDC_*</c> 那个值，Spy++ 的「Control ID」列）。
        /// </summary>
        Id = -12,
    }
    /// <summary>
    /// 窗口样式位（<c>WS_*</c>），用于 <c>GetWindowLong</c> 的 <c>Style</c> 索引。
    /// </summary>
    public enum WindowStyles : long
    {
        Child = 0x40000000,
        ToolWindow = 0x00000080,
        AppWindow = 0x00040000,
        SizeBox = 0x00040000L
    }
    /// <summary>
    /// Controls the access of other processes to the created desktop.
    /// </summary>
    public enum DesktopCreationFlags : uint
    {
        None = 0x0000,

        /// <summary>
        /// Enables processes running in other accounts on the desktop to set hooks in this process
        /// </summary>
        DF_ALLOWOTHERACCOUNTHOOK = 0x0001,
    }

    /// <summary>
    /// The commands that can be used as arguments to <see cref="GetWindow" />.
    /// </summary>
    public enum GetWindowCommands
    {
        /// <summary>
        /// The retrieved handle identifies the window of the same type that is highest in the Z order.
        /// If the specified window is a topmost window, the handle identifies a topmost window. If the specified window is a top-level window, the handle identifies a top-level window. If the specified window is a child window, the handle identifies a sibling window.
        /// </summary>
        GW_HWNDFIRST = 0,

        /// <summary>
        /// The retrieved handle identifies the window of the same type that is lowest in the Z order.
        /// If the specified window is a topmost window, the handle identifies a topmost window. If the specified window is a top-level window, the handle identifies a top-level window. If the specified window is a child window, the handle identifies a sibling window.
        /// </summary>
        GW_HWNDLAST = 1,

        /// <summary>
        /// Returns a handle to the window below the given window.
        /// </summary>
        GW_HWNDNEXT = 2,

        /// <summary>
        /// Returns a handle to the window above the given window.
        /// </summary>
        GW_HWNDPREV = 3,

        /// <summary>
        /// The retrieved handle identifies the specified window's owner window, if any. For more information, see Owned Windows.
        /// </summary>
        GW_OWNER = 4,

        /// <summary>
        /// The retrieved handle identifies the child window at the top of the Z order, if the specified window is a parent window; otherwise, the retrieved handle is NULL. The function examines only child windows of the specified window. It does not examine descendant windows.
        /// </summary>
        GW_CHILD = 5,

        /// <summary>
        /// The retrieved handle identifies the enabled popup window owned by the specified window (the search uses the first such window found using <see cref="GW_HWNDNEXT" />); otherwise, if there are no enabled popup windows, the retrieved handle is that of the specified window.
        /// </summary>
        GW_ENABLEDPOPUP = 6,
    }
    #endregion

    #region 自定义结构体

    /// <summary>
    /// 光标信息结构，供 <c>GetCursorInfo</c> 使用。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct CursorInfo
    {
        /// <summary>
        /// 结构体大小，调用前必须赋值。
        /// </summary>
        public int cbSize;

        /// <summary>
        /// 光标状态标志（<c>CURSOR_SHOWING</c> 等）。
        /// </summary>
        public int flags;

        /// <summary>
        /// 光标句柄。
        /// </summary>
        public nint hCursor;

        /// <summary>
        /// 光标的屏幕坐标。
        /// </summary>
        public Point ptScreenPos;
    }

    /// <summary>
    /// 图标信息结构，供 <c>GetIconInfo</c> 使用。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct IconInfo
    {
        /// <summary>
        /// 非零表示图标，零表示光标。
        /// </summary>
        public bool fIcon;

        /// <summary>
        /// 热点相对图标左上角的 X 偏移（像素）。
        /// </summary>
        public int xHotspot;

        /// <summary>
        /// 热点相对图标左上角的 Y 偏移（像素）。
        /// </summary>
        public int yHotspot;

        /// <summary>
        /// 掩码位图句柄。
        /// </summary>
        public nint hbmMask;

        /// <summary>
        /// 颜色位图句柄。
        /// </summary>
        public nint hbmColor;
    }

    /// <summary>
    /// 本地唯一标识符（64 位，由高低两部分组成）。
    /// </summary>
    public struct LUID
    {
        /// <summary>
        /// 低 32 位。
        /// </summary>
        public uint LowPart;

        /// <summary>
        /// 高 32 位。
        /// </summary>
        public int HighPart;
    }
    // 低级别键盘输入事件结构
    /// <summary>
    /// 对应 Win32 <c>KBDLLHOOKSTRUCT</c>：低级键盘钩子（<c>WH_KEYBOARD_LL</c>）回调收到的按键事件，
    /// 含虚拟键码、扫描码、标志位与注入信息。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct LowLevelKeyboardInputEvent
    {
        /// <summary>
        /// 虚拟键码
        /// </summary>
        public int VirtualCode;
        /// <summary>
        /// 硬件扫描码
        /// </summary>
        public int HardwareScanCode;
        /// <summary>
        /// 扩展键标志、事件注入标志、上下文代码和转换状态标志
        /// </summary>
        public int Flags;
        /// <summary>
        /// 消息的时间戳
        /// </summary>
        public int TimeStamp;
        /// <summary>
        /// 附加信息
        /// </summary>
        public nint AdditionalInformation;
    }

    // 低级别鼠标钩子结构
    /// <summary>
    /// 低级别鼠标钩子结构（<c>WH_MOUSE_LL</c> 的 <c>lParam</c>）。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct MSLLHOOKSTRUCT
    {
        /// <summary>
        /// 屏幕坐标。
        /// </summary>
        public PointInter pt;

        /// <summary>
        /// 滚轮滚动量或按键相关的附加数据。
        /// </summary>
        public uint mouseData;

        /// <summary>
        /// 事件标志（注入标志、按键上下等）。
        /// </summary>
        public uint flags;

        /// <summary>
        /// 消息时间戳（毫秒）。
        /// </summary>
        public uint time;

        /// <summary>
        /// 附加信息，由注入方自定义。
        /// </summary>
        public nint dwExtraInfo;
    }

    /// <summary>
    /// 整型坐标点（像素），可隐式转换为 <see cref="Point"/>。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PointInter
    {
        /// <summary>
        /// 横坐标（像素）。
        /// </summary>
        public int X;

        /// <summary>
        /// 纵坐标（像素）。
        /// </summary>
        public int Y;

        /// <summary>
        /// 把整型点转换为 <see cref="Point"/>。
        /// </summary>
        /// <param name="point">待转换的整型坐标点。</param>
        /// <returns>等值的 <see cref="Point"/> 实例。</returns>
        public static implicit operator Point(PointInter point)
        {
            return new Point(point.X, point.Y);
        }
    }

    // RECT 结构的定义
    /// <summary>
    /// 矩形区域（屏幕坐标，像素，右/下边界不含）。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        /// <summary>
        /// 左边界 X 坐标。
        /// </summary>
        public int Left;   // 矩形左边界

        /// <summary>
        /// 上边界 Y 坐标。
        /// </summary>
        public int Top;    // 矩形上边界

        /// <summary>
        /// 右边界 X 坐标（不含）。
        /// </summary>
        public int Right;  // 矩形右边界

        /// <summary>
        /// 下边界 Y 坐标（不含）。
        /// </summary>
        public int Bottom; // 矩形下边界

        /// <summary>
        /// 矩形宽度（像素）。
        /// </summary>
        public int Width => Right - Left;

        /// <summary>
        /// 矩形高度（像素）。
        /// </summary>
        public int Height => Bottom - Top;
    }

    // DEVMODEW 结构的定义
    /// <summary>
    /// 显示设备模式结构（Unicode），供 <c>EnumDisplaySettingsW</c> 使用。
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DEVMODEW
    {
        /// <summary>
        /// 设备名称的最大字符数。
        /// </summary>
        public const int CCHDEVICENAME = 32; // 设备名称的最大长度

        /// <summary>
        /// 表单名称的最大字符数。
        /// </summary>
        public const int CCHFORMNAME = 32;   // 表单名称的最大长度

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CCHDEVICENAME)]
        public string dmDeviceName; // 设备名称

        public short dmSpecVersion; // 设备驱动程序的版本
        public short dmDriverVersion; // 驱动程序版本
        public short dmSize;        // DEVMODE 结构的大小
        public short dmDriverExtra; // 驱动程序额外数据的大小

        public int dmFields; // 需要更改的字段
        public int dmPositionX; // 窗口的 X 坐标
        public int dmPositionY; // 窗口的 Y 坐标
        public int dmDisplayOrientation; // 显示方向
        public int dmDisplayFixedOutput; // 固定输出
        public short dmColor; // 颜色深度
        public short dmDuplex; // 双面打印
        public short dmYResolution; // Y 分辨率
        public short dmTTOption; // TrueType 选项
        public short dmCollate; // 汇总选项
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CCHFORMNAME)]
        public string dmFormName; // 表单名称
        public short dmLogPixels; // 像素日志
        public int dmBitsPerPel; // 每像素位数
        public int dmPelsWidth;  // 显示宽度
        public int dmPelsHeight; // 显示高度
        public int dmDisplayFlags; // 显示标志
        public int dmDisplayFrequency; // 显示频率
        public int dmICMMethod; // ICM 方法
        public int dmICMIntent; // ICM 意图
        public int dmMediaType; // 媒体类型
        public int dmDitherType; // 抖动类型
        public int dmReserved1; // 保留
        public int dmReserved2; // 保留
        public int dmPanningWidth; // 平移宽度
        public int dmPanningHeight; // 平移高度
    }

    #endregion

    #region 返回类
    /// <summary>
    /// 显示器信息扩展结构
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4, CharSet = CharSet.Auto)]
    public class MonitorInfoEx
    {
        /// <summary>
        /// // 结构的大小
        /// </summary>
        public int CbSize { get; set; } = Marshal.SizeOf(typeof(MonitorInfoEx));
        /// <summary>
        /// 监视器的边界框
        /// </summary>
        public RECT RcMonitor { get; set; }
        /// <summary>
        /// 工作区域的边界框
        /// </summary>
        public RECT RcWork { get; set; }
        /// <summary>
        /// 监视器设备的名称
        /// </summary>
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public char[] szDevice = new char[32];
        /// <summary>
        /// 标志
        /// </summary>
        public int DwFlags { get; set; }
    }

    /// <summary>
    /// Represents a Desktop handle that can be closed with <see cref="CloseDesktop(nint)"/>.
    /// </summary>
    public class SafeDesktopHandle : SafeHandle
    {
        /// <summary>
        /// A handle that may be used in place of <see cref="nint.Zero"/>.
        /// </summary>
        public static readonly SafeDesktopHandle Null = new SafeDesktopHandle(nint.Zero, false);

        /// <summary>
        /// Initializes a new instance of the <see cref="SafeDesktopHandle"/> class.
        /// </summary>
        public SafeDesktopHandle()
            : base(nint.Zero, true)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="SafeDesktopHandle"/> class.
        /// </summary>
        /// <param name="preexistingHandle">An object that represents the pre-existing handle to use.</param>
        /// <param name="ownsHandle"><see langword="true" /> to have the native handle released when this safe handle is disposed or finalized; <see langword="false" /> otherwise.</param>
        public SafeDesktopHandle(nint preexistingHandle, bool ownsHandle = true)
            : base(nint.Zero, ownsHandle)
        {
            SetHandle(preexistingHandle);
        }

        /// <summary>
        /// 句柄为 0 时视为无效。
        /// </summary>
        public override bool IsInvalid => handle == nint.Zero;

        /// <summary>
        /// 释放句柄时调用 <c>CloseDesktop</c>。
        /// </summary>
        /// <returns>关闭成功返回 true。</returns>
        protected override bool ReleaseHandle() => CloseDesktop(handle);
    }


    #endregion

    #region 键盘
    /// <summary>
    /// 发送虚拟键盘事件的外部方法声明
    /// </summary>
    /// <param name="bVk">虚拟键码</param>
    /// <param name="bScan">扫描码，通常可以设置为 0</param>
    /// <param name="dwFlags">用于指定如何处理虚拟键事件的标志</param>
    /// <param name="dwExtraInfo">额外的信息，通常设置为 UIntPtr.Zero</param>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, nuint dwExtraInfo);
    /// <summary>
    /// 获取指定虚拟键的状态的外部方法声明
    /// </summary>
    /// <param name="vKey">要查询的虚拟键的键码</param>
    /// <returns>如果键被按下，则返回一个非零值；否则返回 0</returns>
    [DllImport("user32.dll", CharSet = CharSet.Auto, CallingConvention = CallingConvention.StdCall, SetLastError = true)]
    public static extern short GetAsyncKeyState(int vKey);
    /// <summary>
    /// 如果函数执行成功，返回值不为0。
    /// 如果函数执行失败，返回值为0。要得到扩展错误信息，调用GetLastError。.NET方法:Marshal.GetLastWin32Error()
    /// </summary>
    /// <param name="hWnd">要定义热键的窗口的句柄</param>
    /// <param name="id">定义热键ID（不能与其它ID重复）</param>
    /// <param name="fsModifiers">标识热键是否在按Alt、Ctrl、Shift、Windows等键时才会生效</param>
    /// <param name="vk">定义热键的内容,WinForm中可以使用Keys枚举转换，
    /// WPF中Key枚举是不正确的,应该使用System.Windows.Forms.Keys枚举，或者自定义正确的枚举或int常量</param>
    /// <returns>注册成功返回 true；失败返回 false，具体原因取 <c>GetLastWin32Error()</c>。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(nint hWnd, int id, KeyModifiers fsModifiers, int vk);

    /// <summary>
    /// 取消注册热键
    /// </summary>
    /// <param name="hWnd">要取消热键的窗口的句柄</param>
    /// <param name="id">要取消热键的ID</param>
    /// <returns>注销成功返回 true；失败返回 false。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(nint hWnd, int id);

    #endregion

    #region 鼠标
    /// <summary>
    /// 发送鼠标事件的外部方法声明
    /// </summary>
    /// <param name="dwFlags">用于指定鼠标事件的标志</param>
    /// <param name="dx">鼠标光标的 x 坐标变化</param>
    /// <param name="dy">鼠标光标的 y 坐标变化</param>
    /// <param name="cButtons">与鼠标事件相关的额外数据，通常为 0</param>
    /// <param name="dwExtraInfo">额外信息，通常设置为 0</param>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern void mouse_event(int dwFlags, int dx, int dy, int cButtons, int dwExtraInfo);
    /// <summary>
    /// 设置鼠标光标的位置的外部方法声明
    /// </summary>
    /// <param name="x">目标 x 坐标</param>
    /// <param name="y">目标 y 坐标</param>
    /// <returns>如果成功，返回 true；否则返回 false。</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetCursorPos(int x, int y);

    /// <summary>
    /// 获取当前鼠标光标的位置的外部方法声明
    /// </summary>
    /// <param name="lpPoint">输出参数，包含光标的 x 和 y 坐标</param>
    /// <returns>如果成功，返回 true；否则返回 false。</returns>
    [DllImport("user32.dll")]
    public static extern bool GetCursorPos(out PointInter lpPoint);

    /// <summary>
    /// 限制光标移动到指定矩形区域内的外部方法声明（使用 IntPtr）
    /// </summary>
    /// <param name="lpRect">指向 RECT 结构的指针，定义光标可移动的区域</param>
    /// <returns>如果成功，返回 true；否则返回 false。</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ClipCursor([In] nint lpRect);

    /// <summary>
    /// 限制光标移动到指定矩形区域内的外部方法声明（使用 ref RECT）
    /// </summary>
    /// <param name="lpRect">RECT 结构的引用，定义光标可移动的区域</param>
    /// <returns>如果成功，返回 true；否则返回 false。</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ClipCursor(ref RECT lpRect);




    #endregion

    #region Window窗体
    /// <summary>
    /// 将指定的窗口设置为前台窗口。
    /// </summary>
    /// <param name="hWnd">要设置为前台的窗口句柄。</param>
    /// <returns>如果成功设置为前台窗口则返回非零值；否则返回零。</returns>
    [DllImport("User32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(nint hWnd);

    /// <summary>
    /// 获取当前处于前台的窗口的句柄。
    /// </summary>
    /// <returns>前台窗口的句柄。</returns>
    [DllImport("user32.dll")]
    public static extern nint GetForegroundWindow();

    /// <summary>
    /// 获取指定窗口所属的进程 ID 和线程 ID。
    /// </summary>
    /// <param name="hWnd">窗口句柄。</param>
    /// <param name="processId">用于接收进程 ID 的指针。</param>
    /// <returns>窗口所属线程的 ID。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint GetWindowThreadProcessId(nint hWnd, out int processId);


    /// <summary>
    /// 设置指定窗口的标题栏文本。
    /// </summary>
    /// <param name="hwnd">要设置标题的窗口句柄。</param>
    /// <param name="text">用于存储新标题文本的 StringBuilder 对象。</param>
    [DllImport("User32.Dll")]
    public static extern void SetWindowText(nint hwnd, StringBuilder text);

    /// <summary>
    /// 获取指定窗口的标题栏文本。
    /// </summary>
    /// <param name="hwnd">要获取标题的窗口句柄。</param>
    /// <param name="text">用于接收窗口标题文本的 StringBuilder 对象。</param>
    /// <param name="count">要复制到 StringBuilder 的最大字符数。</param>
    /// <returns>复制到 StringBuilder 的文本长度。</returns>
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowText(nint hwnd, StringBuilder text, int count);

    /// <summary>
    /// 返回包含了指定点的窗口的句柄。忽略屏蔽、隐藏以及透明窗口
    /// </summary>
    /// <param name="Point">指定的鼠标坐标</param>
    /// <returns>鼠标坐标处的窗口句柄；该点不属于任何窗口时返回 <c>IntPtr.Zero</c>。</returns>
    [DllImport("user32.dll")]
    public static extern nint WindowFromPoint(PointInter Point);

    /// <summary>
    /// 检索指定窗口的信息。该函数还在额外的窗口内存中指定偏移量处检索 32 位（DWORD）值。
    /// <para>如果您正在检索指针或句柄，此函数已被 <see cref="GetWindowLong"/> 函数取代。</para>
    /// </summary>
    /// <param name="hWnd">窗口的句柄，间接表示窗口所属的类。</param>
    /// <param name="nIndex">要检索值的基于零的偏移量。</param>
    /// <returns>如果函数成功，返回值是所请求的值。</returns>
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    public static extern WindowStyles GetWindowLong([In] nint hWnd, [In] GetWindowLongValue nIndex);

    /// <summary>
    /// 更改指定窗口的属性。该函数还在额外的窗口内存中指定偏移量处设置 32 位（长整型）值。
    /// <para>注意：此函数已被 <c>SetWindowLongPtr</c> 函数取代。若要编写与 32 位和 64 位 Windows 版本都兼容的代码，请使用 SetWindowLongPtr 函数。</para>
    /// </summary>
    /// <param name="hWnd">窗口的句柄，间接表示窗口所属的类。</param>
    /// <param name="nIndex">要设置值的基于零的偏移量。有效值的范围是从 0 到额外窗口内存的字节数减去一个整数的大小。</param>
    /// <param name="dwNewLong">新的值。</param>
    /// <returns>如果函数成功，返回值是指定 32 位整数的先前值。</returns>
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    public static extern long SetWindowLong([In] nint hWnd, [In] int nIndex, [In] long dwNewLong);

    /// <summary>
    /// 获取与指定窗口相关联的监视器的句柄的外部方法声明。
    /// </summary>
    /// <param name="handle">窗口的句柄（HandleRef 类型）</param>
    /// <param name="flags">用于确定如何检索监视器的标志</param>
    /// <returns>返回与窗口关联的监视器的句柄；如果未找到，则返回 IntPtr.Zero。</returns>
    [DllImport("user32.dll")]
    public static extern nint MonitorFromWindow(HandleRef handle, int flags);

    /// <summary>
    /// 确定指定的窗口句柄是否标识一个现有的窗口。
    /// </summary>
    /// <param name="hWnd">要测试的窗口的句柄。</param>
    /// <returns>如果窗口句柄标识一个现有的窗口，返回值为非零值。</returns>
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindow([In] nint hWnd);
    /// <summary>
    /// 检查与指定父窗口关联的子窗口的 Z 顺序，并检索位于 Z 顺序顶部的子窗口的句柄。
    /// </summary>
    /// <param name="hWnd">一个父窗口的句柄，其子窗口将被检查。如果该参数为 NULL，函数将返回位于 Z 顺序顶部的窗口的句柄。</param>
    /// <returns>如果函数成功，返回值是位于 Z 顺序顶部的子窗口的句柄。如果指定的窗口没有子窗口，返回值为 NULL。要获取扩展错误信息，请使用 GetLastError 函数。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern nint GetTopWindow(nint hWnd);


    /// <summary>
    /// 该函数用于设置指定窗口的显示状态
    /// </summary>
    /// <param name="hWnd">窗口的句柄 (IntPtr)，可以通过其他方法获取窗口句柄</param>
    /// <param name="nCmdShow">指定窗口的显示方式，例如 SW_HIDE (隐藏) 或 SW_SHOW (显示)</param>
    /// <returns>int</returns>
    [DllImport("user32.dll")]
    public static extern int ShowWindow(nint hWnd, int nCmdShow);


    // 使用 DllImport 属性导入 SetWindowPos 函数
    /// <summary>
    /// 设置指定窗口的位置、大小以及 Z 顺序.
    /// </summary>
    /// <param name="hWnd">窗口句柄 (IntPtr)，表示要设置的窗口.</param>
    /// <param name="hWndInsertAfter">在 Z 顺序中放置窗口的句柄. 
    /// 可以是特定值如 HWND_TOP、HWND_BOTTOM 等.</param>
    /// <param name="x">窗口左上角的 X 坐标.</param>
    /// <param name="y">窗口左上角的 Y 坐标.</param>
    /// <param name="cx">窗口的新宽度（以像素为单位）.</param>
    /// <param name="cy">窗口的新高度（以像素为单位）.</param>
    /// <param name="wFlags">窗口位置设置的标志，指定操作方式，如是否改变窗口大小等.</param>
    /// <returns>如果函数成功，则返回非零值; 如果失败，则返回零.</returns>
    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, SetWindowPositionFlags wFlags);


    /// <summary>
    /// 检索与指定窗口具有特定关系（Z 顺序或所有者）的窗口句柄。
    /// </summary>
    /// <param name="hWnd">一个窗口的句柄。检索到的窗口句柄相对于此窗口，基于 wCmd 参数的值。</param>
    /// <param name="wCmd">指定窗口与要检索的窗口之间的关系。</param>
    /// <returns>如果函数成功，返回值是下一个（或上一个）窗口的句柄。如果没有下一个（或上一个）窗口，返回值为 NULL。要获取扩展错误信息，请调用 GetLastError。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern nint GetWindow(nint hWnd, GetWindowCommands wCmd);
    /// <summary>
    /// 关闭对桌面对象的打开句柄。
    /// </summary>
    /// <param name="hDesktop">要关闭的桌面的句柄。这可以是由 <c>CreateDesktop</c>、<c>OpenDesktop</c> 或 <c>OpenInputDesktop</c> 函数返回的句柄。请勿指定由 <c>GetThreadDesktop</c> 函数返回的句柄。</param>
    /// <returns>如果函数成功，返回值为 true；如果失败，返回值为 false。</returns>
    /// <remarks>
    /// 如果调用进程中的任何线程正在使用指定的桌面句柄，或者该句柄指向调用进程的初始桌面，则 CloseDesktop 函数将失败。
    /// </remarks>
#if NETFRAMEWORK || NETSTANDARD2_0_ORLATER
        [SuppressUnmanagedCodeSecurity]
        [ReliabilityContract(Consistency.WillNotCorruptState, Cer.Success)]
#endif
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CloseDesktop(nint hDesktop);

    /// <summary>
    /// 获取 Shell 窗口的句柄（通常是任务栏窗口）
    /// </summary>
    /// <returns>Shell 窗口句柄；无 Shell 时返回 0。</returns>
    [DllImport("user32.dll")]
    internal static extern nint GetShellWindow();

    /// <summary>
    /// 获取桌面窗口的句柄
    /// </summary>
    /// <returns>桌面窗口句柄。</returns>
    [DllImport("user32.dll")]
    internal static extern nint GetDesktopWindow();

    /// <summary>
    /// 获取指定窗口的矩形区域（位置和大小）
    /// </summary>
    /// <param name="hwnd">窗口句柄</param>
    /// <param name="rc">输出的矩形结构</param>
    /// <returns>成功返回非零值，失败返回零</returns>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowRect(nint hwnd, out RECT rc);

    /// <summary>
    /// 查找指定父窗口下的子窗口
    /// </summary>
    /// <param name="hwndParent">父窗口的句柄</param>
    /// <param name="hwndChildAfter">在此窗口之后搜索</param>
    /// <param name="lpszClass">窗口类名</param>
    /// <param name="lpszWindow">窗口标题</param>
    /// <returns>返回找到的子窗口句柄</returns>
    [DllImport("user32.DLL")]
    public static extern nint FindWindowEx(nint hwndParent, nint hwndChildAfter, string lpszClass, string? lpszWindow);

    /// <summary>
    /// 获取指定窗口的类名
    /// </summary>
    /// <param name="hWnd">窗口句柄</param>
    /// <param name="lpString">输出的类名字符串</param>
    /// <param name="nMaxCount">类名的最大长度</param>
    /// <returns>返回类名字符串的长度</returns>
    [DllImport("user32.dll")]
    public static extern int GetClassName(nint hWnd, StringBuilder lpString, int nMaxCount);


    /// <summary>
    /// 检查指定窗口是否可见
    /// </summary>
    /// <param name="hWnd">窗口句柄</param>
    /// <returns>如果窗口可见则返回 true，否则返回 false</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindowVisible(nint hWnd);


    /// <summary> 
    /// 应用程序定义的回调函数，用于 <see cref="EnumWindows"/> 或 <c>EnumDesktopWindows</c> 函数。 
    /// </summary>
    /// <param name="hwnd">一个指向顶级窗口的句柄。</param>
    /// <param name="lParam">在 <see cref="EnumWindows"/> 或 <c>EnumDesktopWindows</c> 中给定的应用程序定义的值。</param>
    /// <returns>为了继续枚举，回调函数必须返回 TRUE；要停止枚举，必须返回 FALSE。</returns>
    /// <remarks>
    /// 应用程序必须通过将其地址传递给 <see cref="EnumWindows"/> 或 <c>EnumDesktopWindows</c> 来注册此回调函数。
    /// 回调函数可以调用 SetLastError 来设置错误代码，以便调用者通过调用 GetLastError 获取。
    /// </remarks>
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public delegate bool EnumWindowsProc(nint hwnd, nint lParam);
    /// <summary>
    /// 通过将每个窗口的句柄依次传递给应用程序定义的回调函数，枚举屏幕上的所有顶层窗口。EnumWindows 会继续，直到最后一个顶层窗口被枚举或回调函数返回 FALSE。
    /// </summary>
    /// <param name="lpEnumFunc">一个应用程序定义的 <see cref="EnumWindowsProc"/> 回调函数。</param>
    /// <param name="lParam">一个应用程序定义的值，将传递给回调函数。</param>
    /// <returns>如果函数成功，返回值为非零。如果函数失败，返回值为零。要获取扩展错误信息，请调用 GetLastError。如果 <see cref="EnumWindowsProc"/> 返回零，返回值也是零。在这种情况下，回调函数应调用 SetLastError，以获取有意义的错误代码并返回给 EnumWindows 的调用者。</returns>
    /// <remarks>
    /// EnumWindows 函数不枚举子窗口，系统拥有的一些具有 WS_CHILD 样式的顶层窗口是例外。
    /// 此函数比在循环中调用 GetWindow 更可靠。调用 GetWindow 来执行此任务的应用程序有陷入无限循环或引用已被销毁的窗口句柄的风险。
    /// 请注意，对于 Windows 8 及更高版本，EnumWindows 仅枚举桌面应用程序的顶层窗口。
    /// </remarks>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, int lParam);

    /// <summary>
    /// 枚举指定窗口的所有子窗口，并对每个子窗口调用指定的回调函数。
    /// </summary>
    /// <param name="hWnd">要枚举其子窗口的父窗口句柄。</param>
    /// <param name="proc">回调函数，接收每个子窗口的句柄。</param>
    /// <param name="lParam">可选的用户定义参数，将传递给回调函数。</param>
    /// <returns>如果枚举成功，则返回 true；否则返回 false。</returns>
    [DllImport("user32.dll")]
    public static extern bool EnumChildWindows(nint hWnd, EnumWindowsProc proc, nint lParam);

    /// <summary>
    /// 检查指定窗口是否处于最大化状态。
    /// </summary>
    /// <param name="hWnd">要检查的窗口的句柄。</param>
    /// <returns>如果窗口已最大化，则返回 true；否则返回 false。</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)] // 确保返回值为布尔类型
    public static extern bool IsZoomed(nint hWnd);

    /// <summary>
    /// 获取指定窗口标题的长度（字符数）。
    /// </summary>
    /// <param name="hWnd">要检查的窗口的句柄。</param>
    /// <returns>窗口标题的字符长度，如果失败则返回零。</returns>
    [DllImport("user32.dll")]
    public static extern int GetWindowTextLength(nint hWnd);
    #endregion

    #region 钩子

    // 钩子过程委托
    /// <summary>
    /// 钩子回调委托，由 <see cref="SetWindowsHookEx"/> 注册。
    /// </summary>
    /// <param name="nCode">钩子代码；小于 0 时应直接交给 <see cref="CallNextHookEx"/>。</param>
    /// <param name="wParam">消息参数，含义取决于钩子类型。</param>
    /// <param name="lParam">消息参数，含义取决于钩子类型。</param>
    /// <returns>返回给系统或下一个钩子的值；键盘/鼠标钩子通常返回 0。</returns>
    public delegate nint HookProc(int nCode, nint wParam, nint lParam);
    /// <summary>
    /// 设置钩子的外部方法声明
    /// </summary>
    /// <param name="idHook">钩子的类型，例如 WH_KEYBOARD_LL</param>
    /// <param name="lpfn">钩子回调函数的指针</param>
    /// <param name="hMod">模块的句柄，通常为 IntPtr.Zero</param>
    /// <param name="dwThreadId">指定线程的 ID，0 表示全局钩子</param>
    /// <returns>返回钩子的标识符，失败则返回 0</returns>
    [DllImport("user32.dll", CharSet = CharSet.Auto, CallingConvention = CallingConvention.StdCall, SetLastError = true)]
    public static extern nint SetWindowsHookEx(int idHook, HookProc lpfn, nint hMod, int dwThreadId);

    /// <summary>
    /// 移除钩子的外部方法声明
    /// </summary>
    /// <param name="idHook">要移除的钩子标识符</param>
    /// <returns>成功返回 true，失败返回 false</returns>
    [DllImport("user32.dll", CharSet = CharSet.Auto, CallingConvention = CallingConvention.StdCall, SetLastError = true)]
    public static extern bool UnhookWindowsHookEx(nint idHook);

    /// <summary>
    /// 调用下一个钩子处理程序的外部方法声明
    /// </summary>
    /// <param name="idHook">当前钩子的标识符</param>
    /// <param name="nCode">钩子消息的代码</param>
    /// <param name="wParam">事件的附加信息</param>
    /// <param name="lParam">事件的附加信息</param>
    /// <returns>返回下一个钩子处理程序的返回值</returns>
    [DllImport("user32.dll", CharSet = CharSet.Auto, CallingConvention = CallingConvention.StdCall, SetLastError = true)]
    public static extern nint CallNextHookEx(nint idHook, int nCode, nint wParam, nint lParam);

    /// <summary>
    /// 获取系统双击间隔时间。
    /// </summary>
    /// <returns>双击判定间隔，单位毫秒。</returns>
    [DllImport("user32.dll")]
    public static extern int GetDoubleClickTime();
    #endregion

    #region 动态链接库
    /// <summary>
    /// 从指定的模块加载 DLL 文件的外部方法声明
    /// </summary>
    /// <param name="lpFileName">要加载的 DLL 文件的路径</param>
    /// <returns>返回模块的句柄，如果加载失败，则返回 null。</returns>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    public static extern nint LoadLibrary(string lpFileName);

    /// <summary>
    /// 释放由 LoadLibrary 函数加载的 DLL 模块
    /// </summary>
    /// <param name="hModule">要释放的模块的句柄</param>
    /// <returns>如果成功，返回 true；否则返回 false。</returns>
    [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool FreeLibrary(nint hModule);

    /// <summary>
    /// 获取指定模块的句柄
    /// </summary>
    /// <param name="name">要获取句柄的模块名称</param>
    /// <returns>返回模块的句柄，如果未找到该模块，则返回 null。</returns>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall)]
    public static extern nint GetModuleHandle(string name);
    #endregion

    #region 剪切板
    /// <summary>
    /// 将一个新窗口添加到系统剪贴板格式监听链中。当剪贴板内容发生变化时，系统会向链中的所有窗口发送 WM_CLIPBOARDUPDATE 消息.
    /// </summary>
    /// <param name="hWndNewViewer">要添加到剪贴板查看器链的新窗口句柄.</param>
    /// <returns>返回下一个剪贴板查看器的句柄.</returns>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern nint SetClipboardViewer(nint hWndNewViewer);

    /// <summary>
    /// 从剪贴板格式监听链中移除一个窗口。它允许你指定要移除的窗口 (hWndRemove) 和下一个窗口 (hWndNewNext)
    /// </summary>
    /// <param name="hWndRemove">要移除的窗口句柄.</param>
    /// <param name="hWndNewNext">下一个窗口的句柄.</param>
    /// <returns>如果成功，则返回 true; 否则返回 false.</returns>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool ChangeClipboardChain(nint hWndRemove, nint hWndNewNext);
    /// <summary>
    /// 获取当前打开剪贴板的窗口句柄。
    /// </summary>
    /// <returns>返回打开剪贴板的窗口句柄。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern nint GetOpenClipboardWindow();
    /// <summary>
    /// 清空剪切板
    /// </summary>
    /// <returns>清空成功返回 true；剪贴板未打开或失败返回 false。</returns>
    [DllImport("User32.dll", SetLastError = true)]
    public extern static bool EmptyClipboard();

    /// <summary>
    /// 获取调用线程最近一次 Win32 错误码。
    /// </summary>
    /// <returns>错误码；0 表示无错误。</returns>
    [DllImport("Kernel32.dll", SetLastError = true)]
    public extern static int GetLastError();

    /// <summary>
    /// 打开剪切板
    /// </summary>
    /// <param name="hWndNewOwner">与剪贴板关联的窗口句柄；传 0 表示以当前任务关联。</param>
    /// <returns>打开成功返回 true；被其他进程占用时返回 false。</returns>
    [DllImport("User32.dll", SetLastError = true)]
    public extern static bool OpenClipboard(nint hWndNewOwner);

    /// <summary>
    /// 关闭剪切板
    /// </summary>
    /// <returns>关闭成功返回 true；失败返回 false。</returns>
    [DllImport("User32.dll", SetLastError = true)]
    public extern static bool CloseClipboard();

    /// <summary>
    /// 剪切板格式是否有效
    /// </summary>
    /// <param name="format">剪贴板格式标识（<c>CF_*</c> 常量）。</param>
    /// <returns>剪贴板中存在该格式数据时返回 true。</returns>
    [DllImport("User32.dll", SetLastError = true)]
    public extern static bool IsClipboardFormatAvailable(uint format);

    /// <summary>
    /// 设置剪切板内容
    /// </summary>
    /// <param name="uFormat">剪贴板格式标识（<c>CF_*</c> 常量）。</param>
    /// <param name="hMem">数据内存句柄，交给系统后不可再释放。</param>
    /// <returns>成功返回数据句柄；失败返回 0。</returns>
    [DllImport("User32.dll", SetLastError = true)]
    public extern static nint SetClipboardData(uint uFormat, nint hMem);

    /// <summary>
    /// 读取剪切板内容
    /// </summary>
    /// <param name="uFormat">剪贴板格式标识（<c>CF_*</c> 常量）。</param>
    /// <returns>数据内存句柄，需调用方自行释放；无数据时返回 0。</returns>
    [DllImport("User32.dll", SetLastError = true)]
    public extern static nint GetClipboardData(uint uFormat);


    #endregion

    /// <summary>
    /// 向全局原子表添加一个字符串，并返回这个字符串的唯一标识符,成功则返回值为新创建的原子ID,失败返回0
    /// </summary>
    /// <param name="lpString">要登记的字符串，最长 255 字节。</param>
    /// <returns>新创建的原子 ID；失败返回 0。</returns>
    [DllImport("kernel32", SetLastError = true)]
    public static extern short GlobalAddAtom(string lpString);

    /// <summary>
    /// 从全局原子表删除一个原子，并释放其引用计数。
    /// </summary>
    /// <param name="nAtom">要删除的原子 ID。</param>
    /// <returns>删除后该原子的引用计数；失败返回 0。</returns>
    [DllImport("kernel32", SetLastError = true)]
    public static extern short GlobalDeleteAtom(short nAtom);

    /// <summary>
    /// 定义了辅助键的名称（将数字转变为字符以便于记忆，也可去除此枚举而直接使用数值）
    /// </summary>
    [Flags()]
    public enum KeyModifiers
    {
        None = 0,
        Alt = 1,
        Ctrl = 2,
        Shift = 4,
        WindowsKey = 8
    }
    /// <summary>
    /// 热键的对应的消息ID
    /// </summary>
    public const int WmHotkey = 0x312;


    /// <summary>
    /// 将一个线程的输入处理机制附加到另一个线程。
    /// </summary>
    /// <param name="idAttach">要附加的线程 ID。</param>
    /// <param name="idAttachTo">要附加到的线程 ID。</param>
    /// <param name="fAttach">如果为 true，则附加线程输入；如果为 false，则分离线程输入。</param>
    /// <returns>如果成功则返回 true；否则返回 false。</returns>
    [DllImport("user32.dll")]
    public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    /// <summary>
    /// 向指定窗口发送一条消息，并等待该消息处理完毕.
    /// </summary>
    /// <param name="hWnd">目标窗口的句柄.</param>
    /// <param name="Msg">要发送的消息.</param>
    /// <param name="wParam">消息的附加信息.</param>
    /// <param name="lParam">消息的附加信息.</param>
    /// <returns>返回值取决于发送的消息.</returns>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern nint SendMessage(nint hWnd, int Msg, nint wParam, nint lParam);
    /// <summary>
    /// 向一个窗口发送消息的外部方法声明
    /// </summary>
    /// <param name="hWnd">目标窗口的句柄</param>
    /// <param name="Msg">要发送的消息类型</param>
    /// <param name="wParam">与消息相关的附加信息</param>
    /// <param name="lParam">与消息相关的附加信息</param>
    /// <returns>如果消息成功发送，返回 true；否则返回 false。</returns>
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    public static extern bool PostMessage(nint hWnd, uint Msg, nint wParam, nint lParam);
    /// <summary>
    /// 用于获取或设置系统参数的外部方法声明
    /// </summary>
    /// <param name="uiAction">要执行的操作类型，指定获取或设置的系统参数</param>
    /// <param name="uiParam">与操作相关的参数，具体取决于uiAction的值</param>
    /// <param name="pvParam">指向相关数据的指针，具体取决于uiAction的值</param>
    /// <param name="fWinIni">更新用户界面的标志，通常为更新或设置值的选项</param>
    /// <returns>如果成功，返回 true；否则返回 false。</returns>
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfo")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SystemParametersInfo(int uiAction, int uiParam, nint pvParam, int fWinIni);
    /// <summary>
    /// 用于获取或设置系统参数的外部方法声明，支持 RECT 结构
    /// </summary>
    /// <param name="nAction">要执行的操作类型，指定获取或设置的系统参数</param>
    /// <param name="nParam">与操作相关的参数，具体取决于 nAction 的值</param>
    /// <param name="rc">指向 RECT 结构的引用，用于接收或设置矩形的坐标</param>
    /// <param name="nUpdate">更新用户界面的标志，通常为更新或设置值的选项</param>
    /// <returns>如果成功，返回 true；否则返回 false。</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SystemParametersInfo(int nAction, int nParam, ref RECT rc, int nUpdate);


    /// <summary>
    /// 获取与指定监视器相关的信息的外部方法声明。
    /// </summary>
    /// <param name="hmonitor">监视器的句柄（HandleRef 类型）</param>
    /// <param name="info">用于接收监视器信息的 MONITORINFOEX 结构</param>
    /// <returns>如果成功，返回 true；否则返回 false。</returns>
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetMonitorInfo(HandleRef hmonitor, [In, Out] MonitorInfoEx info);

    /// <summary>
    /// 定义一个委托，用于枚举显示器时回调的函数。
    /// </summary>
    /// <param name="monitor">监视器的句柄</param>
    /// <param name="hdc">显示设备的设备上下文句柄</param>
    /// <param name="lprcMonitor">监视器的矩形区域</param>
    /// <param name="lParam">用户定义的数据</param>
    /// <returns>如果继续枚举，则返回 true；如果停止枚举，则返回 false。</returns>
    public delegate bool MonitorEnumProc(nint monitor, nint hdc, nint lprcMonitor, nint lParam);

    /// <summary>
    /// 枚举显示器的外部方法声明。
    /// </summary>
    /// <param name="hdc">设备上下文的句柄</param>
    /// <param name="rcClip">要限制枚举区域的矩形区域</param>
    /// <param name="lpfnEnum">枚举监视器的回调函数</param>
    /// <param name="dwData">用户定义的数据</param>
    /// <returns>如果成功，返回 true；否则返回 false。</returns>
    [DllImport("user32.dll", ExactSpelling = true)]
    [ResourceExposure(ResourceScope.None)]
    public static extern bool EnumDisplayMonitors(HandleRef hdc, nint rcClip, MonitorEnumProc lpfnEnum, nint dwData);

    /// <summary>
    /// 获取显示设备设置的外部方法声明（Unicode 版本）。
    /// </summary>
    /// <param name="lpszDeviceName">设备名称</param>
    /// <param name="iModeNum">模式索引</param>
    /// <param name="lpDevMode">指向 DEVMODEW 结构的指针，用于接收设备模式信息</param>
    /// <returns>如果成功，返回 true；否则返回 false。</returns>
    [DllImport("user32.dll", SetLastError = false, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumDisplaySettingsW(string lpszDeviceName, uint iModeNum, out DEVMODEW lpDevMode);

    #region 显示器
    // 定义常量，用于表示需要获取的系统度量指标
    public const int SM_CMONITORS = 80; // 显示器数量
    public const int SM_CXSCREEN = 0; // 屏幕宽度
    public const int SM_CYSCREEN = 1; // 屏幕高度
    public const int SM_XVIRTUALSCREEN = 76; // 虚拟屏幕的 X 位置
    public const int SM_YVIRTUALSCREEN = 77; // 虚拟屏幕的 Y 位置
    public const int SM_CXVIRTUALSCREEN = 78; // 虚拟屏幕的宽度
    public const int SM_CYVIRTUALSCREEN = 79; // 虚拟屏幕的高度

    // 从 user32.dll 导入 GetSystemMetrics 函数
    /// <summary>
    /// 获取系统度量值（屏幕尺寸、显示器数量等）。
    /// </summary>
    /// <param name="smIndex">度量索引，取值为 <c>SM_*</c> 常量。</param>
    /// <returns>对应度量值，单位随索引而定（像素或个数）。</returns>
    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int smIndex);
    /*
    // 获取显示器数量
    int monitorCount = GetSystemMetrics(SM_CMONITORS);
    // 获取当前屏幕的宽度
    int screenWidth = GetSystemMetrics(SM_CXSCREEN);
    // 获取当前屏幕的高度
    int screenHeight = GetSystemMetrics(SM_CYSCREEN);
    // 获取虚拟屏幕的 X 位置
    int virtualScreenX = GetSystemMetrics(SM_XVIRTUALSCREEN);
    // 获取虚拟屏幕的 Y 位置
    int virtualScreenY = GetSystemMetrics(SM_YVIRTUALSCREEN);
    // 获取虚拟屏幕的宽度
    int virtualScreenWidth = GetSystemMetrics(SM_CXVIRTUALSCREEN);
    // 获取虚拟屏幕的高度
    int virtualScreenHeight = GetSystemMetrics(SM_CYVIRTUALSCREEN);

    // 输出结果
    Console.WriteLine($"显示器数量: {monitorCount}");
    Console.WriteLine($"屏幕宽度: {screenWidth}");
    Console.WriteLine($"屏幕高度: {screenHeight}");
    Console.WriteLine($"虚拟屏幕 X 位置: {virtualScreenX}");
    Console.WriteLine($"虚拟屏幕 Y 位置: {virtualScreenY}");
    Console.WriteLine($"虚拟屏幕宽度: {virtualScreenWidth}");
    Console.WriteLine($"虚拟屏幕高度: {virtualScreenHeight}");
     */

    /// <summary>
    /// 从指定的点获取显示器的句柄。
    /// </summary>
    /// <param name="pt">指定的点的坐标。</param>
    /// <param name="dwFlags">用于指定操作的标志，通常为 0。</param>
    /// <returns>返回包含指定点的显示器的句柄。</returns>
    [DllImport("User32.dll")]
    public static extern nint MonitorFromPoint([In] Point pt, [In] uint dwFlags);

    /// <summary>
    /// 获取指定监视器的 DPI 值。
    /// </summary>
    /// <param name="hmonitor">显示器的句柄。</param>
    /// <param name="dpiType">指定要获取的 DPI 类型。</param>
    /// <param name="dpiX">输出参数，返回水平 DPI。</param>
    /// <param name="dpiY">输出参数，返回垂直 DPI。</param>
    /// <returns>返回值为非零表示成功，否则表示失败。</returns>
    [DllImport("Shcore.dll")]
    public static extern nint GetDpiForMonitor([In] nint hmonitor, [In] DpiType dpiType, [Out] out uint dpiX, [Out] out uint dpiY);
    #endregion

    #region 图像采集



    /// <summary>
    /// 获取指定点的颜色。
    /// </summary>
    /// <param name="hdc">设备上下文句柄。</param>
    /// <param name="p">包含要获取颜色的点的坐标。</param>
    /// <returns>表示颜色的整数值。</returns>
    [DllImport("gdi32.dll")]
    public static extern int GetPixel(nint hdc, Point p);

    /// <summary>
    /// 获取指定窗口的设备上下文。
    /// </summary>
    /// <param name="hwnd">窗口句柄。</param>
    /// <returns>设备上下文句柄。</returns>
    [DllImport("user32.dll")]
    public static extern nint GetDC(nint hwnd);
    /// <summary>
    /// 从内存中删除指定的设备上下文环境（DC）。
    /// </summary>
    /// <param name="hDC">设备上下文环境的句柄。</param>
    /// <returns>删除成功返回 true；失败返回 false。</returns>
    [DllImport("gdi32.dll")]
    public static extern bool DeleteDC(nint hDC);

    /// <summary>
    /// 释放由一个窗口拥有的设备上下文环境（DC）。
    /// </summary>
    /// <param name="hWnd">窗口句柄。</param>
    /// <param name="hDC">设备上下文环境句柄。</param>
    /// <returns>释放成功返回 true；失败返回 false。</returns>
    [DllImport("user32.dll")]
    public static extern bool ReleaseDC(nint hWnd, nint hDC);

    /// <summary>
    /// 创建一个与指定设备上下文环境（DC）兼容的内存设备上下文环境（DC）。
    /// </summary>
    /// <param name="hDC">要兼容的设备上下文环境句柄。</param>
    /// <returns>新建的内存 DC 句柄；失败返回 0，用完需 <c>DeleteDC</c>。</returns>
    [DllImport("gdi32.dll")]
    public static extern nint CreateCompatibleDC(nint hDC);

    /// <summary>
    /// 创建与指定设备上下文环境（DC）兼容的位图。
    /// </summary>
    /// <param name="hDC">设备上下文环境句柄。</param>
    /// <param name="Width">位图的宽度（像素）。</param>
    /// <param name="Height">位图的高度（像素）。</param>
    /// <returns>位图句柄；失败返回 0，用完需 <c>DeleteObject</c>。</returns>
    [DllImport("gdi32.dll")]
    public static extern nint CreateCompatibleBitmap(nint hDC, int Width, int Height);

    /// <summary>
    /// 将一个对象选入指定的设备上下文环境（DC）。
    /// </summary>
    /// <param name="hDC">设备上下文环境句柄。</param>
    /// <param name="hObject">要选入的对象句柄。</param>
    /// <returns>被替换下来的原对象句柄，用完需还原并释放。</returns>
    [DllImport("gdi32.dll")]
    public static extern nint SelectObject(nint hDC, nint hObject);

    /// <summary>
    /// 删除一个图形对象。
    /// </summary>
    /// <param name="hObject">要删除的图形对象句柄。</param>
    /// <returns>删除成功返回 true；失败返回 false。</returns>
    [DllImport("gdi32.dll")]
    public static extern bool DeleteObject(nint hObject);

    /// <summary>
    /// 将一幅位图从一个设备场景复制到另一个。
    /// </summary>
    /// <param name="hObject">目标设备上下文环境的句柄。</param>
    /// <param name="XDest">目标矩形左上角的 X 坐标。</param>
    /// <param name="YDest">目标矩形左上角的 Y 坐标。</param>
    /// <param name="WDest">目标矩形的宽度。</param>
    /// <param name="HDest">目标矩形的高度。</param>
    /// <param name="ObjectSource">源设备上下文环境的句柄。</param>
    /// <param name="XSrc">源矩形左上角的 X 坐标。</param>
    /// <param name="YSrc">源矩形左上角的 Y 坐标。</param>
    /// <param name="WSrc">源矩形的宽度。</param>
    /// <param name="HSrc">源矩形的高度。</param>
    /// <param name="Op">光栅操作代码。</param>
    /// <returns>复制成功返回 true；失败返回 false。</returns>
    [DllImport("gdi32.dll")]
    public static extern bool StretchBlt(nint hObject, int XDest, int YDest, int WDest, int HDest, nint ObjectSource, int XSrc, int YSrc, int WSrc, int HSrc, int Op);


    /// <summary>
    /// 设置指定设备上下文的画笔颜色。
    /// </summary>
    /// <param name="hDC">设备上下文句柄。</param>
    /// <param name="color">颜色值（<c>COLORREF</c>，0x00BBGGRR）。</param>
    /// <returns>设置前的画笔颜色。</returns>
    [DllImport("gdi32.dll")]
    public static extern uint SetDCPenColor(nint hDC, uint color);

    /// <summary>
    /// 用当前画笔画一个椭圆，并用当前画刷填充。
    /// </summary>
    /// <param name="hDC">设备上下文句柄。</param>
    /// <param name="left">外接矩形左边 X 坐标。</param>
    /// <param name="top">外接矩形上边 Y 坐标。</param>
    /// <param name="right">外接矩形右边 X 坐标。</param>
    /// <param name="bottom">外接矩形下边 Y 坐标。</param>
    /// <returns>绘制成功返回 true；失败返回 false。</returns>
    [DllImport("gdi32.dll")]
    public static extern bool Ellipse(nint hDC, int left, int top, int right, int bottom);

    /// <summary>
    /// 在指定位置按指定尺寸绘制图标或光标。
    /// </summary>
    /// <param name="hDC">目标设备上下文句柄。</param>
    /// <param name="Left">绘制区域左上角 X 坐标（像素）。</param>
    /// <param name="Top">绘制区域左上角 Y 坐标（像素）。</param>
    /// <param name="hIcon">要绘制的图标或光标句柄。</param>
    /// <param name="Width">绘制宽度（像素）。</param>
    /// <param name="Height">绘制高度（像素）。</param>
    /// <param name="StepIfAniCur">动画光标帧序号；非动画图标传 0。</param>
    /// <param name="BrushForFlickerFreeDraw">用于无闪烁绘制的画刷句柄；无则传 0。</param>
    /// <param name="Flags">绘制方式标志。</param>
    /// <returns>绘制成功返回 true；失败返回 false。</returns>
    [DllImport("user32.dll")]
    public static extern bool DrawIconEx(
    nint hDC,
    int Left,
    int Top,
    nint hIcon,
    int Width,
    int Height,
    int StepIfAniCur,
    nint BrushForFlickerFreeDraw,
    DrawIconExFlags Flags);


    /// <summary>
    /// 销毁图标或光标并释放其占用的资源。
    /// </summary>
    /// <param name="hIcon">要销毁的图标句柄。</param>
    /// <returns>销毁成功返回 true；失败返回 false。</returns>
    [DllImport("user32.dll")]
    public static extern bool DestroyIcon(nint hIcon);


    /// <summary>
    /// 获取系统预定义的 GDI 对象句柄。
    /// </summary>
    /// <param name="fnObject">预定义对象索引。</param>
    /// <returns>对应的 GDI 对象句柄；调用方不应释放。</returns>
    [DllImport("gdi32.dll")]
    public static extern nint GetStockObject(StockObjects fnObject);


    /// <summary>
    /// 获取全局光标信息（位置、可见性与句柄）。
    /// </summary>
    /// <param name="pci">接收光标信息的结构，调用前需设置 <c>cbSize</c>。</param>
    /// <returns>获取成功返回 true；失败返回 false。</returns>
    [DllImport("user32.dll")]
    public static extern bool GetCursorInfo(ref CursorInfo pci);


    /// <summary>
    /// 获取图标或光标的位图与热点信息。
    /// </summary>
    /// <param name="hIcon">图标或光标句柄。</param>
    /// <param name="piconinfo">接收图标信息的结构。</param>
    /// <returns>获取成功返回 true；失败返回 false。</returns>
    [DllImport("user32.dll")]
    public static extern bool GetIconInfo(nint hIcon, out IconInfo piconinfo);


    /// <summary>
    /// 复制一个图标或光标句柄，副本需自行 <c>DestroyIcon</c>。
    /// </summary>
    /// <param name="hIcon">要复制的图标句柄。</param>
    /// <returns>新的图标句柄；失败返回 0。</returns>
    [DllImport("user32.dll")]
    public static extern nint CopyIcon(nint hIcon);
    #endregion
}
