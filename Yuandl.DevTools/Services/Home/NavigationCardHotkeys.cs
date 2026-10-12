using System.Globalization;
using System.Windows;
using System.Windows.Input;
using Yuandl.DevTools.Interop;
using Yuandl.DevTools.Models;
using Yuandl.DevTools.Web;
using Yuandl.Entity.Models;

namespace Yuandl.DevTools.Services.Home;

/// <summary>一条已解析、可被全局热键触发的导航卡片。</summary>
/// <param name="Id">卡片主键（<c>NavigationCard.Id</c>）。</param>
/// <param name="LegacyPageName">旧页面类名（<c>NavigationCard.Name</c>）。</param>
/// <param name="Title">卡片标题。</param>
/// <param name="Route">解析出的前端路由；未迁移页为 <see langword="null"/>。</param>
/// <param name="DisplayText">组合键文本，如 <c>Ctrl + D</c>。</param>
internal sealed record NavCardHotkey(int Id, string LegacyPageName, string Title, string? Route, string DisplayText);

/// <summary>
/// 导航卡片全局热键的注册与命中 —— 「概览」页卡片快捷键的**真正生效点**。
/// </summary>
/// <remarks>
/// <para>
/// <b>对应旧实现</b>：旧版是 <c>MainWindow</c> 上的**低级键盘钩子**
/// （<c>keyboardMonitor.KeyboardPressed += Hook_KeyboardPressed</c>，
/// <c>MainWindow.xaml.cs:60-85</c>）—— 每次按键都把键名拼成字符串、
/// 再拿去查 <c>NavigationCard.KeyboardValue</c>。新宿主已有
/// <see cref="GlobalHotkeyService"/>（Win32 <c>RegisterHotKey</c>，§6.12），
/// 这里在它之上做**数据驱动**的注册：库里有哪些 <c>KeyboardValue</c>，就注册哪些组合键。
/// </para>
/// <para>
/// 🔴 <b>【换机制的收益与代价】</b>：<c>RegisterHotKey</c> 是系统级注册，
/// ① 别的程序按下同组合键会被本程序截获（与旧钩子行为一致）；
/// ② 组合键被**其他程序**先注册时会失败 —— 此时该卡片热键不可用，**记入诊断而不阻塞**；
/// ③ 必须在**拥有消息窗口句柄的线程**（UI 线程）上调用，见 <see cref="RefreshOnUi"/>。
/// </para>
/// <para>
/// 🔴 <b>【未迁移页不注册】</b>：卡片 <see cref="Entity.Models.NavigationCard.Name"/>
/// 解析不出路由（<see cref="LegacyPageRoutes.TryResolve"/> 返回 <see langword="null"/>）的，
/// **跳过注册** —— 组合键是系统级资源，注册一个点了没反应的热键只会占住组合键、
/// 连累别的程序。卡片本身照常渲染。远程库现有 16 行里 <c>TranslatePage</c> /
/// <c>FrontEnvDevPage</c> 属于这一类（其余 14 行均有落点）。
/// </para>
/// <para>
/// 🔴 <b>【存量数据的不一致要照留】</b>：远程库第 6、9 行 <c>Shortcut</c> 有值
/// （<c>Code=70</c>）而 <c>KeyboardValue</c> 为 NULL —— 旧版按 <c>KeyboardValue</c>
/// 匹配，这两行**本来就不生效**。这里同样只认 <see cref="Entity.Models.NavigationCard.KeyboardValue"/>
/// 非空的行，不「顺手修复」，否则行为就与旧版漂移了。
/// </para>
/// </remarks>
internal sealed class NavigationCardHotkeys : IDisposable
{
    /// <summary>注册名前缀。卡片的 <see cref="GlobalHotkey.Name"/> 形如 <c>navcard:5</c>。</summary>
    public const string NamePrefix = "navcard:";

    private readonly GlobalHotkeyService _hotkeys;
    private readonly object _gate = new();
    private NavigationCardStore? _store;
    private readonly List<string> _registeredNames = [];

    private bool _disposed;

    public NavigationCardHotkeys(GlobalHotkeyService hotkeys)
    {
        _hotkeys = hotkeys;
    }

    /// <summary>最近一次 <see cref="RefreshOnUi"/> 的诊断摘要（脱敏，供 e2e 断言与排障）。</summary>
    public string LastRefreshSummary { get; private set; } = "尚未刷新";

