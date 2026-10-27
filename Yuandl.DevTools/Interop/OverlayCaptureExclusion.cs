using System.Windows;
using System.Windows.Interop;
using Yuandl.DevTools.Web;

namespace Yuandl.DevTools.Interop;

/// <summary>
/// 把取色浮窗从"屏幕捕获"里排除掉。
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <b>不这么做，放大镜就是废的</b>：它正对着光标抓屏，而它自己就画在光标上 ——
/// 抓出来的图像里含它自己（见 README §6.52 的 F6）。
/// </para>
/// <para>
/// <c>WDA_EXCLUDEFROMCAPTURE</c> 的效果是"屏幕上照常显示，但任何屏幕捕获都拍不到"，
/// 正是覆盖层需要的语义。Windows 10 2004 之前的系统不支持，调用会失败 ——
/// 此时只降级（图像里可能带上浮窗自身），不影响取色可用性。
/// </para>
/// </remarks>
internal static class OverlayCaptureExclusion
{
    /// <summary>
    /// <c>WDA_EXCLUDEFROMCAPTURE</c>
    /// </summary>
    private const uint ExcludeFromCapture = 0x11;

    /// <summary>
    /// 对窗口生效（幂等；窗口句柄尚未创建时返回 <see langword="false"/>）。
    /// </summary>
    public static bool Apply(Window window)
    {
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        bool ok = NativeMethods.SetWindowDisplayAffinity(handle, ExcludeFromCapture);
        if (!ok)
        {
            StartupDiagnostics.Write(
                "[取色] 无法把浮窗从屏幕捕获中排除（需要 Windows 10 2004+）；放大镜可能拍到自己");
        }

        return ok;
    }
}
