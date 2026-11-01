// 【模块】Yuandl.Services.Desktop/Home/NavigationCardHotkeys.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Yuandl.Platform.Interop;
using Yuandl.Platform.Models;
using Yuandl.Entity.Models;

namespace Yuandl.Services.Desktop.Home;

/// <summary>
/// 一条已解析、可被全局热键触发的导航卡片。
/// </summary>
/// <param name="Id">卡片主键（<c>NavigationCard.Id</c>）。</param>
/// <param name="LegacyPageName">页面类名（<c>NavigationCard.Name</c>）。</param>
/// <param name="TitleKey">卡片标题的**词条 key**（界面文案归前端渲染）。</param>
/// <param name="Route">解析出的前端路由；无路由落点时为 <see langword="null"/>。</param>
/// <param name="DisplayText">组合键文本，如 <c>Ctrl + D</c>。</param>
/// <param name="Shortcut">组合键原始 JSON（<c>NavigationCard.Shortcut</c>）；缓存恢复路径用它重建注册，查库路径同样携带以便注册成功后落盘缓存。缺省空串（仅影响缓存写回，不影响注册）。</param>
internal sealed record NavCardHotkey(int Id, string LegacyPageName, string TitleKey, string? Route, string DisplayText, string Shortcut = "");

/// <summary>
/// 卡片热键重建结果的**结构化**摘要 —— 界面文案 100% 归前端词条。
/// </summary>
/// <param name="StoreAvailable">卡片库是否可用。不可用时其余计数无意义。</param>
/// <param name="Registered">注册成功的条数。</param>
/// <param name="NotSet">未设快捷键（<c>KeyboardValue</c> 为空）的条数。</param>
/// <param name="NotMigrated">页面无路由落点、因而未注册的条数。</param>
/// <param name="BadCombo">快捷键组合无法解析的条数。</param>
/// <param name="Blocked">组合键被其他程序占用的条数。</param>
/// <param name="StoreError">卡片库不可用的原因（脱敏文本，属数据不翻译）。</param>
internal sealed record NavCardHotkeyStats(
    bool StoreAvailable,
    int Registered,
    int NotSet,
    int NotMigrated,
    int BadCombo,
    int Blocked,
    string? StoreError)
{
    /// <summary>
    /// 尚未刷新过（服务刚创建）。
    /// </summary>
    public static NavCardHotkeyStats NotRefreshed { get; } = new(true, 0, 0, 0, 0, 0, null);

    /// <summary>
    /// 摘要的词条 key（前端 `t(key, params)` 渲染）。
    /// </summary>
    public string MessageKey => StoreAvailable
        ? "pages.home.hotkeysSummary"
        : "pages.home.hotkeysUnavailable";

    /// <summary>
    /// 词条占位符参数；键名与前端词条里的 <c>{xxx}</c> 一一对应。
    /// </summary>
    public object Params => StoreAvailable
        ? new
        {
            registered = Registered,
            notSet = NotSet,
            notMigrated = NotMigrated,
            badCombo = BadCombo,
            blocked = Blocked,
        }
        : new { error = StoreError ?? string.Empty };
}

/// <summary>
/// 一条注册计划：卡片快照 + 已解析好的组合键。
/// </summary>
/// <remarks>
/// 解析（<see cref="HotkeyCode.Parse"/> / <see cref="KeyInterop.KeyFromVirtualKey"/>）
/// 是纯计算、无线程亲和，可在**后台线程**做；真正的 <c>RegisterHotKey</c> 仍必须在
/// UI 线程（见 <see cref="NavigationCardHotkeys.ApplyBuildOnUi"/>）。
/// </remarks>
/// <param name="Card">卡片快照（含回推前端所需的词条 key 与路由）。</param>
/// <param name="Hotkey">待注册的全局热键。</param>
internal sealed record NavCardPlan(NavCardHotkey Card, GlobalHotkey Hotkey);

