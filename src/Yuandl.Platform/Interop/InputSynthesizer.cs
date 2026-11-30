// 【模块】src/Yuandl.Platform/Interop/InputSynthesizer.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Runtime.InteropServices;

namespace Yuandl.Platform.Interop;

/// <summary>
/// 合成鼠标/键盘输入 —— MouseKeyPage 的「回放」能力。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么必须在宿主</b>：WebView2 页面里的 JS 只能派发 DOM 事件，触不到其它进程的
/// 窗口；真实回放要调 <c>SendInput</c>，这是浏览器沙箱之外的能力。
/// </para>
/// <para>
/// 🔴 <b>坐标必须是绝对归一化值</b>：<c>MOUSEEVENTF_ABSOLUTE</c> 要求 <c>dx/dy</c> 落在
/// <c>0..65535</c>，<b>不是</b>像素；直接传像素会让光标跑到屏幕左上角。
/// 换算：<c>dx = x * 65535 / (screenW - 1)</c>。脚本里记的是物理像素，
/// 故这里先按主显示器尺寸归一化。
/// </para>
/// <para>
/// 🔴 <b><c>INPUT</c> 是 union</b>（见 <see cref="INPUT"/> 的注释）：
/// 结构体尺寸错了 <c>SendInput</c> 会静默返回 0，表现为"点了执行但毫无反应"。
/// </para>
/// <para>
/// <b>UIPI 限制</b>：若目标窗口是管理员权限而本进程不是，注入会被系统丢弃
/// （<c>SendInput</c> 返回 0）。这是 Windows 的既有安全边界，无法绕过，
/// 调用方据返回的事件数判断并提示用户"以管理员身份运行"。
/// </para>
/// </remarks>
internal static class InputSynthesizer
{
    private const uint InputMouse = 0;
    private const uint InputKeyboard = 1;

    private const uint MouseeventfMove = 0x0001;
    private const uint MouseeventfLeftdown = 0x0002;
    private const uint MouseeventfLeftup = 0x0004;
    private const uint MouseeventfRightdown = 0x0008;
    private const uint MouseeventfRightup = 0x0010;
    private const uint MouseeventfMiddledown = 0x0020;
    private const uint MouseeventfMiddleup = 0x0040;
    private const uint MouseeventfWheel = 0x0800;
    private const uint MouseeventfAbsolute = 0x8000;

    private const uint KeyeventfKeyup = 0x0002;

    /// <summary>
    /// <see cref="INPUT"/> 的字节数（64 位下为 40），作为 <c>SendInput</c> 的 cbSize 参数。
    /// </summary>
    private static int InputSize => Marshal.SizeOf<INPUT>();

    /// <summary>
    /// 把物理像素坐标归一化成 <c>0..65535</c>。
    /// </summary>
    /// <param name="x">物理像素 X，可为负（多显示器左侧屏）。</param>
    /// <param name="y">物理像素 Y，可为负（多显示器上方屏）。</param>
    /// <returns>归一化后的 <c>dx/dy</c>，已夹取到 <c>0..65535</c>。</returns>
    private static (int dx, int dy) ToAbsolute(int x, int y)
    {
        int screenW = NativeMethods.GetSystemMetrics(NativeMethods.SmCxScreen);
        int screenH = NativeMethods.GetSystemMetrics(NativeMethods.SmCyScreen);

        // 除数为 0 只可能出现在"无显示器"的异常会话里；退化为 1 避免崩溃
        int dx = screenW > 1 ? (int)Math.Round(x * 65535.0 / (screenW - 1)) : 0;
        int dy = screenH > 1 ? (int)Math.Round(y * 65535.0 / (screenH - 1)) : 0;
        return (Math.Clamp(dx, 0, 65535), Math.Clamp(dy, 0, 65535));
    }

    /// <summary>
    /// 把光标移到物理像素坐标（用于"移动到目标再按键"的可靠点击）。
    /// </summary>
    /// <param name="x">目标物理像素 X。</param>
    /// <param name="y">目标物理像素 Y。</param>
    public static void MoveTo(int x, int y) => NativeMethods.SetCursorPos(x, y);

