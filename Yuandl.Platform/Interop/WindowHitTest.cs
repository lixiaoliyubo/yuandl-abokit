// 【模块】Yuandl.Platform/Interop/WindowHitTest.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Windows;
using System.Windows.Interop;

namespace Yuandl.Platform.Interop;

/// <summary>
/// 窗口「鼠标穿透」开关（<c>WS_EX_TRANSPARENT</c>）。
/// </summary>
/// <remarks>
/// <para>
/// <b>用途</b>：GIF 录制开始后，选区覆盖层铺满整个虚拟桌面。若不打开穿透，
/// 用户点什么都只会点到覆盖层上 —— 想录「打开某个菜单」这类画面就完全做不到。
/// 开始录制时把覆盖层设成穿透，鼠标事件就会穿到下面的真实窗口，
/// 而覆盖层自己**照常绘制**（<c>WS_EX_TRANSPARENT</c> 只影响命中测试，不影响绘制）。
/// </para>
/// <para>
/// 🔴 <b>为什么不是把窗口隐藏掉</b>：隐藏了就连"正在录哪个区域"的红框都看不见了；
/// 而红框本身因为 <see cref="OverlayCaptureExclusion"/> 的存在不会被录进画面 ——
/// 既可以看见，又不会污染成品。
/// </para>
/// <para>
/// ⚠️ <c>WS_EX_TRANSPARENT</c> 只在**分层窗口**（<c>WS_EX_LAYERED</c>，即 WPF 的
/// <c>AllowsTransparency="True"</c>）上表现稳定：非分层窗口下它只影响同级重绘顺序，
/// 鼠标照样会被窗口吃掉。本类会先确认分层位已置位，否则拒绝改动。
/// </para>
/// </remarks>
internal static class WindowHitTest
{
    /// <summary>
    /// <c>GWL_EXSTYLE</c>：扩展窗口样式的索引。
    /// </summary>
    private const int GwlExStyle = -20;
    /// <summary>
    /// <c>WS_EX_LAYERED</c>：分层窗口标志位，穿透样式生效的前提。
    /// </summary>
    private const long WsExLayered = 0x00080000L;
    /// <summary>
    /// <c>WS_EX_TRANSPARENT</c>：命中测试透明标志位（鼠标事件穿透到下层窗口）。
    /// </summary>
    private const long WsExTransparent = 0x00000020L;

    /// <summary>
    /// 打开/关闭鼠标穿透。<paramref name="on"/> 为 <see langword="true"/> 时事件穿透到下层窗口。
    /// </summary>
    /// <param name="window">目标 WPF 窗口，须已创建句柄且为分层窗口。</param>
    /// <param name="on"><c>true</c> 开启穿透，<c>false</c> 关闭穿透。</param>
    /// <returns>是否成功（句柄未就绪 / 非分层窗口时返回 <see langword="false"/>）。</returns>
    public static bool SetClickThrough(Window window, bool on)
    {
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        long exStyle = NativeMethods.GetWindowLongPtr(handle, GwlExStyle).ToInt64();
        if ((exStyle & WsExLayered) == 0)
        {
            // AllowsTransparency=False 的窗口不该走这条路 —— 与其改出一个"看起来生效、
            // 实际偶尔吃掉点击"的中间状态，不如直接说不支持。
            return false;
        }

        long updated = on
            ? exStyle | WsExTransparent
            : exStyle & ~WsExTransparent;

        if (updated == exStyle)
        {
            return true;
        }

        NativeMethods.SetWindowLongPtr(handle, GwlExStyle, (IntPtr)updated);
        return true;
    }
}