/// <summary>
/// 导航卡片全局热键的注册与命中 —— 「概览」页卡片快捷键的**真正生效点**。
/// </summary>
/// <remarks>
/// <para>
/// 基于 <see cref="GlobalHotkeyService"/>（Win32 <c>RegisterHotKey</c>，§6.12）
/// 做**数据驱动**的注册：库里有哪些 <c>KeyboardValue</c>，就注册哪些组合键。
/// </para>
/// <para>
/// 🔴 <b>【换机制的收益与代价】</b>：<c>RegisterHotKey</c> 是系统级注册，
/// ① 别的程序按下同组合键会被本程序截获；
/// ② 组合键被**其他程序**先注册时会失败 —— 此时该卡片热键不可用，**记入诊断而不阻塞**；
/// ③ 必须在**拥有消息窗口句柄的线程**（UI 线程）上调用，见 <see cref="RefreshOnUi"/>。
/// </para>
/// <para>
/// 🔴 <b>【无落点的页不注册】</b>：卡片 <see cref="Entity.Models.NavigationCard.Name"/>
/// 解析不出路由（<see cref="LegacyPageRoutes.TryResolve"/> 返回 <see langword="null"/>）的，
/// **跳过注册** —— 组合键是系统级资源，注册一个点了没反应的热键只会占住组合键、
/// 连累别的程序。卡片本身照常渲染。远程库现有 16 行里 <c>TranslatePage</c> /
/// <c>FrontEnvDevPage</c> 属于这一类（其余 14 行均有落点）。
/// </para>
/// <para>
/// 🔴 <b>【存量数据的不一致要照留】</b>：远程库第 6、9 行 <c>Shortcut</c> 有值
/// （<c>Code=70</c>）而 <c>KeyboardValue</c> 为 NULL —— 这两行**本来就不生效**。
/// 这里同样只认 <see cref="Entity.Models.NavigationCard.KeyboardValue"/>
/// 非空的行，不「顺手修复」，否则行为就漂移了。
/// </para>
/// </remarks>
internal sealed class NavigationCardHotkeys : IDisposable
{
    /// <summary>
    /// 注册名前缀。卡片的 <see cref="GlobalHotkey.Name"/> 形如 <c>navcard:5</c>。
    /// </summary>
    public const string NamePrefix = "navcard:";

    /// <summary>
    /// 启动后台查库的独立超时：超时静默、沿用缓存注册，下次启动再校正
    /// （连接串 Connect Timeout 已降到 10s，这里再收紧一层兜底）。
    /// </summary>
    public static readonly TimeSpan StoreQueryTimeout = TimeSpan.FromSeconds(5);

    private readonly GlobalHotkeyService _hotkeys;
    private readonly object _gate = new();
    private readonly object _storeGate = new();
    private NavigationCardStore? _store;
    private readonly List<string> _registeredNames = [];

    private bool _disposed;

    public NavigationCardHotkeys(GlobalHotkeyService hotkeys)
    {
        _hotkeys = hotkeys;
    }

    /// <summary>
    /// 查库解析出的一批注册计划（不含任何 UI 操作）。
    /// </summary>
    /// <param name="StoreAvailable">卡片库是否可用。</param>
    /// <param name="StoreError">卡片库不可用原因（脱敏）。</param>
    /// <param name="Cards">全部卡片快照（含无落点 / 组合无效的，回推前端用）。</param>
    /// <param name="Plans">其中应注册的计划（路由有效 + 组合有效）。</param>
    /// <param name="NotSet">未设快捷键条数。</param>
    /// <param name="NotMigrated">页面未迁移条数。</param>
    /// <param name="BadCombo">组合无效条数。</param>
    private sealed record NavCardBuild(
        bool StoreAvailable,
        string? StoreError,
        List<NavCardHotkey> Cards,
        List<NavCardPlan> Plans,
        int NotSet,
        int NotMigrated,
        int BadCombo)
    {
        /// <summary>
        /// 卡片库不可用时的空结果（应用它会清空现有注册，与旧行为一致）。
        /// </summary>
        /// <param name="storeError">卡片库不可用的原因（脱敏文本，前端按词条渲染）。</param>
        /// <returns>库不可用态的空结果：卡片与计划均为空列表，三项计数为 0。</returns>
        public static NavCardBuild Unavailable(string? storeError) =>
            new(false, storeError, [], [], 0, 0, 0);
    }

    /// <summary>
    /// 最近一次 <see cref="RefreshOnUi"/> 的诊断摘要（脱敏，供 e2e 断言与排障）。
    /// </summary>
    public string LastRefreshSummary { get; private set; } = "尚未刷新";

    /// <summary>
    /// 最近一次 <see cref="RefreshOnUi"/> 的**结构化**摘要（前端按词条渲染）。
    /// </summary>
    public NavCardHotkeyStats LastStats { get; private set; } = NavCardHotkeyStats.NotRefreshed;

    /// <summary>
    /// 当前已注册的卡片热键快照。
    /// </summary>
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
    /// 查库解析与注册已拆开：<see cref="BuildFromStore"/>（可后台）→
    /// <see cref="ApplyBuildOnUi"/>（必须 UI）；注册成功后同步更新热键缓存文件。
    /// </remarks>
    public void RefreshOnUi()
    {
        NavCardBuild build = BuildFromStore();
        ApplyBuildOnUi(build);
    }

