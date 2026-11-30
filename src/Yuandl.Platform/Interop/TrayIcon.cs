// 【模块】src/Yuandl.Platform/Interop/TrayIcon.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Yuandl.Platform.Interop;

/// <summary>
/// 自研托盘图标（Win32 <c>Shell_NotifyIcon</c>）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么自研而不引第三方托盘库</b>：宿主侧不引入任何第三方 UI 组件库；
/// 而 <c>Shell_NotifyIcon</c> 本身是系统 API，包一层即可，成本主要在
/// <c>NOTIFYICONDATA</c> 的正确声明与消息路由上。
/// </para>
/// <para>
/// <b>消息路由</b>：托盘的回调消息发到窗口句柄，因此挂到主窗口的 <c>HwndSource</c> 上，
/// 与全局热键共用同一套机制。回调发生在 UI 线程。
/// </para>
/// <para>
/// <b>图标句柄的生命周期</b>：<c>ExtractIconEx</c> 返回的 HICON 由本类持有，
/// 在 <see cref="Dispose"/> 时 <c>DestroyIcon</c>。不要提前释放 —— 托盘在收到
/// <c>NIM_DELETE</c> 之后仍可能引用该句柄绘制。
/// </para>
/// </remarks>
internal sealed class TrayIcon : IDisposable
{
    /// <summary>
    /// 托盘回调消息（<c>WM_APP + 1</c>，避免与系统消息冲突）。
    /// </summary>
    private const int CallbackMessage = 0x0400 + 1;

    // Shell_NotifyIcon 的 dwMessage
    private const int NIM_ADD = 0x00000000;
    private const int NIM_MODIFY = 0x00000001;
    private const int NIM_DELETE = 0x00000002;

    // NOTIFYICONDATA.uFlags
    private const int NIF_MESSAGE = 0x00000001;
    private const int NIF_ICON = 0x00000002;
    private const int NIF_TIP = 0x00000004;
    private const int NIF_INFO = 0x00000010;

    private const int NIIF_INFO = 0x00000001;

    // 传统回调语义下 lParam 即鼠标消息
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_RBUTTONUP = 0x0205;

    // 菜单标志
    private const uint MF_STRING = 0x00000000;
    private const uint MF_SEPARATOR = 0x00000800;
    private const uint TPM_RIGHTBUTTON = 0x0002;
    private const uint TPM_RETURNCMD = 0x0100;
    private const int WM_NULL = 0x0000;

    private const int CommandShow = 1001;
    private const int CommandHide = 1002;
    private const int CommandExit = 1003;

    private readonly IntPtr _handle;
    private readonly HwndSource _source;
    private readonly int _id = 1;

    private NOTIFYICONDATA _data;
    private IntPtr _iconHandle = IntPtr.Zero;
    private bool _visible;
    private bool _disposed;

