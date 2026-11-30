// 【模块】src/Yuandl.Platform/Interop/GlobalHotkeyService.cs
// 【前端入口】经宿主桥接 NativeBridge.Home、NativeBridge 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace Yuandl.Platform.Interop;

/// <summary>
/// 一条全局热键的定义。
/// </summary>
/// <param name="Name">用途标识（如 <c>activate-window</c>），用于前端展示与后续可配置化。</param>
/// <param name="Modifiers">修饰键组合。</param>
/// <param name="Key">主键。</param>
public sealed record GlobalHotkey(string Name, ModifierKeys Modifiers, Key Key)
{
    /// <summary>
    /// 面向用户的文本表示，如 <c>Ctrl + Alt + Y</c>。
    /// </summary>
    public string DisplayText { get; } = BuildDisplayText(Modifiers, Key);

    /// <summary>
    /// 拼出面向用户的组合键文本，顺序固定为 Ctrl / Alt / Shift / Win / 主键。
    /// </summary>
    /// <param name="modifiers">修饰键组合。</param>
    /// <param name="key">主键。</param>
    /// <returns>以 <c> + </c> 连接的显示文本，如 <c>Ctrl + Alt + Y</c>。</returns>
    private static string BuildDisplayText(ModifierKeys modifiers, Key key)
    {
        List<string> parts = [];

        if (modifiers.HasFlag(ModifierKeys.Control))
        {
            parts.Add("Ctrl");
        }

        if (modifiers.HasFlag(ModifierKeys.Alt))
        {
            parts.Add("Alt");
        }

        if (modifiers.HasFlag(ModifierKeys.Shift))
        {
            parts.Add("Shift");
        }

        if (modifiers.HasFlag(ModifierKeys.Windows))
        {
            parts.Add("Win");
        }

        parts.Add(key.ToString());
        return string.Join(" + ", parts);
    }
}

/// <summary>
/// 全局热键服务（Win32 <c>RegisterHotKey</c>）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么必须放在宿主</b>：注册系统级热键需要窗口句柄与 <c>user32.dll</c>，
/// 网页侧完全无法触达 —— 即使页面在前台，也拿不到"其他程序前台时"的按键。
/// </para>
/// <para>
/// <b>生命周期</b>：热键与窗口句柄绑定，必须在窗口句柄创建后（<c>SourceInitialized</c>）
/// 构造，并在窗口关闭时 <see cref="Dispose"/> 注销 —— 否则热键会残留到进程退出，
/// 下次启动注册同一组合时会失败（表现为"热键莫名其妙失效"）。
/// </para>
/// <para>
/// <b>线程</b>：<c>RegisterHotKey</c> 把 <c>WM_HOTKEY</c> 投递到**注册它的那个线程**的消息队列，
/// 因此构造必须发生在 UI 线程。
/// </para>
/// </remarks>
internal sealed class GlobalHotkeyService : IDisposable
{
    /// <summary>
    /// <c>WM_HOTKEY</c> 消息号：热键被按下时投递到注册线程的消息队列。
    /// </summary>
    private const int WmHotkey = 0x0312;

    /// <summary>
    /// Win32: ERROR_HOTKEY_ALREADY_REGISTERED
    /// </summary>
    public const int ErrorHotkeyAlreadyRegistered = 1409;

    // RegisterHotKey 的修饰键位标志
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;

    /// <summary>
    /// 长按不重复触发（工具集的热键都是幂等动作，重复触发只会添乱）。
    /// </summary>
    private const uint ModNoRepeat = 0x4000;

    /// <summary>
    /// 承载热键消息的窗口消息源（应用级 message-only 窗口）。
    /// </summary>
    private readonly HwndSource _source;

    /// <summary>
    /// 已注册热键：Win32 热键 ID → 定义。
    /// </summary>
    private readonly Dictionary<int, GlobalHotkey> _registered = new();

    /// <summary>
    /// 下一个可用的热键 ID（每个 <see cref="HwndSource"/> 内唯一即可）。
    /// </summary>
    private int _nextId = 1;