    /// <summary>
    /// 启动专用入口：**缓存先行注册，后台查库校正**。
    /// </summary>
    /// <remarks>
    /// ① 立即用上次落盘的注册结果恢复（远程库可达前热键就能用）；
    /// ② 后台线程查库解析（<see cref="StoreQueryTimeout"/> 超时静默、沿用缓存）；
    /// ③ 查库成功后 <see cref="Dispatcher.BeginInvoke(DispatcherPriority, Delegate)"/>
    ///    回 UI 线程应用并刷新缓存 —— 极短时间内热键滞后于库改动，已确认可接受（2026-10-30 评审）。
    /// </remarks>
    /// <param name="dispatcher">用于把「应用」封送回 UI 线程。</param>
    public void RefreshWithCacheInBackground(Dispatcher dispatcher)
    {
        // 1) 缓存先行（纯注册，无网络）
        TryApplyCacheOnUi();

        // 2) 后台查库校正
        _ = Task.Run(async () =>
        {
            NavCardBuild build;
            try
            {
                build = await Task.Run(BuildFromStore)
                    .WaitAsync(StoreQueryTimeout)
                    .ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                AppLog.Info("[导航卡片] 后台查库超时（5s），沿用缓存注册，下次启动再校正");
                return;
            }
            catch (Exception ex)
            {
                AppLog.Info($"[导航卡片] 后台查库失败，沿用缓存注册：{ex.Message}");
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
        List<NavCardCacheEntry> entries = HotkeyCacheFile.Load().NavCards;
        if (entries.Count == 0)
        {
            return false;
        }

        List<NavCardHotkey> cards = [];
        List<NavCardPlan> plans = [];
        int notMigrated = 0;
        int badCombo = 0;

        foreach (NavCardCacheEntry entry in entries)
        {
            var card = new NavCardHotkey(entry.Id, entry.Name, entry.TitleKey, entry.Route, entry.KeyboardValue, entry.Shortcut);
            cards.Add(card);

            if (entry.Route is null)
            {
                notMigrated++;
                continue;
            }

            HotkeyCode shortcut = HotkeyCode.Parse(entry.Shortcut);
            if (shortcut.IsEmpty() || !shortcut.IsValid())
            {
                badCombo++;
                continue;
            }

            plans.Add(new NavCardPlan(card, new GlobalHotkey(
                $"{NamePrefix}{entry.Id}",
                shortcut.ToModifierKeys(),
                KeyInterop.KeyFromVirtualKey(shortcut.Code))));
        }

        ApplyCore(cards, plans, 0, notMigrated, badCombo, true, null, true);
        return true;
    }

    /// <summary>
    /// 查库并解析注册计划（**不做任何 UI 操作，可在后台线程调用**）。
    /// </summary>
    /// <remarks>
    /// 卡片库按需创建并常驻（与旧行为一致，覆盖模式下持有独立连接）；
    /// 库访问用 <see cref="_storeGate"/> 串行 —— 本方法在后台跑的同时，
    /// 桥接层「保存卡片后刷新」可能在 UI 线程同步走到同一个库对象。
    /// </remarks>
    /// <returns>构建结果：卡片快照、应注册的计划与未设/未迁移/组合无效三类计数；库不可用时返回 <see cref="NavCardBuild.Unavailable"/>。</returns>
    private NavCardBuild BuildFromStore()
    {
        lock (_storeGate)
        {
            string? storeError = null;
            if (_store is null)
            {
                (NavigationCardStore? store, string? error) = NavigationCardStore.Create();
                _store = store;
                storeError = error;
            }

            if (_store is null)
            {
                return NavCardBuild.Unavailable(storeError);
            }

            List<NavigationCard> rows;
            try
            {
                rows = _store.QueryEnabled();
            }
            catch (Exception ex)
            {
                // 查询失败按「库不可用」处理；不抛 —— 后台路径由调用方记日志
                return NavCardBuild.Unavailable(ex.Message);
            }

            List<NavCardHotkey> cards = [];
            List<NavCardPlan> plans = [];
            int notMigrated = 0;
            int notSet = 0;
            int badCombo = 0;

            foreach (NavigationCard card in rows)
            {
                // 🔴 只认 KeyboardValue 非空的行（存量第 4、6、9 行 Shortcut 有值而它为 NULL，
                //    本来就不生效，照留）
                if (string.IsNullOrWhiteSpace(card.KeyboardValue))
                {
                    notSet++;
                    continue;
                }

                // 🔴 路由解析不出 = 页面无落点 → 不注册（见类型注释），但卡片仍返回给前端
                string? route = LegacyPageRoutes.TryResolve(card.Name);
                HotkeyCode shortcut = HotkeyCode.Parse(card.Shortcut);

                // 标题只保留**词条 key**（存量中文行按路由推导），事件与日志都不再携带界面文案
                string titleKey = !string.IsNullOrEmpty(card.Title)
                    && card.Title.StartsWith(RouteTitleKey.Prefix, StringComparison.Ordinal)
                    ? card.Title
                    : RouteTitleKey.TryFromRoute(route) ?? string.Empty;

                var snapshot = new NavCardHotkey(card.Id, card.Name ?? string.Empty, titleKey, route, card.KeyboardValue, card.Shortcut ?? string.Empty);
                cards.Add(snapshot);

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

                plans.Add(new NavCardPlan(snapshot, new GlobalHotkey(
                    $"{NamePrefix}{card.Id}",
                    shortcut.ToModifierKeys(),
                    KeyInterop.KeyFromVirtualKey(shortcut.Code))));
            }

            return new NavCardBuild(true, null, cards, plans, notSet, notMigrated, badCombo);
        }
    }

    /// <summary>
    /// 应用一批构建结果：先全部注销再按计划注册。**必须在 UI 线程调用**。
    /// </summary>
    /// <remarks>
    /// 库不可用（<see cref="NavCardBuild.StoreAvailable"/>=false）时清空注册并记录原因 ——
    /// 与旧行为一致；可用时注册成功后把快照落盘到热键缓存，供下次启动「缓存先行」。
    /// </remarks>
    /// <param name="build"><see cref="BuildFromStore"/> 在后台解析出的构建结果。</param>
    private void ApplyBuildOnUi(NavCardBuild build)
    {
        ApplyCore(
            build.Cards,
            build.Plans,
            build.NotSet,
            build.NotMigrated,
            build.BadCombo,
            build.StoreAvailable,
            build.StoreError,
            fromCache: false);
    }

    /// <summary>
    /// 注册核心（<see cref="_gate"/> 内）：注销全部 → 注册计划内的组合键 → 更新快照与摘要。
    /// </summary>
    /// <param name="cards">全部卡片快照（含不注册的，供热键命中回推与前端投影）。</param>
    /// <param name="plans">应注册的计划。</param>
    /// <param name="notSet">未设快捷键条数（构建期已知）。</param>
    /// <param name="notMigrated">页面未迁移条数（构建期已知）。</param>
    /// <param name="badCombo">组合无效条数（构建期已知）。</param>
    /// <param name="storeAvailable">库是否可用（缓存路径恒 true）。</param>
    /// <param name="storeError">库不可用原因。</param>
    /// <param name="fromCache">是否来自缓存（影响摘要文案与是否落盘）。</param>
    private void ApplyCore(
        IReadOnlyList<NavCardHotkey> cards,
        IReadOnlyList<NavCardPlan> plans,
        int notSet,
        int notMigrated,
        int badCombo,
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

            if (!storeAvailable)
            {
                // 说明里带上真实原因（连不上 / 建表失败 / 未配置），别一律报"未配置"
                LastRefreshSummary = storeError is null
                    ? "卡片库不可用，卡片热键未注册"
                    : $"卡片库不可用，卡片热键未注册（{storeError}）";
                LastStats = new NavCardHotkeyStats(false, 0, 0, 0, 0, 0, storeError);
                _cards = [];
                return;
            }

            int registered = 0;
            int blocked = 0;

            foreach (NavCardPlan plan in plans)
            {
                if (_hotkeys.TryRegister(plan.Hotkey, out string? error))
                {
                    _registeredNames.Add(plan.Hotkey.Name);
                    registered++;
                }
                else
                {
                    blocked++;
                    AppLog.Info($"[导航卡片] 热键被占用：{plan.Hotkey.Name} {plan.Hotkey.DisplayText} — {error}");
                }
            }

            _cards = cards.ToList();
            LastRefreshSummary = fromCache
                ? string.Create(
                    CultureInfo.InvariantCulture,
                    $"卡片热键：缓存恢复 {registered}，页面未迁移 {notMigrated}，组合无效 {badCombo}，被占用 {blocked}（后台查库校正中）")
                : string.Create(
                    CultureInfo.InvariantCulture,
                    $"卡片热键：注册 {registered}，未设快捷键 {notSet}，页面未迁移 {notMigrated}，组合无效 {badCombo}，被占用 {blocked}");
            LastStats = new NavCardHotkeyStats(true, registered, notSet, notMigrated, badCombo, blocked, null);

            // 查库路径注册成功后落盘缓存；缓存恢复路径不要再写回（内容相同，白一次 IO）
            if (!fromCache)
            {
                HotkeyCacheFile.SaveNavCards(_cards
                    .Select(static c => new NavCardCacheEntry(c.Id, c.LegacyPageName, c.TitleKey, c.Route, c.DisplayText, c.Shortcut))
                    .ToList());
            }
        }
    }

    /// <summary>
    /// 按注册名查卡片（热键命中时用）。
    /// </summary>
    /// <param name="hotkeyName">形如 <c>navcard:5</c>。</param>
    /// <returns>命中的卡片快照；名称前缀不符、编号解不出或当前无该卡片时返回 <see langword="null"/>。</returns>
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

    /// <summary>
    /// 释放卡片库（覆盖模式下它持有独立连接）。
    /// </summary>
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