    /// <summary>
    /// 在指定位置按下或抬起某个鼠标键（含滚轮）。
    /// </summary>
    /// <param name="button">左/右/中/滚轮（大小写不敏感，取自脚本第二列）。</param>
    /// <param name="down"><see langword="true"/> = 按下，<see langword="false"/> = 抬起。</param>
    /// <param name="delta">滚轮增量（仅 Wheel 有效）。</param>
    /// <param name="x">目标物理像素 X。</param>
    /// <param name="y">目标物理像素 Y。</param>
    /// <returns>实际注入的事件数（0 表示被 UIPI 拦截）。</returns>
    public static uint Mouse(string button, bool down, int delta, int x, int y)
    {
        (int dx, int dy) = ToAbsolute(x, y);
        uint flag = button.Trim().ToLowerInvariant() switch
        {
            "left" => down ? MouseeventfLeftdown : MouseeventfLeftup,
            "right" => down ? MouseeventfRightdown : MouseeventfRightup,
            "middle" => down ? MouseeventfMiddledown : MouseeventfMiddleup,
            "wheel" => MouseeventfWheel,
            _ => 0,
        };

        if (flag == 0)
        {
            return 0;
        }

        // 滚轮事件本身就是"一次动作"，没有按下/抬起之分；向下滚是负增量
        if (flag == MouseeventfWheel)
        {
            if (!down)
            {
                return 0;
            }
        }

        INPUT[] inputs =
        [
            new INPUT
            {
                type = InputMouse,
                mi = new MOUSEINPUT
                {
                    dx = dx,
                    dy = dy,
                    mouseData = flag == MouseeventfWheel ? unchecked((uint)delta) : 0,
                    // 滚轮也带上 MOVE|ABSOLUTE，先把光标放到目标位置再滚，符合"在哪儿滚"的直觉
                    dwFlags = flag == MouseeventfWheel
                        ? flag | MouseeventfMove | MouseeventfAbsolute
                        : flag | MouseeventfMove | MouseeventfAbsolute,
                },
            },
        ];

        return NativeMethods.SendInput(1, inputs, InputSize);
    }

    /// <summary>
    /// 按下或抬起一组虚拟键码。
    /// </summary>
    /// <param name="virtualKeys">虚拟键码集合（脚本解析后传入）。</param>
    /// <param name="down"><see langword="true"/> = 按下，<see langword="false"/> = 抬起。</param>
    /// <returns>实际注入的事件数。</returns>
    /// <remarks>
    /// 抬起时**逆序**释放：组合键（如 Ctrl+C）按下是 Ctrl→C，抬起若也 Ctrl→C，
    /// 中间的 C 会在 Ctrl 已松开的瞬间变成裸 "c"。逆序是合成输入的通行做法。
    /// </remarks>
    public static uint Keyboard(IReadOnlyList<ushort> virtualKeys, bool down)
    {
        if (virtualKeys.Count == 0)
        {
            return 0;
        }

        IEnumerable<ushort> order = down ? virtualKeys : virtualKeys.Reverse();
        INPUT[] inputs = order
            .Select(vk => new INPUT
            {
                type = InputKeyboard,
                ki = new KEYBDINPUT
                {
                    wVk = vk,
                    wScan = 0,
                    dwFlags = down ? 0 : KeyeventfKeyup,
                    time = 0,
                    dwExtraInfo = UIntPtr.Zero,
                },
            })
            .ToArray();

        return NativeMethods.SendInput((uint)inputs.Length, inputs, InputSize);
    }

    /// <summary>
    /// 收尾兜底：把可能"卡住"的修饰键（Shift/Ctrl/Alt/Win）全部抬起。
    /// </summary>
    /// <remarks>
    /// 回放中途被取消时，脚本可能停在"按下 Ctrl 但还没抬起"。若不补抬，
    /// 用户的键盘会持续处于按下态（表现为"打字全变大写/全是快捷键"），
    /// 只能靠再按一次该键恢复 —— 这是回放类工具必须做的清理。
    /// </remarks>
    public static void ReleaseModifiers()
    {
        ushort[] modifiers = [0x10 /* SHIFT */, 0x11 /* CONTROL */, 0x12 /* MENU */, 0x5B /* LWIN */, 0x5C /* RWIN */];
        Keyboard(modifiers, down: false);
    }
}