    /// <summary>
    /// 是否已注销全部热键并摘掉消息钩子。
    /// </summary>
    private bool _disposed;

    /// <summary>
    /// 构造服务。
    /// </summary>
    /// <param name="source">承载热键消息的窗口消息源。**传应用级的 message-only 窗口**（见 <see cref="MessageWindow"/>），而不是某个可见窗口 —— 否则那个窗口关闭后热键就失效了。</param>
    public GlobalHotkeyService(HwndSource source)
    {
        _source = source;
        _source.AddHook(WndProc);
    }

    /// <summary>
    /// 热键被按下（在 UI 线程上触发）。
    /// </summary>
    public event EventHandler<GlobalHotkey>? Pressed;

    /// <summary>
    /// 已成功注册的热键（只读快照）。
    /// </summary>
    public IReadOnlyList<GlobalHotkey> Registered => _registered.Values.ToList();

    /// <summary>
    /// 尝试注册一条热键。
    /// </summary>
    /// <param name="hotkey">要注册的组合键（名字 + 修饰键 + 主键）。</param>
    /// <param name="error">成功时为 <see langword="null"/>；失败时为可直接展示的中文原因（已占用 / Win32 错误码）。</param>
    /// <returns>成功返回 <see langword="true"/>；失败时 <paramref name="error"/> 给出可展示的原因。</returns>
    public bool TryRegister(GlobalHotkey hotkey, out string? error)
    {
        error = null;

        int id = _nextId;

        bool ok = NativeMethods.RegisterHotKey(
            _source.Handle,
            id,
            ToWin32Modifiers(hotkey.Modifiers),
            (uint)KeyInterop.VirtualKeyFromKey(hotkey.Key));

        if (!ok)
        {
            int code = Marshal.GetLastWin32Error();
            error = code == ErrorHotkeyAlreadyRegistered
                ? $"热键 {hotkey.DisplayText} 已被其他程序占用"
                : $"注册热键 {hotkey.DisplayText} 失败（Win32 错误 {code}）";
            return false;
        }

        _registered[id] = hotkey;
        _nextId++;
        return true;
    }

    /// <summary>
    /// 探测某个组合**能不能注册**（只探测，不留下占用）。
    /// </summary>
    /// <param name="hotkey">候选组合。</param>
    /// <param name="error">探测失败时的原因说明（可能被占用，也可能是别的 Win32 错误）。</param>
    /// <returns>Win32 错误码：<c>0</c> = 可以注册（探测用的临时注册已注销）；<c>1409</c>（<see cref="ErrorHotkeyAlreadyRegistered"/>）= 已被别的程序占用；其它码 = 探测本身失败（调用方通常**不阻断**用户操作）。</returns>
    /// <remarks>
    /// <para>
    /// 实现方式：<b>真注册一次再立刻注销</b>。Win32 没有「只查询不占用」的 API ——
    /// <c>RegisterHotKey</c> 返回 <see langword="false"/> 就是唯一的答案。
    /// 成功时立刻 <c>UnregisterHotKey</c>，不留下任何副作用。
    /// </para>
    /// <para>
    /// 🔴 <b>必须在拥有窗口句柄的线程（UI 线程）上调用</b> ——
    /// <c>WM_HOTKEY</c> 投递到注册线程的消息队列（与 <see cref="TryRegister"/> 同一约束）。
    /// </para>
    /// <para>
    /// 🔴 <b>为什么需要它</b>：静态的「系统保留组合名单」只能覆盖 Windows 自己占的键；
    /// 第三方 App 抢占的组合（某个播放器抢了 <c>Ctrl+Alt+K</c>）静态查不出来。
    /// 用户在这类组合上看到的就是「设了却永远没反应」—— 探测一次就能当场拦下。
    /// </para>
    /// </remarks>
    public int ProbeAvailability(GlobalHotkey hotkey, out string? error)
    {
        error = null;

        int id = _nextId;
        bool ok = NativeMethods.RegisterHotKey(
            _source.Handle,
            id,
            ToWin32Modifiers(hotkey.Modifiers),
            (uint)KeyInterop.VirtualKeyFromKey(hotkey.Key));

        if (ok)
        {
            // 探测用的临时注册：立刻放回去，别占着名额影响随后的正式注册
            NativeMethods.UnregisterHotKey(_source.Handle, id);
            _nextId++;
            return 0;
        }

        int code = Marshal.GetLastWin32Error();
        error = code == ErrorHotkeyAlreadyRegistered
            ? $"Hotkey {hotkey.DisplayText} is already occupied by another program"
            : $"Failed to register hotkey {hotkey.DisplayText} (Win32 error {code})";
        return code;
    }

