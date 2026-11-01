// 【模块】Yuandl.Platform/Windows/Win32Api.WindowSpy.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Runtime.InteropServices;
using System.Text;

namespace Yuandl.Platform.Windows;

/// <summary>
/// <see cref="Win32Api"/> 的窗口探测补充（#49 Spy++ 简版）。
/// </summary>
/// <remarks>
/// <para>
/// 主文件已经覆盖了 <c>EnumWindows</c> / <c>EnumChildWindows</c> / <c>GetClassName</c> /
/// <c>GetWindowRect</c> / <c>WindowFromPoint</c> 这些核心调用；这里只补「从子窗口往上看」
/// 需要的三个：父/根祖先、Owner、控件 Id。
/// </para>
/// <para>
/// 🔴 <b>为什么区分 Owner 与 Parent</b>：Owner 是「谁拥有我」（模态对话框 VS 主窗口），
/// Parent 是「谁是我的容器」。Spy++ 两个都列，排查「这个弹窗是谁拉起来的」看的是
/// Owner，看布局层级看的是 Parent —— 混为一谈会得出完全错误的结论。
/// </para>
/// </remarks>
public partial class Win32Api
{
    /// <summary>
    /// 取窗口的父窗口（子窗口 → 容器；顶层窗口恒为 <see cref="nint.Zero"/>）。
    /// </summary>
    /// <param name="hWnd">窗口句柄。</param>
    /// <returns>父窗口句柄；无父窗口时为 <see cref="nint.Zero"/>。</returns>
    [DllImport("user32.dll")]
    public static extern nint GetParent(nint hWnd);

    /// <summary>
    /// 取窗口的祖先。
    /// </summary>
    /// <param name="hWnd">窗口句柄。</param>
    /// <param name="gaFlags">祖先类型：<c>1</c> = 父、<c>2</c> = 根（顶层窗口）、<c>3</c> = 根 Owner。</param>
    /// <returns>祖先窗口句柄；不存在时为 <see cref="nint.Zero"/>。</returns>
    [DllImport("user32.dll")]
    public static extern nint GetAncestor(nint hWnd, uint gaFlags);

    /// <summary>
    /// 取窗口的 Owner（模态对话框 / 工具窗口的「属主」）。
    /// </summary>
    /// <param name="hWnd">窗口句柄。</param>
    /// <returns>Owner 句柄；无 Owner 时为 <see cref="nint.Zero"/>。</returns>
    /// <remarks>
    /// 🔴 复用主文件已有的 <c>GetWindow(hWnd, GW_OWNER)</c>，**不要**另写一个
    /// <c>EntryPoint="GetWindow"</c> 的单参数版本 —— 原生函数要两个参数，
    /// 少传一个会让调用栈失衡（表现为随机的访问冲突，无堆栈可查）。
    /// </remarks>
    public static nint GetWindowOwner(nint hWnd) => GetWindow(hWnd, GetWindowCommands.GW_OWNER);

    /// <summary>
    /// 判断窗口是否被禁用（<c>WS_DISABLED</c> 由 <see cref="IsWindowEnabled"/> 直接从系统取，更准）。
    /// </summary>
    /// <param name="hWnd">窗口句柄。</param>
    /// <returns>窗口可交互时 <see langword="true"/>。</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindowEnabled(nint hWnd);

    /// <summary>
    /// 取窗口标题（失败/无标题返回空串，永不返回 <see langword="null"/>）。
    /// </summary>
    /// <param name="hWnd">窗口句柄。</param>
    /// <returns>标题文本。</returns>
    /// <remarks>
    /// 包一层是为了统一「先问长度再取」的两段式调用：某些 Electron 窗口的标题长度
    /// 会在两次调用之间变化，固定 512 缓冲比 <c>GetWindowTextLength</c> 更稳。
    /// </remarks>
    public static string SafeGetWindowText(nint hWnd)
    {
        var buffer = new StringBuilder(512);
        _ = GetWindowText(hWnd, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    /// <summary>
    /// 取窗口类名（失败返回空串）。
    /// </summary>
    /// <param name="hWnd">窗口句柄。</param>
    /// <returns>类名。</returns>
    public static string SafeGetClassName(nint hWnd)
    {
        var buffer = new StringBuilder(256);
        _ = GetClassName(hWnd, buffer, buffer.Capacity);
        return buffer.ToString();
    }
}