    /// <summary>
    /// 构造托盘图标。
    /// </summary>
    /// <param name="source">承载托盘回调消息的窗口消息源。**传应用级的 message-only 窗口**（见 <see cref="MessageWindow"/>），而不是某个可见窗口 —— 否则所有窗口关闭后托盘就收不到消息了。</param>
    /// <param name="tooltip">鼠标悬停时的提示文本。</param>
    public TrayIcon(HwndSource source, string tooltip)
    {
        _source = source;
        _handle = source.Handle;

        if (_handle == IntPtr.Zero)
        {
            throw new InvalidOperationException("The message source has no valid window handle.");
        }

        _source.AddHook(WndProc);

        _iconHandle = LoadAppIconHandle();

        _data = new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _handle,
            uID = _id,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = CallbackMessage,
            hIcon = _iconHandle,
            szTip = Truncate(tooltip, 127),
            szInfo = string.Empty,
            szInfoTitle = string.Empty,
        };
    }

    /// <summary>
    /// 左键单击（含双击）。
    /// </summary>
    public event EventHandler? Activated;

    /// <summary>
    /// 右键菜单的三项文案。
    /// </summary>
    /// <remarks>
    /// 🔴 由调用方按当前界面语言设置（文案的唯一来源在前端词条，
    /// 见 <c>Services/Shell/NativeShellText.cs</c>）；这里的默认值只用于兜底。
    /// 菜单是**每次右键现建**的，所以改字段后下一次右键即生效。
    /// </remarks>
    public string MenuShowText { get; set; } = "Show the main window";

    /// <inheritdoc cref="MenuShowText"/>
    public string MenuHideText { get; set; } = "Hide to the tray";

    /// <inheritdoc cref="MenuShowText"/>
    public string MenuExitText { get; set; } = "Exit";

    /// <summary>
    /// 菜单：显示主窗口。
    /// </summary>
    public event EventHandler? ShowRequested;

    /// <summary>
    /// 菜单：隐藏到托盘。
    /// </summary>
    public event EventHandler? HideRequested;

    /// <summary>
    /// 菜单：退出应用。
    /// </summary>
    public event EventHandler? ExitRequested;

    /// <summary>
    /// 托盘图标当前是否显示。
    /// </summary>
    public bool IsVisible => _visible;

    /// <summary>
    /// 鼠标悬停时的提示文本（界面文案由前端词条推送，宿主不维护文案）。
    /// 图标已显示时立即下发一次 Modify，切换语言即时生效。
    /// </summary>
    public string Tooltip
    {
        get => _data.szTip;
        set
        {
            _data.szTip = Truncate(value, 127);
            if (_visible && !_disposed)
            {
                _data.uFlags = NIF_TIP;
                NativeMethods.Shell_NotifyIcon(NIM_MODIFY, ref _data);
                _data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
            }
        }
    }

    /// <summary>
    /// 添加 / 移除托盘图标。
    /// </summary>
    /// <param name="visible"><see langword="true"/> 添加托盘图标，<see langword="false"/> 移除。</param>
    /// <param name="error">失败时写入 Win32 错误描述；成功为 <c>null</c>。</param>
    /// <returns>操作是否成功；失败时 <paramref name="error"/> 给出 Win32 错误。</returns>
    public bool SetVisible(bool visible, out string? error)
    {
        error = null;

        if (_disposed)
        {
            error = "The tray icon has been disposed";
            return false;
        }

        if (_visible == visible)
        {
            return true;
        }

        bool ok = NativeMethods.Shell_NotifyIcon(visible ? NIM_ADD : NIM_DELETE, ref _data);

        if (!ok)
        {
            int code = Marshal.GetLastWin32Error();
            error = visible
                ? $"Failed to add the tray icon (Win32 error {code})"
                : $"Failed to remove the tray icon (Win32 error {code})";
            return false;
        }

        _visible = visible;
        return true;
    }

    /// <summary>
    /// 弹出一条气泡提示（Windows 通知区域）。
    /// </summary>
    /// <param name="title">气泡标题（超过 63 字符截断）。</param>
    /// <param name="text">气泡正文（超过 255 字符截断）。</param>
    public void ShowBalloon(string title, string text)
    {
        if (_disposed || !_visible)
        {
            return;
        }

        _data.uFlags = NIF_INFO;
        _data.szInfoTitle = Truncate(title, 63);
        _data.szInfo = Truncate(text, 255);
        _data.dwInfoFlags = NIIF_INFO;

        NativeMethods.Shell_NotifyIcon(NIM_MODIFY, ref _data);

        // 还原 uFlags：气泡是"一次性"的，后续 Modify 不应重复弹出
        _data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
        _data.szInfo = string.Empty;
        _data.szInfoTitle = string.Empty;
    }

    /// <summary>
    /// 移除托盘图标、卸掉消息钩子并销毁图标句柄；重复调用无副作用。
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_visible)
        {
            NativeMethods.Shell_NotifyIcon(NIM_DELETE, ref _data);
            _visible = false;
        }

        _source.RemoveHook(WndProc);

        if (_iconHandle != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_iconHandle);
            _iconHandle = IntPtr.Zero;
        }
    }

    /// <summary>
    /// 从本进程 exe 提取**小图标**（16×16，托盘用）。
    /// </summary>
    /// <returns>图标句柄（由本类负责 <c>DestroyIcon</c>）；取不到 exe 路径或 exe 无图标时返回 <see cref="IntPtr.Zero"/>。</returns>
    private static IntPtr LoadAppIconHandle()
    {
        string? exePath = Environment.ProcessPath;

        if (string.IsNullOrEmpty(exePath))
        {
            return IntPtr.Zero;
        }

        // 索引 0 = 第一个图标，即 csproj 的 <ApplicationIcon>
        uint extracted = NativeMethods.ExtractIconEx(exePath, 0, out IntPtr large, out IntPtr small, 1);

        // 大图标用不到，立刻释放；小图标交给托盘
        if (large != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(large);
        }

        return extracted == 0 ? IntPtr.Zero : small;
    }

    /// <summary>
    /// 按上限截断字符串，使其适配 Win32 结构体里的定长字符数组。
    /// </summary>
    /// <param name="value">原始文本（不能为 <c>null</c>）。</param>
    /// <param name="maxLength">保留的最大字符数。</param>
    /// <returns>不超过 <paramref name="maxLength"/> 字符的文本；未超长时原样返回。</returns>
    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    /// <summary>
    /// 托盘窗口过程：把回调消息里的鼠标消息分派给 <see cref="Activated"/> 或右键菜单。
    /// </summary>
    /// <param name="hwnd">收到消息的窗口句柄。</param>
    /// <param name="msg">消息号；非 <see cref="CallbackMessage"/> 时直接放行。</param>
    /// <param name="wParam">消息附带参数（本用途未使用）。</param>
    /// <param name="lParam">低 16 位为鼠标消息号（<c>WM_LBUTTONUP</c> 等）。</param>
    /// <param name="handled">已处理的消息置为 <see langword="true"/>，阻止后续处理。</param>
    /// <returns>恒为 <see cref="IntPtr.Zero"/>（不拦截返回值）。</returns>
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != CallbackMessage)
        {
            return IntPtr.Zero;
        }

        int mouseMessage = lParam.ToInt32() & 0xFFFF;

        switch (mouseMessage)
        {
            case WM_LBUTTONUP:
            case WM_LBUTTONDBLCLK:
                Activated?.Invoke(this, EventArgs.Empty);
                handled = true;
                break;

            case WM_RBUTTONUP:
                ShowContextMenu();
                handled = true;
                break;

            default:
                // 悬停（WM_MOUSEMOVE）等消息不处理：托盘已有 Tooltip，无需自绘
                break;
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// 弹出托盘右键菜单（Win32 原生菜单）。
    /// </summary>
    /// <remarks>
    /// <c>SetForegroundWindow</c> + 事后一条 <c>WM_NULL</c> 是 MSDN 的标准配套做法：
    /// 不做的话菜单在点击别处后不会自动关闭（会"粘"在屏幕上）。
    /// </remarks>
    private void ShowContextMenu()
    {
        IntPtr menu = NativeMethods.CreatePopupMenu();

        if (menu == IntPtr.Zero)
        {
            return;
        }

        try
        {
            NativeMethods.AppendMenu(menu, MF_STRING, CommandShow, MenuShowText);
            NativeMethods.AppendMenu(menu, MF_STRING, CommandHide, MenuHideText);
            NativeMethods.AppendMenu(menu, MF_SEPARATOR, IntPtr.Zero, null);
            NativeMethods.AppendMenu(menu, MF_STRING, CommandExit, MenuExitText);

            if (!NativeMethods.GetCursorPos(out POINT point))
            {
                return;
            }

            NativeMethods.SetForegroundWindow(_handle);

            int command = NativeMethods.TrackPopupMenu(
                menu,
                TPM_RIGHTBUTTON | TPM_RETURNCMD,
                point.X,
                point.Y,
                0,
                _handle,
                IntPtr.Zero);

            NativeMethods.SendMessage(_handle, WM_NULL, IntPtr.Zero, IntPtr.Zero);

            switch (command)
            {
                case CommandShow:
                    ShowRequested?.Invoke(this, EventArgs.Empty);
                    break;
                case CommandHide:
                    HideRequested?.Invoke(this, EventArgs.Empty);
                    break;
                case CommandExit:
                    ExitRequested?.Invoke(this, EventArgs.Empty);
                    break;
            }
        }
        finally
        {
            NativeMethods.DestroyMenu(menu);
        }
    }
}
