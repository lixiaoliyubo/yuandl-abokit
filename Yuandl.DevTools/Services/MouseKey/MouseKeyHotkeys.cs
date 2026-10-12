using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using SqlSugar;
using Yuandl.DevTools.Interop;
using Yuandl.DevTools.Models;
using Yuandl.DevTools.Services.Data;
using Yuandl.DevTools.Web;
using Yuandl.Entity.Models;

namespace Yuandl.DevTools.Services.MouseKey;

/// <summary>
/// 一条已解析、可被全局热键触发的键鼠录制快捷键。
/// </summary>
/// <param name="Action">动作标识（<c>start</c> / <c>stop</c>）。</param>
/// <param name="DisplayText">组合键文本，如 <c>Win + Alt + F2</c>。</param>
internal sealed record MouseKeyHotkey(string Action, string DisplayText);

/// <summary>
/// 键鼠录制「开始 / 停止」快捷键的全局注册与命中 —— MouseKeyPage 快捷键的<b>真正生效点</b>。
/// </summary>
/// <remarks>
/// <para>
/// <b>对应旧实现</b>：旧版是 <see cref="KeyboardMonitor"/>（主窗口上的低级键盘钩子）
/// 在 <c>MouseKeyPageViewModel.Hook_KeyboardPressed</c>（旧 <c>:456-475</c>）里把
/// 每次按键拼成字符串、再与 <c>Keyboard_Info</c> 表里 <c>ActionType="start"/"stop"</c>
/// 两条记录比对，命中即调用 <c>StartBtnCommand</c>（开始/停止录制）。
/// </para>
/// <para>
/// <b>新实现的换机制</b>：宿主已有 <see cref="GlobalHotkeyService"/>（Win32
/// <c>RegisterHotKey</c>，§6.12），这里在它之上做<b>数据驱动</b>的注册 ——
/// 从 <c>Keyboard_Info</c> 表读出两条快捷键（<c>PageType="MouseKeyPage"</c> +
/// <c>KeyType=0(Page)</c> + <c>Status=true</c>），各注册成一条全局热键，注册名
/// <c>mousekey:start</c> / <c>mousekey:stop</c>。
/// </para>
/// <para>
/// 🔴 <b>【为什么必须用 RegisterHotKey 而不是继续用键盘钩子】</b>：录制时主窗口会
/// 最小化/隐藏，用户操作的是别的窗口。低级键盘钩子能"看见"按键但需要在主窗口消息
/// 泵上跑；<c>RegisterHotKey</c> 是系统级注册，窗口隐藏、别的程序前台都能触发 ——
/// 正是"录到一半要停下来"这个刚需场景。代价是组合键被别的程序占用时注册失败
/// （记入诊断、不阻塞，与导航卡片热键同一条处理路径）。
/// </para>
/// <para>
/// 🔴 <b>【线程】</b>：<c>RegisterHotKey</c> 把 <c>WM_HOTKEY</c> 投递到注册线程的
/// 消息队列，故 <see cref="RefreshOnUi"/> 必须在 UI 线程调用。
/// </para>
/// </remarks>
internal sealed class MouseKeyHotkeys : IDisposable
{
    /// <summary>注册名前缀。<see cref="GlobalHotkey.Name"/> 形如 <c>mousekey:start</c>。</summary>
    public const string NamePrefix = "mousekey:";

    /// <summary>本页在 <c>Keyboard_Info</c> 里的页面标识（旧 <c>nameof(MouseKeyPage)</c>）。</summary>
    private const string PageType = "MouseKeyPage";

    /// <summary>快捷键归属类型：<c>0 = Page</c>（旧 <c>ShortcutKeyTypeEnum.Page</c>）。</summary>
    private const int KeyTypePage = 0;

    private readonly GlobalHotkeyService _hotkeys;
    private readonly object _gate = new();
    private readonly List<string> _registeredNames = [];

    private bool _disposed;

    public MouseKeyHotkeys(GlobalHotkeyService hotkeys)
    {
        _hotkeys = hotkeys;
    }

    /// <summary>最近一次 <see cref="RefreshOnUi"/> 的诊断摘要（脱敏，供 e2e 断言与排障）。</summary>
    public string LastRefreshSummary { get; private set; } = "尚未刷新";

    /// <summary>当前已注册的录制快捷键快照。</summary>
    public IReadOnlyList<MouseKeyHotkey> Registered
    {
        get
        {
            lock (_gate)
            {
                return _items.ToList();
            }
        }
    }

    private List<MouseKeyHotkey> _items = [];

    /// <summary>
    /// 重新扫描 <c>Keyboard_Info</c> 并注册热键。**必须在 UI 线程调用**。
    /// </summary>
    /// <remarks>
    /// 先全部注销再注册（幂等）：保存快捷键之后走一遍，简单的「全量重建」比增量比对更不容易漏。
    /// 数据库未配置 / 查不到记录时只清空注册、记诊断，不抛异常 —— 快捷键是增强功能，
    /// 不该因为它挂掉而拖垮启动或页面。
    /// <para>
    /// ⚠️ 本方法**同步查库**（用调用线程），只适合「前端刚保存完快捷键、要立刻拿到摘要」的桥接路径。
    /// 启动路径必须用 <see cref="RefreshInBackground"/>。
    /// </para>
    /// </remarks>
    public void RefreshOnUi()
    {
        List<KeyboardInfo> rows = QueryRows(out string? failure);
        ApplyOnUi(rows, failure);
    }

