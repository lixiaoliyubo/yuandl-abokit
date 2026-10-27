using System.Windows.Input;
using SqlSugar;
using Yuandl.DevTools.Interop;
using Yuandl.Extensions.Interop;
using Yuandl.DevTools.Models;
using Yuandl.DevTools.Services.Data;
using Yuandl.DevTools.Web;
using Yuandl.Entity.Models;

namespace Yuandl.DevTools.Services.MouseKey;

/// <summary>
/// 一条已解析、可被全局热键触发的键鼠录制快捷键。
/// </summary>
/// <param name="Action">
/// 动作标识（<c>start</c> / <c>stop</c>）。
/// </param>
/// <param name="DisplayText">
/// 组合键文本，如 <c>Win + Alt + F2</c>。
/// </param>
internal sealed record MouseKeyHotkey(string Action, string DisplayText);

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
    private readonly List<string> _registeredNames = [];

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
    /// 重新扫描 <c>Keyboard_Info</c> 并注册热键。**必须在 UI 线程调用**。
    /// </summary>
    /// <remarks>
    /// 先全部注销再注册（幂等）：保存快捷键之后走一遍，简单的「全量重建」比增量比对更不容易漏。
    /// 数据库未配置 / 查不到记录时只清空注册、记诊断，不抛异常 —— 快捷键是增强功能，
    /// 不该因为它挂掉而拖垮启动或页面。
    /// </remarks>
    public void RefreshOnUi()
    {
        lock (_gate)
        {
            foreach (string name in _registeredNames)
            {
                _hotkeys.TryUnregister(name);
            }

            _registeredNames.Clear();
            _items = [];

            if (!AppDatabase.Shared.TryGetClient(out SqlSugarScope? client, out string? problem) || client is null)
            {
                LastRefreshSummary = $"数据库未配置，录制快捷键未注册：{problem}";
                LastRefreshKey = "pages.mouseKey.hotkeys.dbNotConfigured";
                LastRefreshParams = null;
                return;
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
                LastRefreshSummary = $"读取录制快捷键失败：{ex.Message}";
                LastRefreshKey = "pages.mouseKey.hotkeys.readFailed";
                LastRefreshParams = new Dictionary<string, string> { ["reason"] = ex.Message };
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
        }
    }

    /// <summary>
    /// 按注册名查动作（热键命中时用）。
    /// </summary>
    /// <param name="hotkeyName">
    /// 形如 <c>mousekey:start</c>。
    /// </param>
    /// <returns>
    /// 命中的动作标识；不是本服务的注册名时返回 <see langword="null"/>。
    /// </returns>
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