    /// <summary>当前已注册的卡片热键快照。</summary>
    public IReadOnlyList<NavCardHotkey> Registered
    {
        get
        {
            lock (_gate)
            {
                return _cards.ToList();
            }
        }
    }

    private List<NavCardHotkey> _cards = [];

    /// <summary>
    /// 重新扫描卡片并注册热键。**必须在 UI 线程调用**（<c>RegisterHotKey</c>
    /// 把 <c>WM_HOTKEY</c> 投递到注册线程的消息队列）。
    /// </summary>
    /// <remarks>
    /// 先全部注销再注册（幂等）：保存快捷键、卡片增删之后都要走一遍，
    /// 简单的「全量重建」比增量比对更不容易漏。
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

            string? storeError = null;
            if (_store is null)
            {
                (NavigationCardStore? store, string? error) = NavigationCardStore.Create();
                _store = store;
                storeError = error;
            }

            if (_store is null)
            {
                // 说明里带上真实原因（连不上 / 建表失败 / 未配置），别一律报"未配置"
                LastRefreshSummary = storeError is null
                    ? "卡片库不可用，卡片热键未注册"
                    : $"卡片库不可用，卡片热键未注册（{storeError}）";
                _cards = [];
                return;
            }

            int registered = 0;
            int notMigrated = 0;
            int notSet = 0;
            int badCombo = 0;
            int blocked = 0;
            List<NavCardHotkey> cards = [];

            foreach (NavigationCard card in _store.QueryEnabled())
            {
                // 🔴 只认 KeyboardValue 非空的行（存量第 4、6、9 行 Shortcut 有值而它为 NULL，
                //    旧版按 KeyboardValue 匹配 → 本来就不生效，这里照留）
                if (string.IsNullOrWhiteSpace(card.KeyboardValue))
                {
                    notSet++;
                    continue;
                }

                // 🔴 路由解析不出 = 页面未迁移 → 不注册（见类型注释），但卡片仍返回给前端
                string? route = LegacyPageRoutes.TryResolve(card.Name);
                HotkeyCode shortcut = HotkeyCode.Parse(card.Shortcut);

                cards.Add(new NavCardHotkey(card.Id, card.Name ?? string.Empty, card.Title, route, card.KeyboardValue));

                if (route is null)
                {
                    notMigrated++;
                    continue;
                }

                if (shortcut.IsEmpty() || !shortcut.IsValid())
                {
                    // KeyboardValue 有值但 Shortcut 解不出有效组合：照留旧行为（不生效）
                    badCombo++;
                    continue;
                }

                var hotkey = new GlobalHotkey(
                    $"{NamePrefix}{card.Id}",
                    shortcut.ToModifierKeys(),
                    KeyInterop.KeyFromVirtualKey(shortcut.Code));

                if (_hotkeys.TryRegister(hotkey, out string? error))
                {
                    _registeredNames.Add(hotkey.Name);
                    registered++;
                }
                else
                {
                    blocked++;
                    StartupDiagnostics.Write($"[导航卡片] 热键被占用：{hotkey.Name} {hotkey.DisplayText} — {error}");
                }
            }

            _cards = cards;
            LastRefreshSummary = string.Create(
                CultureInfo.InvariantCulture,
                $"卡片热键：注册 {registered}，未设快捷键 {notSet}，页面未迁移 {notMigrated}，组合无效 {badCombo}，被占用 {blocked}");
        }
    }

    /// <summary>按注册名查卡片（热键命中时用）。</summary>
    /// <param name="hotkeyName">形如 <c>navcard:5</c>。</param>
    public NavCardHotkey? Find(string? hotkeyName)
    {
        if (string.IsNullOrEmpty(hotkeyName) || !hotkeyName.StartsWith(NamePrefix, StringComparison.Ordinal))
        {
            return null;
        }

        if (!int.TryParse(hotkeyName.AsSpan(NamePrefix.Length), out int id))
        {
            return null;
        }

        lock (_gate)
        {
            return _cards.FirstOrDefault(c => c.Id == id);
        }
    }

    /// <summary>释放卡片库（覆盖模式下它持有独立连接）。</summary>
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
            _store?.Dispose();
            _store = null;
        }
    }
}