    /// <summary>
    /// 启动路径专用：**线程池**查库 → 回 UI 线程注册，不阻塞窗口创建与首帧。
    /// </summary>
    /// <remarks>
    /// 🔴 与导航卡片热键同一个坑、同一套解法：远程库一次查询实测 0.31s
    /// （<c>startup-status.txt</c> 时间线 51.512 → 51.822），原先在窗口创建之前同步跑。
    /// 查库挪线程池，<c>RegisterHotKey</c> 回 UI 线程。
    /// </remarks>
    public void RefreshInBackground() => _ = Task.Run(() =>
    {
        List<KeyboardInfo> rows = QueryRows(out string? failure);
        PostToUi(rows, failure);
    });

    /// <summary>把注册动作排到 UI 线程（Normal 优先级：查库回来即注册）。</summary>
    /// <remarks>
    /// 🔴 刻意**不用** <c>DispatcherPriority.Background</c>：Background 只在 UI 线程彻底空闲时才执行，
    /// 页面加载期间会被一直饿着（导航卡片那侧实测被拖后 ~0.9s）。
    /// </remarks>
    private void PostToUi(List<KeyboardInfo> rows, string? failure) =>
        Application.Current?.Dispatcher.InvokeAsync(
            () =>
            {
                // 后台路径没有调用方接异常 —— 这里兜住并落诊断，避免静默失败
                try
                {
                    ApplyOnUi(rows, failure);
                }
                catch (Exception ex)
                {
                    StartupDiagnostics.Write($"【录制热键注册失败】{ex.GetType().Name}: {ex.Message}");
                }
            },
            DispatcherPriority.Normal);

    /// <summary>读 <c>Keyboard_Info</c>（与线程无关）—— 失败时 <paramref name="failure"/> 为可读原因、返回空表。</summary>
    private List<KeyboardInfo> QueryRows(out string? failure)
    {
        failure = null;

        if (!AppDatabase.Shared.TryGetClient(out SqlSugarScope? client, out string? problem) || client is null)
        {
            failure = $"数据库未配置，录制快捷键未注册：{problem}";
            return [];
        }

        try
        {
            return client.Queryable<KeyboardInfo>()
                .Where(x => x.PageType == PageType && x.KeyType == KeyTypePage && x.Status)
                .OrderBy(x => x.Id)
                .ToList();
        }
        catch (Exception ex)
        {
            failure = $"读取录制快捷键失败：{ex.Message}";
            return [];
        }
    }

    /// <summary>把查询结果落到热键注册表（**必须 UI 线程**）。</summary>
    private void ApplyOnUi(List<KeyboardInfo> rows, string? failure)
    {
        lock (_gate)
        {
            foreach (string name in _registeredNames)
            {
                _hotkeys.TryUnregister(name);
            }

            _registeredNames.Clear();
            _items = [];

            if (failure is not null)
            {
                LastRefreshSummary = failure;
                StartupDiagnostics.Write($"[键鼠录制] {LastRefreshSummary}");
                return;
            }

            int registered = 0;
            int invalid = 0;
            int blocked = 0;
            List<string> blockedTexts = [];

            foreach (KeyboardInfo row in rows)
            {
                string action = row.ActionType?.Trim().ToLowerInvariant() ?? string.Empty;
                if (action.Length == 0)
                {
                    continue;
                }

                HotkeyCode shortcut = HotkeyCode.Parse(row.Value);

                if (shortcut.IsEmpty() || !shortcut.IsValid())
                {
                    invalid++;
                    continue;
                }

                var hotkey = new GlobalHotkey(
                    $"{NamePrefix}{action}",
                    shortcut.ToModifierKeys(),
                    KeyInterop.KeyFromVirtualKey(shortcut.Code));

                if (_hotkeys.TryRegister(hotkey, out string? error))
                {
                    _registeredNames.Add(hotkey.Name);
                    _items.Add(new MouseKeyHotkey(action, hotkey.DisplayText));
                    registered++;
                }
                else
                {
                    blocked++;
                    blockedTexts.Add(hotkey.DisplayText);
                    StartupDiagnostics.Write($"[键鼠录制] 热键被占用：{hotkey.DisplayText} — {error}");
                }
            }

            LastRefreshSummary = $"录制快捷键：注册 {registered}，组合无效 {invalid}，被占用 {blocked}" +
                (blockedTexts.Count > 0 ? $"（{string.Join('、', blockedTexts)}）" : string.Empty);

            // 落诊断：刷新可能发生在后台线程的后续回调里，摘要必须由这里写
            StartupDiagnostics.Write($"[键鼠录制] {LastRefreshSummary}");
        }
    }

    /// <summary>按注册名查动作（热键命中时用）。</summary>
    /// <param name="hotkeyName">形如 <c>mousekey:start</c>。</param>
    /// <returns>命中的动作标识；不是本服务的注册名时返回 <see langword="null"/>。</returns>
    public string? FindAction(string? hotkeyName)
    {
        if (string.IsNullOrEmpty(hotkeyName) || !hotkeyName.StartsWith(NamePrefix, StringComparison.Ordinal))
        {
            return null;
        }

        string action = hotkeyName[NamePrefix.Length..];
        lock (_gate)
        {
            return _items.Any(i => i.Action == action) ? action : null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        lock (_gate)
        {
            foreach (string name in _registeredNames)
            {
                _hotkeys.TryUnregister(name);
            }

            _registeredNames.Clear();
            _items = [];
        }
    }
}
