using Yuandl.DevTools.Interop;
using Yuandl.DevTools.Models;
using Yuandl.DevTools.Services.Data;
using Yuandl.DevTools.Services.Home;
using Yuandl.Entity.Enums;
using Yuandl.Entity.Models;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 「概览」页导航卡片（§6.60）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么走宿主</b>：① 卡片数据在远程 TiDB；② **全局热键**只能在宿主注册
/// （Win32 <c>RegisterHotKey</c> 需要窗口句柄，网页侧拿不到"其他程序前台时"的按键）；
/// ③ 组合键 → 键名 / 文本的换算必须只有一份实现（<see cref="HotkeyCode"/>），
/// 否则写进 <c>NavigationCard.KeyboardValue</c> 的值就会与全局热键的匹配值漂移。
/// </para>
/// <para>
/// <b>留给前端的部分</b>：卡片墙布局与省略显示（纯展示）、快捷键对话框的**按键捕获**
/// （<c>keydown</c> 只上报「按了哪些修饰键 + 主键码」，**不做任何命名与校验**）、
/// 未迁移卡片的提示文案。
/// </para>
/// <para>
/// 🔴 <b>【按键上报契约】</b>：快捷键捕获用对话框打开期间的 <c>keydown</c> ——
/// 只在本程序获得焦点时才收得到。这是**收窄**，但正好符合语义：设置快捷键时对话框必然持有焦点，
/// 全局钩子路径在这里没有额外收益，反而会让"别的程序里的打字"污染对话框。
/// 已在 README §6.60 登记为等价改写。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>导航卡片库与热键注册表的共用锁（两者总是成对读写）。</summary>
    private readonly object _homeGate = new();

    private NavigationCardStore? _navCardStore;
    private NavigationCardHotkeys? _navCardHotkeys;

    /// <summary>
    /// 取卡片墙数据（含解析好的路由、字形码位、快捷键与全局热键注册状态）。
    /// </summary>
    /// <remarks>
    /// 一次往返给齐前端要画的全部东西，页面不用再为每张卡片发请求。
    /// </remarks>
    public Task<string> HomeCards()
    {
        lock (_homeGate)
        {
            (NavigationCardStore? store, string? dbError) = ResolveNavCardStoreLocked();
            if (store is null)
            {
                return Task.FromResult(FailDbNotConfigured(dbError));
            }

            NavigationCardHotkeys? hotkeys = ResolveNavCardHotkeysLocked();
            List<object> cards = store.QueryEnabled()
                .Select(card => ProjectCard(card, hotkeys))
                .ToList<object>();

            return Task.FromResult(BridgeResult.OkJson(new
            {
                db = store.Target,
                hotkeys = hotkeys?.LastRefreshSummary ?? "卡片热键服务未初始化",
                cards,
            }));
        }
    }

    /// <summary>
    /// 解析一段快捷键 JSON（前端 <c>keydown</c> 上报的原始按键），返回展示与校验所需的一切。
    /// </summary>
    /// <param name="json"><c>{ win, ctrl, alt, shift, code }</c>。</param>
    /// <remarks>
    /// 键名与文本**只在宿主算**：这样对话框上显示的键名、保存进
    /// <c>KeyboardValue</c> 的文本、全局热键的匹配值三者来自同一份代码，不可能漂移。
    /// </remarks>
    public Task<string> HomeDescribeShortcut(string json)
    {
        HotkeyCode shortcut = HotkeyCode.Parse(json);
        List<object> keys = shortcut.GetKeysList();

        return Task.FromResult(BridgeResult.OkJson(new
        {
            keys,
            text = shortcut.ToString(),
            valid = shortcut.IsValid(),
            isEmpty = shortcut.IsEmpty(),
            // 0 个键或 1 个键都禁用保存；有效组合或空组合才允许保存
            savable = (shortcut.IsValid() || shortcut.IsEmpty()) && keys.Count > 0,
            singleNonModifier = keys.Count == 1 && !shortcut.Ctrl && !shortcut.Alt
                && !shortcut.Shift && !shortcut.Win,
            altGr = shortcut.ShouldWarnAltGr(),
            // 辅助功能键（Tab / Shift+Tab）：不算"无效"，只是不占用
            accessible = shortcut.IsAccessibleShortcut(),
            // 是否按下了主键 —— 有主键时才动保存按钮与错误态
            hasMainKey = shortcut.Code > 0,
        }));
    }

    /// <summary>
    /// 保存某张卡片的快捷键（含重复校验、只更新三列、随即重建全局热键）。
    /// </summary>
    /// <param name="id">卡片主键。</param>
    /// <param name="json">快捷键 JSON；<c>{}</c> 表示清空。</param>
    /// <remarks>
    /// 对应 <c>HomePageViewModel.OnHotkeyChanged</c>（<c>:113-138</c>）：
    /// ① 重复校验以 <see cref="HotkeyCode.ToString"/> 文本为唯一键、排除自身；
    /// ② 只提交 <c>Shortcut</c> / <c>KeyboardValue</c> / <c>ModifyTime</c> 三列
    /// （🔴 不能 <c>Updateable(entity)</c> 一把梭，未提交列会以默认值落库）；
    /// ③ 保存后需"重建全局热键 + 前端重拉卡片"。
    /// </remarks>
    public Task<string> HomeSetShortcut(string id, string json)
    {
        if (!TryReadId(id, out int cardId))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidId", $"卡片 ID 不合法：{id}"));
        }

        HotkeyCode shortcut = HotKeyCodeOrEmpty(json);

        lock (_homeGate)
        {
            (NavigationCardStore? store, string? dbError) = ResolveNavCardStoreLocked();
            if (store is null)
            {
                return Task.FromResult(FailDbNotConfigured(dbError));
            }

            // 与旧 ComboIsValid 同一条规则：有效组合，或干脆清空
            if (!shortcut.IsValid() && !shortcut.IsEmpty())
            {
                return Task.FromResult(BridgeResult.FailJson(
                    "InvalidShortcut",
                    "快捷键无效：须含 Ctrl / Alt / Shift / Win 之一，且带主键（Tab 与 Shift+Tab 是辅助功能键，不可占用）"));
            }

            string keyboardValue = shortcut.ToString();
            if (!string.IsNullOrEmpty(keyboardValue)
                && store.IsKeyboardValueTaken(keyboardValue, cardId))
            {
                // 提示文案逐字对齐旧 Notification.Error("友情提示", "快捷键设置重复")
                return Task.FromResult(BridgeResult.FailJson("HotkeyDuplicate", "快捷键设置重复"));
            }

            if (!store.UpdateShortcut(cardId, shortcut.ToJson(), keyboardValue))
            {
                return Task.FromResult(BridgeResult.FailJson("NotFound", $"找不到卡片 {cardId}"));
            }

            // 热键注册必须回 UI 线程（RegisterHotKey 投递到注册线程的消息队列）
            string summary = RefreshNavCardHotkeysOnUi();

            NavigationCard? updated = store
                .QueryEnabled()
                .FirstOrDefault(c => c.Id == cardId);

            return Task.FromResult(BridgeResult.OkJson(new
            {
                card = updated is null ? null : ProjectCard(updated, ResolveNavCardHotkeysLocked()),
                hotkeys = summary,
            }));
        }
    }

    /// <summary>
    /// 取**当前页**在导航卡片里的状态（页头「加入收藏」按钮画什么、点了做什么）。
    /// </summary>
    /// <param name="route">前端当前路由 path，如 <c>/utility/adb</c>。</param>
    /// <remarks>
    /// <para>
    /// 对应旧 <c>MainWindowViewModel.Navigate</c> 里给 <c>SelectedItem</c> 打的三个标记：
    /// <c>IsSystem</c>（<c>ToolType == Node</c>）、<c>IsFollow</c>（<c>Queryable&lt;NavigationCard&gt;().Any(a =&gt; a.Name == …)</c>）。
    /// 前端据此决定「星标是否点亮」「按钮是否显示」。
    /// </para>
    /// <para>
    /// 🔴 <b>为什么由宿主算而不是前端算</b>：收藏键是 <c>NavigationCard.Name</c>（旧页面类名），
    /// 前端只有路由 —— 路由 → 类名 的映射表（<see cref="LegacyPageRoutes.TryResolveName"/>）
    /// 与「类名 → 标题/图标/组」的元数据表（<see cref="LegacyPageCatalog"/>）都只在宿主，
    /// 前端自己拼就等于复制这两张表，必然漂移。
    /// </para>
    /// <para>
    /// <b>未迁移页也照常可用</b>：这类路由在 <see cref="LegacyPageRoutes"/> 里查不到类名
    /// （如 <c>RecorderPage</c> 尚无落点），此时回 <c>known:false</c>，
    /// 前端据此**隐藏**收藏按钮 —— 没有落点的页面谈不上"收藏后能点开"。
    /// </para>
    /// </remarks>
    public Task<string> HomePageState(string route, string title = "")
    {
        string? legacyName = LegacyPageRoutes.TryResolveName(route);
        LegacyPageMeta? meta = LegacyPageCatalog.Find(legacyName);

        if (legacyName is null || meta is null)
        {
            // 首页 / 未迁移路由：以路由路径本身为收藏键（Name=route），
            // 标题用前端传入的 route.meta.title —— 未迁移页同样可收藏。
            lock (_homeGate)
            {
                (NavigationCardStore? store, string? dbError) = ResolveNavCardStoreLocked();
                NavigationCard? card = store?.FindByName(route);
                bool favorited = card is not null;

                return Task.FromResult(BridgeResult.OkJson(new
                {
                    known = true,
                    route,
                    name = (string?)route,
                    title,
                    isSystem = false,
                    favorited,
                    cardId = card?.Id,
                    dbAvailable = store is not null,
                    dbError,
                    hotkey = card is null
                        ? null
                        : HotkeyCode.Parse(card.Shortcut).ToString(),
                    hotkeyRegistered = false,
                }));
            }
        }

        lock (_homeGate)
        {
            (NavigationCardStore? store, string? dbError) = ResolveNavCardStoreLocked();
            NavigationCard? card = store?.FindByName(legacyName);
            bool favorited = card is not null;

            return Task.FromResult(BridgeResult.OkJson(new
            {
                known = true,
                route,
                name = legacyName,
                title = meta.Title,
                description = meta.Description,
                iconFluent = meta.Icon,
                iconGlyph = NavCardIcons.Resolve(route, meta.Icon),
                toolType = meta.ToolType.ToString(),
                isSystem = meta.IsSystem,
                favorited,
                cardId = card?.Id,
                dbAvailable = store is not null,
                dbError,
                // 该卡片当前的全局热键注册情况（页头按钮的 tooltip 用得上）
                hotkey = card is null
                    ? null
                    : HotkeyCode.Parse(card.Shortcut).ToString(),
                hotkeyRegistered = card is not null
                    && ResolveNavCardHotkeysLocked() is { } hk
                    && hk.Registered.Any(h => h.Id == card.Id),
            }));
        }
    }

    /// <summary>
    /// 切换**当前页**的收藏状态（页头星标点击）。
    /// </summary>
    /// <param name="route">前端当前路由 path。</param>
    /// <remarks>
    /// <para>
    /// 逐条对齐旧 <c>MainWindowViewModel.OnFollowButton</c>（<c>:272-303</c>）：
    /// 已存在 → 按 <c>Name</c> 删行 + <c>IsFollow = false</c>；
    /// 不存在 → 插入新行（<c>Status=true / IsFollow=true / Title / Description / Icon / ToolType / Shortcut={}</c>）
    /// 并回读自增主键，<c>Id &gt; 0</c> 才算成功。
    /// </para>
    /// <para>
    /// 🔴 <b>系统页（<c>ToolType == Node</c>）直接拒绝</b>：前端对这类页
    /// 隐藏收藏按钮 —— 这里再挡一道，避免任何旁路把「首页」收藏成卡片。
    /// </para>
    /// <para>
    /// <b>收藏后顺手重建全局热键</b>：新卡片 <c>KeyboardValue</c> 为空，注册表不会多出条目；
    /// 但删除收藏会连带注销原热键 —— 不重建的话，那个组合键会一直被占着却没人响应。
    /// </para>
    /// </remarks>
    public Task<string> HomeToggleFavorite(string route, string title = "")
    {
        string? legacyName = LegacyPageRoutes.TryResolveName(route);
        LegacyPageMeta? meta = LegacyPageCatalog.Find(legacyName);

        // 未迁移路由：以路由路径为收藏键（Name=route），图标空串走兜底字形，
        // 工具组给 Converters（非 Node，不会命中系统页拒绝）。
        if (legacyName is null || meta is null)
        {
            if (string.IsNullOrWhiteSpace(route) || route == "/")
            {
                return Task.FromResult(BridgeResult.FailJson("SystemPage", "系统页面不支持收藏"));
            }

            lock (_homeGate)
            {
                (NavigationCardStore? store, string? dbError) = ResolveNavCardStoreLocked();
                if (store is null)
                {
                    return Task.FromResult(FailDbNotConfigured(dbError));
                }

                bool existed = store.ExistsByName(route);
                bool favorited;
                if (existed)
                {
                    store.RemoveFavorite(route);
                    favorited = false;
                }
                else
                {
                    int newId = store.AddFavorite(
                        route,
                        string.IsNullOrWhiteSpace(title) ? route : title,
                        string.Empty,
                        string.Empty,
                        PageToolEnum.Converters,
                        isSystem: false);
                    favorited = newId > 0;
                }

                string summary = RefreshNavCardHotkeysOnUi();
                NavigationCard? card = store.FindByName(route);

                return Task.FromResult(BridgeResult.OkJson(new
                {
                    route,
                    name = route,
                    title = string.IsNullOrWhiteSpace(title) ? route : title,
                    favorited,
                    card = card is null ? null : ProjectCard(card, ResolveNavCardHotkeysLocked()),
                    hotkeys = summary,
                }));
            }
        }

        if (meta.IsSystem)
        {
            return Task.FromResult(BridgeResult.FailJson("SystemPage", "系统页面不支持收藏"));
        }

        lock (_homeGate)
        {
            (NavigationCardStore? store, string? dbError) = ResolveNavCardStoreLocked();
            if (store is null)
            {
                return Task.FromResult(FailDbNotConfigured(dbError));
            }

            bool existed = store.ExistsByName(legacyName);
            bool favorited;

            if (existed)
            {
                store.RemoveFavorite(legacyName);
                favorited = false;
            }
            else
            {
                int newId = store.AddFavorite(
                    legacyName,
                    meta.Title,
                    meta.Description,
                    meta.Icon,
                    meta.ToolType,
                    meta.IsSystem);
                favorited = newId > 0;
            }

            // 热键注册必须回 UI 线程（RegisterHotKey 投递到注册线程的消息队列）。
            string summary = RefreshNavCardHotkeysOnUi();

            NavigationCard? card = store.FindByName(legacyName);

            return Task.FromResult(BridgeResult.OkJson(new
            {
                route,
                name = legacyName,
                title = meta.Title,
                favorited,
                // 收藏成功后回卡片投影（前端可直接把它并进卡片墙，不必整表重拉）
                card = card is null ? null : ProjectCard(card, ResolveNavCardHotkeysLocked()),
                hotkeys = summary,
            }));
        }
    }

    /// <summary>把卡片投影成前端渲染所需的形状（JSON 键 camelCase）。</summary>
    private static object ProjectCard(NavigationCard card, NavigationCardHotkeys? hotkeys)
    {
        HotkeyCode shortcut = HotkeyCode.Parse(card.Shortcut);
        // 路由键卡片（未迁移页收藏，Name = 路由路径）：TryResolve 查不到时直接把 Name 当路由。
        string? route = LegacyPageRoutes.TryResolve(card.Name)
            ?? (card.Name.StartsWith('/') ? card.Name : null);
        bool registered = hotkeys is not null && route is not null
            && hotkeys.Registered.Any(h => h.Id == card.Id);

        return new
        {
            id = card.Id,
            name = card.Name,
            title = card.Title,
            description = card.Description,
            iconFluent = card.Icon,
            // 路由级优先：卡片与侧边栏同功能项必须是同一个图标（见 NavCardIcons 注释）
            iconGlyph = NavCardIcons.Resolve(route, card.Icon),
            iconKnown = !NavCardIcons.IsFallback(route, card.Icon),
            route,
            migrated = route is not null,
            keys = shortcut.GetKeysList(),
            keysText = shortcut.ToString(),
            keyboardValue = card.KeyboardValue,
            shortcutJson = shortcut.ToJson(),
            hotkeyRegistered = registered,
        };
    }

    /// <summary>解析快捷键 JSON；空 / 非对象一律回空组合（保存端再做有效性判定）。</summary>
    private static HotkeyCode HotKeyCodeOrEmpty(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new HotkeyCode();
        }

        return HotkeyCode.Parse(json);
    }

    /// <summary>取（或建）卡片库。调用方须持 <see cref="_homeGate"/>。</summary>
    /// <returns>失败（数据库未配置）时 <c>Store</c> 为空、<c>Error</c> 给出脱敏原因。</returns>
    private (NavigationCardStore? Store, string? Error) ResolveNavCardStoreLocked()
    {
        if (_navCardStore is not null)
        {
            return (_navCardStore, null);
        }

        (NavigationCardStore? store, string? error) = NavigationCardStore.Create();
        _navCardStore = store;
        return (store, error);
    }

    /// <summary>取（或建）卡片热键注册表。调用方须持 <see cref="_homeGate"/>。</summary>
    private NavigationCardHotkeys? ResolveNavCardHotkeysLocked()
    {
        if (_navCardHotkeys is not null)
        {
            return _navCardHotkeys;
        }

        if (_hotkeys is null)
        {
            return null;
        }

        _navCardHotkeys = new NavigationCardHotkeys(_hotkeys);
        return _navCardHotkeys;
    }

    /// <summary>回 UI 线程重建卡片热键，返回诊断摘要（失败不抛，返回失败说明）。</summary>
    private string RefreshNavCardHotkeysOnUi()
    {
        NavigationCardHotkeys? hotkeys;
        lock (_homeGate)
        {
            hotkeys = ResolveNavCardHotkeysLocked();
        }

        if (hotkeys is null)
        {
            return "全局热键服务未初始化，卡片热键未注册";
        }

        try
        {
            _dispatcher.Invoke(hotkeys.RefreshOnUi);
            return hotkeys.LastRefreshSummary;
        }
        catch (Exception ex)
        {
            return $"卡片热键重建失败：{ex.Message}";
        }
    }
}
