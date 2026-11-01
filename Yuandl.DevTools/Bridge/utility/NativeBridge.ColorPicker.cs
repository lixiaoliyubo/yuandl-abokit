// 【宿主桥接】Yuandl.DevTools/Bridge/utility/NativeBridge.ColorPicker.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Windows.Threading;
using Yuandl.Platform.Interop;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— 屏幕取色（§6.52）。
/// </summary>
/// <remarks>
/// <para>
/// 与前面几十个页面不同，取色**必须**由宿主提供：它要装全局鼠标钩子、直接读屏幕像素、
/// 改系统光标，还要在没有焦点的情况下把浮窗盖在别的窗口之上 —— 这些全是浏览器沙箱之外的能力。
/// 页面能做的是"把取到的颜色管好"（历史、14 种格式、导出），那部分按搬运判据留在前端。
/// </para>
/// <para>
/// 🔴 <b>线程</b>：这里的三个方法都会创建/操作 WPF 窗口与全局钩子，必须在 UI 线程执行；
/// 而宿主对象方法由 WebView2 在线程池线程上调用，因此统一用
/// <see cref="Dispatcher.InvokeAsync{TResult}(System.Func{TResult})"/> 切回去。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    private ColorPickerSession? _colorPickerSession;

    /// <summary>
    /// 取色会话（懒建；窗口与钩子随会话复用，不做反复创建销毁）。
    /// </summary>
    private ColorPickerSession ColorPicker =>
        _colorPickerSession ??= new ColorPickerSession(_dispatcher, _eventHub);

    /// <summary>
    /// 开始屏幕取色。失败（装不上全局钩子）时回 <c>ok:false</c>，由页面提示。
    /// </summary>
    /// <returns><c>{ active: true }</c> 的成功 JSON；装不上钩子时为 <c>ok:false</c> 且带错误码 <c>ColorPickerUnavailable</c>。</returns>
    public Task<string> StartColorPicker() =>
        _dispatcher.InvokeAsync(() =>
            ColorPicker.Start()
                ? BridgeResult.OkJson(new { active = true })
                : BridgeResult.FailJson("ColorPickerUnavailable", string.Empty, "pages.host.errors.ColorPickerUnavailable")).Task;

    /// <summary>
    /// 取消屏幕取色（页面卸载、用户导航离开等）。
    /// </summary>
    /// <returns>恒为 <c>ok:true</c> 的 JSON，<c>active</c> 恒为 <c>false</c>，<c>ended</c> 表示是否确有会话被结束。</returns>
    /// <remarks>
    /// 幂等：没有进行中的会话时同样回 <c>ok:true</c>（<c>active:false</c>），
    /// 免得前端在"离开页面"这类清理路径上还要判错误分支。
    /// </remarks>
    public Task<string> CancelColorPicker() =>
        _dispatcher.InvokeAsync(() =>
        {
            bool ended = ColorPicker.Cancel();
            return BridgeResult.OkJson(new { active = false, ended });
        }).Task;

    /// <summary>
    /// 回填取色浮窗的文案（十六进制值 + 中文色名）。
    /// </summary>
    /// <param name="hex">十六进制色值文本（如 <c>#A1B2C3</c>），为空时浮窗保持原样。</param>
    /// <param name="name">颜色的中文名称（如「雾霾蓝」），为空时只显示色值。</param>
    /// <returns><c>{ applied: true }</c> 表示浮窗仍在显示并已更新；会话已结束时为 <c>applied:false</c>。</returns>
    /// <remarks>
    /// 由前端在收到 <c>colorpicker.color</c> 后调用：格式化与颜色命名属纯逻辑，
    /// 按本工程的搬运判据归前端；宿主只把接到的文本画出来。
    /// 会话已结束或文案为空时静默忽略 —— 这是"尽力而为"的显示增强，不该产生错误分支。
    /// </remarks>
    public Task<string> UpdatePickerOverlay(string hex, string name) =>
        _dispatcher.InvokeAsync(() =>
        {
            ColorPicker.ApplyOverlayText(hex, name);
            return BridgeResult.OkJson(new { applied = ColorPicker.IsActive });
        }).Task;

    /// <summary>
    /// 宿主侧主动取消取色（隐藏到托盘等场景）。
    /// </summary>
    /// <remarks>
    /// 与前端调 <see cref="CancelColorPicker"/> 等价：同样会回推 <c>colorpicker.cancel</c>，
    /// 页面因此能把"取色"按钮恢复成可用态，不会卡在"一直转圈"。
    /// </remarks>
    internal void CancelColorPickerIfActive() => _colorPickerSession?.Cancel();

    /// <summary>
    /// 应用退出前的兜底收尾：卸钩子、还原系统光标、收浮窗。
    /// </summary>
    /// <remarks>
    /// 🔴 取色会**持久化修改**用户的光标设置，所以退出路径必须显式还原 ——
    /// 依赖 GC/终结器是来不及的（进程都退了）。
    /// </remarks>
    internal void ShutdownColorPicker()
    {
        if (_colorPickerSession is null)
        {
            return;
        }

        _colorPickerSession.Dispose();
        _colorPickerSession = null;
    }
}
