// 【模块】Yuandl.Services.Desktop/MouseKey/MouseKeyHotkeys.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.Windows.Input;
using System.Windows.Threading;
using SqlSugar;
using Yuandl.Platform.Interop;
using Yuandl.Platform.Models;
using Yuandl.Services.Data;
using Yuandl.Entity.Models;

namespace Yuandl.Services.Desktop.MouseKey;

/// <summary>
/// 一条已解析、可被全局热键触发的键鼠录制快捷键。
/// </summary>
/// <param name="Action">动作标识（<c>start</c> / <c>stop</c>）。</param>
/// <param name="DisplayText">组合键文本，如 <c>Win + Alt + F2</c>。</param>
/// <param name="Value">组合键原始 JSON（<c>Keyboard_Info.Value</c>）；落盘热键缓存用，缺省空串。</param>
internal sealed record MouseKeyHotkey(string Action, string DisplayText, string Value = "");

/// <summary>
/// 键鼠录制「开始 / 停止」快捷键的全局注册与命中 —— MouseKeyPage 快捷键的<b>真正生效点</b>。
/// </summary>
/// <remarks>
/// <para>
/// <b>机制</b>：宿主的 <see cref="GlobalHotkeyService"/>（Win32
/// <c>RegisterHotKey</c>，§6.12）之上做<b>数据驱动</b>的注册 ——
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
    /// <summary>
    /// 注册名前缀。<see cref="GlobalHotkey.Name"/> 形如 <c>mousekey:start</c>。
    /// </summary>
    public const string NamePrefix = "mousekey:";

    /// <summary>
    /// 本页在 <c>Keyboard_Info</c> 里的页面标识（<c>nameof(MouseKeyPage)</c>）。
    /// </summary>
    private const string PageType = "MouseKeyPage";

    /// <summary>
    /// 快捷键归属类型：<c>0 = Page</c>（<c>ShortcutKeyTypeEnum.Page</c>）。
    /// </summary>
    private const int KeyTypePage = 0;

    private readonly GlobalHotkeyService _hotkeys;
    private readonly object _gate = new();
    private readonly object _buildGate = new();
    private readonly List<string> _registeredNames = [];

    /// <summary>
    /// 启动后台查库的独立超时：超时静默、沿用缓存注册，下次启动再校正。
    /// </summary>
    public static readonly TimeSpan StoreQueryTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// 本地 SQLite 覆盖模式下"建表只做一次"的标记。
    /// </summary>
    /// <remarks>
    /// 与 <c>MusicPlayerSession</c> 的 <c>_tablesEnsured</c> 同理：<see cref="RefreshOnUi"/>
    /// 每次保存快捷键后都要跑，反复走 DDL 是白开销；但**不能**因此把建表挪到构造函数
    /// ——那时数据库可能还没配置好。
    /// </remarks>
    private bool _tablesEnsured;

    private bool _disposed;

    public MouseKeyHotkeys(GlobalHotkeyService hotkeys)
    {
        _hotkeys = hotkeys;
    }

    /// <summary>
    /// 最近一次 <see cref="RefreshOnUi"/> 的诊断摘要（中文，仅日志/排障用，不上屏）。
    /// </summary>
    public string LastRefreshSummary { get; private set; } = "尚未刷新";

    /// <summary>
    /// 最近一次刷新的提示词条键（界面文案由前端渲染）。
    /// </summary>
    public string LastRefreshKey { get; private set; } = "pages.mouseKey.hotkeys.notRefreshed";

    /// <summary>
    /// 最近一次刷新提示的词条参数。
    /// </summary>
    public Dictionary<string, string>? LastRefreshParams { get; private set; }

    /// <summary>
    /// 当前已注册的录制快捷键快照。
    /// </summary>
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
    /// 一条注册计划：动作标识 + 已解析好的组合键（解析可在后台线程做）。
    /// </summary>
    /// <param name="Action">动作标识（<c>start</c> / <c>stop</c>）。</param>
    /// <param name="Value">组合键原始 JSON（<c>Keyboard_Info.Value</c>，落盘缓存用）。</param>
    /// <param name="Hotkey">待注册的全局热键。</param>
    private sealed record MouseKeyPlan(string Action, string Value, GlobalHotkey Hotkey);

    /// <summary>
    /// 查库解析出的一批注册计划（不含任何 UI 操作）。
    /// </summary>
    /// <param name="StoreAvailable">数据库是否可用。</param>
    /// <param name="StoreError">不可用原因（脱敏，属数据不翻译）。</param>
    /// <param name="Plans">应注册的计划。</param>
    /// <param name="Invalid">组合无效条数。</param>
    private sealed record MouseKeyBuild(bool StoreAvailable, string? StoreError, List<MouseKeyPlan> Plans, int Invalid)
    {
        /// <summary>
        /// 数据库不可用时的空结果（应用它会清空现有注册，与旧行为一致）。
        /// </summary>
        /// <param name="storeError">数据库不可用的原因（脱敏文本，前端按词条渲染）。</param>
        /// <returns>不可用态的空结果：计划列表为空、组合无效计数为 0。</returns>
        public static MouseKeyBuild Unavailable(string? storeError) => new(false, storeError, [], 0);
    }

    /// <summary>
    /// 重新扫描 <c>Keyboard_Info</c> 并注册热键。**必须在 UI 线程调用**。
    /// </summary>
    /// <remarks>
    /// 先全部注销再注册（幂等）：保存快捷键之后走一遍，简单的「全量重建」比增量比对更不容易漏。
    /// 数据库未配置 / 查不到记录时只清空注册、记诊断，不抛异常 —— 快捷键是增强功能，
    /// 不该因为它挂掉而拖垮启动或页面。
    /// 查库解析与注册已拆开：<see cref="BuildFromStore"/>（可后台）→
    /// <see cref="ApplyBuildOnUi"/>（必须 UI）；注册成功后同步更新热键缓存文件。
    /// </remarks>
    public void RefreshOnUi()
    {
        ApplyBuildOnUi(BuildFromStore());
    }

    /// <summary>
    /// 启动专用入口：**缓存先行注册，后台查库校正**。
    /// </summary>
    /// <remarks>
    /// 机制与 <see cref="Home.NavigationCardHotkeys.RefreshWithCacheInBackground"/> 一致：
    /// 缓存立即恢复 → 后台查库（<see cref="StoreQueryTimeout"/> 超时静默）→
    /// BeginInvoke 回 UI 应用并刷新缓存。
    /// </remarks>
    /// <param name="dispatcher">用于把「应用」封送回 UI 线程。</param>
    public void RefreshWithCacheInBackground(Dispatcher dispatcher)
    {
        // 1) 缓存先行（纯注册，无网络）
        TryApplyCacheOnUi();

        // 2) 后台查库校正
        _ = Task.Run(async () =>
        {
            MouseKeyBuild build;
            try
            {
                build = await Task.Run(BuildFromStore)
                    .WaitAsync(StoreQueryTimeout)
                    .ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                AppLog.Info("[键鼠录制] 后台查库超时（5s），沿用缓存注册，下次启动再校正");
                return;
            }
            catch (Exception ex)
            {
                AppLog.Info($"[键鼠录制] 后台查库失败，沿用缓存注册：{ex.Message}");
                return;
            }

            await dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                ApplyBuildOnUi(build);
            });
        });
    }

    /// <summary>
    /// 用缓存文件里的快照立即恢复注册（无网络操作）。**必须在 UI 线程调用**。
    /// </summary>
    /// <returns>是否命中了缓存（<see langword="false"/> = 首次启动或缓存为空）。</returns>
    public bool TryApplyCacheOnUi()
    {
        List<MouseKeyCacheEntry> entries = HotkeyCacheFile.Load().MouseKeys;
        if (entries.Count == 0)
        {
            return false;
        }

        List<MouseKeyPlan> plans = [];
        int invalid = 0;

        foreach (MouseKeyCacheEntry entry in entries)
        {
            HotkeyCode shortcut = HotkeyCode.Parse(entry.Value);
            if (shortcut.IsEmpty() || !shortcut.IsValid())
            {
                invalid++;
                continue;
            }

            plans.Add(new MouseKeyPlan(
                entry.Action,
                entry.Value,
                new GlobalHotkey(
                    $"{NamePrefix}{entry.Action}",
                    shortcut.ToModifierKeys(),
                    KeyInterop.KeyFromVirtualKey(shortcut.Code))));
        }

        ApplyCore(plans, invalid, storeAvailable: true, storeError: null, fromCache: true);
        return true;
    }

    /// <summary>
    /// 查库并解析注册计划（**不做任何 UI 操作，可在后台线程调用**）。
    /// </summary>
    /// <returns>构建结果：应注册的计划与组合无效条数；库不可用时返回 <see cref="MouseKeyBuild.Unavailable"/>（<c>StoreAvailable</c>=false）。</returns>
    private MouseKeyBuild BuildFromStore()
    {
        lock (_buildGate)
        {
            if (!AppDatabase.Shared.TryGetClient(out SqlSugarScope? client, out string? problem) || client is null)
            {
                return MouseKeyBuild.Unavailable(problem);
            }

            List<KeyboardInfo> rows;
            try
            {
                // 🔴 本方法是**唯一**绕过泛型 CRUD 直读 Keyboard_Info 的地方，
                // 因此必须自己保证表存在：泛型 CRUD 那条路会经
                // AppDatabase.InitTablesIfLocal（见 AppTableRegistry.Resolve），
                // 直读不会。漏了这一步在本地 SQLite 隔离模式（e2e 的
                // YUANDL_DB_TYPE=Sqlite / YUANDL_NAVCARD_DB）下就是
                // "no such table: Keyboard_Info"，录制快捷键**静默失效**。
                if (!_tablesEnsured)
                {
                    AppDatabase.Shared.InitTablesIfLocal(client, typeof(KeyboardInfo));
                    _tablesEnsured = true;
                }

                rows = client.Queryable<KeyboardInfo>()
                    .Where(x => x.PageType == PageType && x.KeyType == KeyTypePage && x.Status)
                    .OrderBy(x => x.Id)
                    .ToList();
            }
            catch (Exception ex)
            {
                // 查询失败按「库不可用」处理；不抛 —— 后台路径由调用方记日志
                return MouseKeyBuild.Unavailable(ex.Message);
            }

            List<MouseKeyPlan> plans = [];
            int invalid = 0;

            foreach (KeyboardInfo row in rows)
            {
                string action = row.ActionType?.Trim().ToLowerInvariant() ?? string.Empty;
                if (action.Length == 0)
                {
                    continue;
                }

                HotKeyCodeOrInvalid(row.Value, out HotkeyCode shortcut, out bool ok);
                if (!ok)
                {
                    invalid++;
                    continue;
                }

                plans.Add(new MouseKeyPlan(
                    action,
                    row.Value ?? string.Empty,
                    new GlobalHotkey(
                        $"{NamePrefix}{action}",
                        shortcut.ToModifierKeys(),
                        KeyInterop.KeyFromVirtualKey(shortcut.Code))));
            }

            return new MouseKeyBuild(true, null, plans, invalid);
        }
    }

    /// <summary>
    /// 解析组合键并给出有效性（<see cref="HotkeyCode.IsEmpty"/> / IsValid 的合流判断）。
    /// </summary>
    /// <param name="value">组合键原始 JSON（可空）。</param>
    /// <param name="shortcut">解析结果（无效时也有对象，调用方须先看 <paramref name="ok"/>）。</param>
    /// <param name="ok">是否为可注册的有效组合。</param>
    private static void HotKeyCodeOrInvalid(string? value, out HotkeyCode shortcut, out bool ok)
    {
        shortcut = HotkeyCode.Parse(value);
        ok = !shortcut.IsEmpty() && shortcut.IsValid();
    }

    /// <summary>
    /// 应用一批构建结果：先全部注销再按计划注册。**必须在 UI 线程调用**。
    /// </summary>
    /// <remarks>
    /// 库不可用时清空注册并记录原因 —— 与旧行为一致；可用时注册成功后
    /// 把快照落盘到热键缓存，供下次启动「缓存先行」。
    /// </remarks>
    /// <param name="build"><see cref="BuildFromStore"/> 在后台解析出的构建结果。</param>
    private void ApplyBuildOnUi(MouseKeyBuild build)
    {
        ApplyCore(build.Plans, build.Invalid, build.StoreAvailable, build.StoreError, fromCache: false);
    }

    /// <summary>
    /// 注册核心（<see cref="_gate"/> 内）：注销全部 → 注册计划 → 更新快照与摘要。
    /// </summary>
    /// <param name="plans">应注册的计划。</param>
    /// <param name="invalid">组合无效条数（构建期已知）。</param>
    /// <param name="storeAvailable">库是否可用（缓存路径恒 true）。</param>
    /// <param name="storeError">库不可用原因。</param>
    /// <param name="fromCache">是否来自缓存（影响摘要文案与是否落盘）。</param>
    private void ApplyCore(
        IReadOnlyList<MouseKeyPlan> plans,
        int invalid,
        bool storeAvailable,
        string? storeError,
        bool fromCache)
    {
        lock (_gate)
        {
            foreach (string name in _registeredNames)
            {
                _hotkeys.TryUnregister(name);
            }

            _registeredNames.Clear();
            _items = [];

            if (!storeAvailable)
            {
                LastRefreshSummary = $"数据库未配置，录制快捷键未注册：{storeError}";
                LastRefreshKey = "pages.mouseKey.hotkeys.dbNotConfigured";
                LastRefreshParams = null;
                return;
            }

            int registered = 0;
            int blocked = 0;
            List<string> blockedTexts = [];

            foreach (MouseKeyPlan plan in plans)
            {
                if (_hotkeys.TryRegister(plan.Hotkey, out string? error))
                {
                    _registeredNames.Add(plan.Hotkey.Name);
                    _items.Add(new MouseKeyHotkey(plan.Action, plan.Hotkey.DisplayText, plan.Value));
                    registered++;
                }
                else
                {
                    blocked++;
                    blockedTexts.Add(plan.Hotkey.DisplayText);
                    AppLog.Info($"[键鼠录制] 热键被占用：{plan.Hotkey.DisplayText} — {error}");
                }
            }

            LastRefreshSummary = fromCache
                ? $"录制快捷键：缓存恢复 {registered}，组合无效 {invalid}，被占用 {blocked}" +
                  (blockedTexts.Count > 0 ? $"（{string.Join('、', blockedTexts)}）（后台查库校正中）" : "（后台查库校正中）")
                : $"录制快捷键：注册 {registered}，组合无效 {invalid}，被占用 {blocked}" +
                  (blockedTexts.Count > 0 ? $"（{string.Join('、', blockedTexts)}）" : string.Empty);

            // 界面提示只回词条键 + 参数；被占用的组合属于数据，用逗号连接后作为 {names} 透出
            LastRefreshKey = blocked > 0
                ? "pages.mouseKey.hotkeys.registeredBlocked"
                : "pages.mouseKey.hotkeys.registered";
            LastRefreshParams = new Dictionary<string, string>
            {
                ["registered"] = registered.ToString(),
                ["invalid"] = invalid.ToString(),
                ["blocked"] = blocked.ToString(),
                ["names"] = string.Join(", ", blockedTexts),
            };

            // 查库路径注册成功后落盘缓存；缓存恢复路径不要再写回（内容相同，白一次 IO）
            if (!fromCache)
            {
                HotkeyCacheFile.SaveMouseKeys(_items
                    .Select(static i => new MouseKeyCacheEntry(i.Action, i.Value))
                    .ToList());
            }
        }
    }

    /// <summary>
    /// 按注册名查动作（热键命中时用）。
    /// </summary>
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
