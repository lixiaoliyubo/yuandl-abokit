// 【宿主桥接】Yuandl.DevTools/Bridge/system/NativeBridge.MouseKey.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Yuandl.Services.Desktop.MouseKey;
using Yuandl.DevTools.Web;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 键鼠录制 / 回放（MouseKeyPage）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么全在宿主</b>：录制靠 <c>WH_MOUSE_LL</c> / <c>WH_KEYBOARD_LL</c> 两个全局低层钩子
/// （用户操作的是**别的窗口**，主窗口已隐藏，页面收不到任何消息）；回放靠 <c>SendInput</c>
/// 注入系统级输入。两者都是浏览器沙箱之外的能力 —— 与取色（§6.52）同属一类。
/// </para>
/// <para>
/// <b>为什么不是"一次调用同步跑完"</b>：录制要等用户手工操作（可能几分钟），
/// 回放带倒计时和 <c>Task.Delay</c> 节流（同样动辄数十秒）。所以四个动作都**立即返回**，
/// 过程/终态走消息回推：<c>mousekey.progress</c> / <c>mousekey.done</c>。
/// </para>
/// <para>
/// 🔴 <b>线程</b>：钩子必须在 UI 线程安装（低层钩子要求安装线程泵消息）；
/// 而回放**必须**在后台线程跑 —— 里面的 <c>Thread.Sleep</c> 式节流放 UI 线程会
/// 把界面连同钩子一起冻结。
/// </para>
/// <para>
/// <b>脚本列表本身留在前端</b>：增删改查走 <c>Mock_Acttion</c> 表的泛型 CRUD（<c>data</c> 域），
/// 宿主只负责"把用户的操作录成文本"和"把文本注入回去"。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 键鼠会话实例；<c>null</c> 表示尚未建立（首次使用时由 <see cref="MouseKey"/> 懒建）。
    /// </summary>
    private MouseKeySession? _mouseKeySession;

    /// <summary>
    /// 键鼠会话（懒建；钩子随会话复用，不做反复创建销毁）。
    /// </summary>
    private MouseKeySession MouseKey =>
        _mouseKeySession ??= new MouseKeySession(_dispatcher, _eventHub);

    // 录制

    /// <summary>
    /// 开始录制。
    /// </summary>
    /// <param name="recordKeyboard"><c>"true"</c> / <c>"false"</c>（桥接参数只收字符串）。</param>
    /// <param name="recordMouse">同上。</param>
    /// <param name="hideWindow">同上；为真时把宿主窗口最小化，避免录到自己的界面。</param>
    /// <returns><c>{ recording = true }</c> 的 JSON；钩子安装失败时为 <c>MouseKeyHookUnavailable</c> 失败 JSON。</returns>
    /// <remarks>
    /// 失败（装不上钩子，通常被安全软件拦截）时回 <c>ok:false</c>，由页面提示。
    /// 此时**不会**置"录制中"状态，页面据此把按钮复原。
    /// </remarks>
    public Task<string> StartMouseKeyRecord(string recordKeyboard, string recordMouse, string hideWindow)
    {
        bool keyboard = ParseBool(recordKeyboard, fallback: true);
        bool mouse = ParseBool(recordMouse, fallback: true);
        bool hide = ParseBool(hideWindow, fallback: true);

        return _dispatcher.InvokeAsync(() =>
        {
            (bool ok, string? problem) = MouseKey.StartRecording(keyboard, mouse);
            if (!ok)
            {
                return BridgeResult.FailJson("MouseKeyHookUnavailable", string.Empty, "pages.host.errors.MouseKeyHookUnavailable");
            }

            // "隐藏当前窗口"语义：这里是宿主自己的窗口，按最小化实现。
            // 放在钩子装好之后：万一装钩子失败，窗口不会莫名其妙地缩下去。
            if (hide)
            {
                _window.SetMinimized(true);
            }

            return BridgeResult.OkJson(new { recording = true });
        }).Task;
    }

    /// <summary>
    /// 停止录制并把累积的脚本文本回给前端。
    /// </summary>
    /// <param name="restoreWindow">是否把窗口从最小化恢复（与开始时的"隐藏当前窗口"配对）。</param>
    /// <returns><c>{ recording = false, script, wasRecording }</c> 的 JSON，<c>script</c> 为录制出的脚本文本（未录制时为空串）。</returns>
    /// <remarks>
    /// 幂等：未在录制时回空串，不报错 —— 页面卸载 / 关窗等清理路径不该产生错误分支。
    /// </remarks>
    public Task<string> StopMouseKeyRecord(string restoreWindow) =>
        _dispatcher.InvokeAsync(() =>
        {
            bool wasRecording = MouseKey.IsRecording;
            string script = MouseKey.StopRecording();

            if (ParseBool(restoreWindow, fallback: true) && wasRecording)
            {
                _window.SetMinimized(false);
            }

            return BridgeResult.OkJson(new { recording = false, script, wasRecording });
        }).Task;

    // 回放

    /// <summary>
    /// 回放脚本。
    /// </summary>
    /// <param name="script">脚本文本（逐行，格式见 <see cref="MockScriptFormat"/>）。</param>
    /// <param name="count">循环次数（<c>&lt;1</c> 视为 1）。</param>
    /// <param name="startSeconds">开始前倒计时秒数（<c>&lt;0</c> 视为 0）。</param>
    /// <returns><c>{ playing = true }</c> 的 JSON；脚本为空 / 已有回放在跑时为失败 JSON。</returns>
    /// <remarks>
    /// 🔴 回放体整段丢到**后台线程**：<see cref="MouseKeySession.PlayAsync"/> 里是同步节流
    /// （每条 200ms + 每次按键 100ms），放 UI 线程会把界面冻住。
    /// 返回后进度与终态经 <c>mousekey.progress</c> / <c>mousekey.done</c> 回推。
    /// </remarks>
    public Task<string> PlayMouseKeyScript(string script, string count, string startSeconds)
    {
        if (string.IsNullOrWhiteSpace(script))
        {
            return Task.FromResult(BridgeResult.FailJson("EmptyScript", string.Empty, "pages.host.errors.EmptyScript"));
        }

        if (!int.TryParse(count, out int loops))
        {
            loops = 1;
        }

        if (!int.TryParse(startSeconds, out int countdown))
        {
            countdown = 0;
        }

        MouseKeySession session = MouseKey;
        if (session.IsPlaying)
        {
            return Task.FromResult(BridgeResult.FailJson("Busy", string.Empty, "pages.host.errors.Busy"));
        }

        _ = Task.Run(() => session.PlayAsync(script, loops, countdown, session.PlaybackToken));

        return Task.FromResult(BridgeResult.OkJson(new { playing = true }));
    }

    /// <summary>
    /// 取消正在进行的回放（幂等）。
    /// </summary>
    /// <returns><c>{ canceled = true }</c> 的 JSON；无论当时是否真在回放都回成功。</returns>
    /// <remarks>
    /// 取消**不会**回 <c>mousekey.done</c>（<c>OperationCanceledException</c> 被当作常态路径吞掉），
    /// 页面自己把"执行中"状态收掉即可。
    /// </remarks>
    public Task<string> CancelMouseKeyPlayback() =>
        _dispatcher.InvokeAsync(() =>
        {
            MouseKey.CancelPlayback();
            return BridgeResult.OkJson(new { canceled = true });
        }).Task;

    /// <summary>
    /// 取当前会话快照（页面挂载时对齐界面用）。
    /// </summary>
    /// <returns><c>{ recording, playing }</c> 的 JSON，表示当前是否正在录制 / 回放。</returns>
    /// <remarks>
    /// 页面切走再回来时组件是**重建**的，而会话是应用级单例 —— 不查一次的话，
    /// 界面会显示"空闲"而实际上录制/回放仍在跑。
    /// </remarks>
    public Task<string> MouseKeyState() =>
        _dispatcher.InvokeAsync(() =>
            BridgeResult.OkJson(new
            {
                recording = MouseKey.IsRecording,
                playing = MouseKey.IsPlaying,
            })).Task;

    // 收尾

    /// <summary>
    /// 页面卸载时的兜底：停录制、取消回放、恢复窗口。
    /// </summary>
    /// <returns><c>{ recording = false }</c> 的 JSON，恒为成功。</returns>
    /// <remarks>
    /// 🔴 与 GIF 录制不同，这里**必须**收干净：低层钩子若在用户离开页面后还挂着，
    /// 会持续记录用户的一切键盘输入（隐私）且窗口留在最小化态（用户找不回界面）。
    /// </remarks>
    public Task<string> MouseKeyReset() =>
        _dispatcher.InvokeAsync(() =>
        {
            bool wasRecording = MouseKey.IsRecording;
            MouseKey.StopRecording();
            MouseKey.CancelPlayback();

            if (wasRecording)
            {
                _window.SetMinimized(false);
            }

            return BridgeResult.OkJson(new { recording = false });
        }).Task;

    /// <summary>
    /// 隐藏到托盘时的兜底（由 <c>MainWindow.HideToTray</c> 调用）。
    /// </summary>
    /// <remarks>
    /// 托盘期间窗口不可见，钩子继续挂着会让用户完全看不到"正在录制"的迹象 —— 直接停掉，
    /// 与取色在托盘路径上的处理一致。
    /// </remarks>
    internal void StopMouseKeyIfActive()
    {
        if (_mouseKeySession is null)
        {
            return;
        }

        _mouseKeySession.StopRecording();
        _mouseKeySession.CancelPlayback();
    }

    /// <summary>
    /// 应用退出前的兜底收尾：卸钩子、取消回放、补抬修饰键。
    /// </summary>
    /// <remarks>
    /// 🔴 回放可能正停在"Ctrl 已按下"——进程退出前不补抬，用户的键盘会一直处于按下态。
    /// 依赖 GC/终结器来不及（进程都没了）。
    /// </remarks>
    internal void ShutdownMouseKey()
    {
        if (_mouseKeySession is null)
        {
            return;
        }

        _mouseKeySession.Dispose();
        _mouseKeySession = null;
    }

    /// <summary>
    /// 把桥接传来的字符串参数解析成布尔（只认 <c>"true"</c>，其余按缺省值）。
    /// </summary>
    /// <param name="value">桥接传来的字符串，可为 <c>null</c> 或空白。</param>
    /// <param name="fallback">无法解析时采用的缺省值。</param>
    /// <returns>解析出的布尔值；空白串或非布尔文本时返回 <paramref name="fallback"/>。</returns>
    private static bool ParseBool(string? value, bool fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : bool.TryParse(value, out bool parsed) && parsed;

    // 快捷键（全局热键）—— 旧 `KeyboardMonitor` + `Hook_KeyboardPressed`

    /// <summary>
    /// 重建「开始/停止录制」的全局热键注册（保存快捷键后由前端调用）。
    /// </summary>
    /// <returns>成功为 <c>{ summaryKey, summaryParams }</c> 的诊断摘要 JSON；服务缺失或刷新异常时为失败 JSON。</returns>
    /// <remarks>
    /// <para>
    /// 快捷键注册用宿主应用级的
    /// <see cref="Yuandl.Services.Desktop.MouseKey.MouseKeyHotkeys"/>（Win32 <c>RegisterHotKey</c>）。
    /// 前端把新组合写进 <c>Keyboard_Info</c> 表后调本方法，宿主重新读表、注销旧组合、
    /// 注册新组合，返回诊断摘要供界面提示。
    /// </para>
    /// <para>
    /// 服务挂在 <see cref="App"/>（应用级，活得比窗口久），通过
    /// <c>(Application.Current as App)?.MouseKeyHotkeys</c> 取到；取不到（如测试注入缺失）
    /// 时回业务失败而非抛异常。
    /// </para>
    /// </remarks>
    public Task<string> RefreshMouseKeyHotkeys()
    {
        Yuandl.Services.Desktop.MouseKey.MouseKeyHotkeys? hotkeys = (Application.Current as App)?.MouseKeyHotkeys;
        if (hotkeys is null)
        {
            return Task.FromResult(BridgeResult.FailJson("HotkeysUnavailable", string.Empty, "pages.host.errors.HotkeysUnavailable"));
        }

        return _dispatcher.InvokeAsync(() =>
        {
            try
            {
                hotkeys.RefreshOnUi();
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJson("HotkeysRefreshFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
            }

            // 只回词条键 + 参数（诊断原文不上屏）
            return BridgeResult.OkJson(new
            {
                summaryKey = hotkeys.LastRefreshKey,
                summaryParams = hotkeys.LastRefreshParams,
            });
        }).Task;
    }
}