    /// <summary>
    /// 按用途标识注销一条热键。
    /// </summary>
    /// <remarks>
    /// 卡片热键（<c>Services/Home/NavigationCardHotkeys</c>）会随库里数据**重建**：
    /// 先按名注销旧组合、再注册新组合。没有本方法就得把整个服务释放重建，
    /// 连「激活窗口」那条固定热键也会一起丢。
    /// </remarks>
    /// <param name="name">热键的用途标识（构造 <see cref="GlobalHotkey"/> 时给的 <c>Name</c>）。</param>
    /// <returns>确实注销了一条返回 <see langword="true"/>；名字不存在返回 <see langword="false"/>。</returns>
    public bool TryUnregister(string name)
    {
        int id = 0;
        foreach (KeyValuePair<int, GlobalHotkey> pair in _registered)
        {
            if (pair.Value.Name == name)
            {
                id = pair.Key;
                break;
            }
        }

        if (id == 0)
        {
            return false;
        }

        NativeMethods.UnregisterHotKey(_source.Handle, id);
        _ = _registered.Remove(id);
        return true;
    }

    /// <summary>
    /// 注销全部热键并摘掉消息钩子；重复调用无副作用。
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        foreach (int id in _registered.Keys)
        {
            NativeMethods.UnregisterHotKey(_source.Handle, id);
        }

        _registered.Clear();
        _source.RemoveHook(WndProc);
    }

    /// <summary>
    /// 把 WPF 修饰键转成 <c>RegisterHotKey</c> 的位标志，并固定带上「长按不重复」。
    /// </summary>
    /// <param name="modifiers">WPF 修饰键组合。</param>
    /// <returns>可直接传给 <c>RegisterHotKey</c> 的 <c>fsModifiers</c> 位组合。</returns>
    private static uint ToWin32Modifiers(ModifierKeys modifiers)
    {
        uint result = ModNoRepeat;

        if (modifiers.HasFlag(ModifierKeys.Alt))
        {
            result |= ModAlt;
        }

        if (modifiers.HasFlag(ModifierKeys.Control))
        {
            result |= ModControl;
        }

        if (modifiers.HasFlag(ModifierKeys.Shift))
        {
            result |= ModShift;
        }

        if (modifiers.HasFlag(ModifierKeys.Windows))
        {
            result |= ModWin;
        }

        return result;
    }

    /// <summary>
    /// 窗口消息钩子：命中已注册的热键 ID 时触发 <see cref="Pressed"/> 并标记已处理。
    /// </summary>
    /// <param name="hwnd">消息目标窗口句柄。</param>
    /// <param name="msg">消息号。</param>
    /// <param name="wParam">热键 ID（<c>WM_HOTKEY</c> 时有效）。</param>
    /// <param name="lParam">修饰键与虚拟键编码。</param>
    /// <param name="handled">置 <c>true</c> 表示消息已消费。</param>
    /// <returns>钩子约定恒返回 <see cref="IntPtr.Zero"/>。</returns>
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && _registered.TryGetValue(wParam.ToInt32(), out GlobalHotkey? hotkey))
        {
            Pressed?.Invoke(this, hotkey);
            handled = true;
        }

        return IntPtr.Zero;
    }
}
