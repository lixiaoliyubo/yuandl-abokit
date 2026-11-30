// 【模块】src/Yuandl.Platform/Interop/MessageWindow.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Windows.Interop;

namespace Yuandl.Platform.Interop;

/// <summary>
/// 应用级 message-only 窗口。
/// </summary>
/// <remarks>
/// <para>
/// <b>用途</b>：承载**与可见窗口无关**的系统级能力 —— 全局热键、托盘图标回调。
/// 它们的消息必须有个 HWND 来接收，但**不应绑定到某个具体窗口**：
/// 否则那个窗口一关，热键就失效、托盘也收不到消息（多窗口下更明显）。
/// </para>
/// <para>
/// <c>ParentWindow = HWND_MESSAGE (-3)</c> 使其成为"消息专用窗口"：
/// 不可见、不出现在任务栏与 Alt+Tab，但能正常收发消息。
/// </para>
/// <para>
/// <b>线程</b>：<see cref="HwndSource"/> 必须在 UI 线程创建（本类在 <c>App.OnStartup</c> 中构造）。
/// </para>
/// </remarks>
internal sealed class MessageWindow : IDisposable
{
    /// <summary>
    /// HWND_MESSAGE —— 消息专用窗口的固定父句柄。
    /// </summary>
    private static readonly IntPtr HwndMessage = new(-3);

    private readonly HwndSource _source;

    public MessageWindow(string title)
    {
        HwndSourceParameters parameters = new(title)
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,

            // 无边框、不可见：仅用于收消息
            WindowStyle = 0,
            ExtendedWindowStyle = 0,
            ParentWindow = HwndMessage,
        };

        _source = new HwndSource(parameters);
    }

    /// <summary>
    /// 供 Win32 API（<c>RegisterHotKey</c> / <c>Shell_NotifyIcon</c>）使用的窗口句柄。
    /// </summary>
    public IntPtr Handle => _source.Handle;

    /// <summary>
    /// WPF 消息源，交给热键 / 托盘服务挂消息钩子。
    /// </summary>
    public HwndSource Source => _source;

    public void Dispose() => _source.Dispose();
}
