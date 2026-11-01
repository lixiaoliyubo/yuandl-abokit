// 【宿主桥接】Yuandl.DevTools/Bridge/common/NativeBridge.Home.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Windows.Input;
using Yuandl.Platform.Interop;
using Yuandl.Platform.Models;
using Yuandl.Services.Data;
using Yuandl.Services.Desktop.Home;
using Yuandl.DevTools.Web;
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
    /// <summary>
    /// 导航卡片库与热键注册表的共用锁（两者总是成对读写）。
    /// </summary>
    private readonly object _homeGate = new();

    /// <summary>
    /// 全局键盘钩子是否处于激活状态（键鼠录制期间）。
    /// </summary>
    /// <remarks>
    /// 🔴 需求（用户明确要求）：「如果有全局钩子应该忽略不处理」。
    /// 钩子那条通道捕获的按键**只归录制流** —— 不允许流进快捷键设置，
    /// 否则"在别的程序里打的字"会被误当成用户想设置的组合键。
    /// <para>
    /// 这里只读**已存在**的会话（<c>_mouseKeySession?</c>），不触发懒创建 ——
    /// 没人用过键鼠录制就不该为它凭空造一个会话。
    /// </para>
    /// </remarks>
    private bool GlobalHookActive => _mouseKeySession?.IsRecording == true;

    /// <summary>
    /// 导航卡片库实例；<c>null</c> 表示尚未连接（由 <see cref="ResolveNavCardStoreLocked"/> 懒建）。
    /// </summary>
    private NavigationCardStore? _navCardStore;

    /// <summary>
    /// 导航卡片的全局热键注册表；<c>null</c> 表示尚未建立或热键服务未就绪。
    /// </summary>
    private NavigationCardHotkeys? _navCardHotkeys;

    /// <summary>
    /// 取卡片墙数据（含解析好的路由、字形码位、快捷键与全局热键注册状态）。
    /// </summary>
    /// <returns><c>{ db, hotkeysKey, hotkeysParams, cards }</c> 的 JSON；数据库未配置时为失败 JSON。</returns>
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

            NavCardHotkeyStats stats = hotkeys?.LastStats ?? NavCardHotkeyStats.NotRefreshed;

            return Task.FromResult(BridgeResult.OkJson(new
            {
                db = store.Target,
                // 🔴 热键摘要只回**词条 key + 参数**，界面文案由前端按当前语言渲染
                hotkeysKey = stats.MessageKey,
                hotkeysParams = stats.Params,
                cards,
            }));
        }
    }

    /// <summary>
    /// 解析一段快捷键 JSON（前端 <c>keydown</c> 上报的原始按键），返回展示与校验所需的一切。
    /// </summary>
    /// <param name="json"><c>{ win, ctrl, alt, shift, code }</c>。</param>
    /// <returns>描述结果的 JSON：键序列、组合键文本、可保存性判定；录制期间（全局钩子激活）返回 <c>ignored=true</c> 的空结果。</returns>
    /// <remarks>
    /// 键名与文本**只在宿主算**：这样对话框上显示的键名、保存进
    /// <c>KeyboardValue</c> 的文本、全局热键的匹配值三者来自同一份代码，不可能漂移。
    /// </remarks>
    public Task<string> HomeDescribeShortcut(string json)
    {
        // 🔴 需求（用户明确要求）：「如果有全局钩子应该忽略不处理」。
        //    键鼠录制期间宿主挂着 WH_KEYBOARD_LL 全局钩子，那条通道捕获的按键
        //    归「录制流」所有 —— 一律不进快捷键设置。
        if (GlobalHookActive)
        {
            return Task.FromResult(BridgeResult.OkJson(new
            {
                keys = Array.Empty<object>(),
                text = string.Empty,
                valid = false,
                isEmpty = true,
                savable = false,
                singleNonModifier = false,
                altGr = false,
                accessible = false,
                hasMainKey = false,
                tooFewKeys = false,
                systemReserved = false,
                reservedKey = (string?)null,
                ignored = true,
                ignoredReason = "globalHook",
            }));
        }

        HotkeyCode shortcut = HotkeyCode.Parse(json);
        List<object> keys = shortcut.GetKeysList();
        string? reservedKey = shortcut.GetSystemReservedReason();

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
            // 🔴 键数不足下限（两个键的组合，如 Ctrl+F）：
            //    前端据此显示「请至少用三个键」而不是笼统的「快捷键无效」。
            tooFewKeys = shortcut.HasTooFewKeys(),
            // 🔴 系统级保留组合（如 Ctrl+Shift+Esc / Alt+Tab / Win+E）：
            //    前端据此显示「该组合被系统占用」并禁用保存。
            //    回传的是**稳定标识**而不是成品文案 —— 界面文案走 i18n 词条。
            systemReserved = reservedKey is not null,
            reservedKey,
            ignored = false,
            ignoredReason = (string?)null,
        }));
    }

    /// <summary>
    /// 保存某张卡片的快捷键（含重复校验、只更新三列、随即重建全局热键）。
    /// </summary>
    /// <param name="id">卡片主键。</param>
    /// <param name="json">快捷键 JSON；<c>{}</c> 表示清空。</param>
    /// <returns>成功为 <c>{ card, hotkeysKey, hotkeysParams }</c> 的 JSON；主键非法 / 键数不足 / 系统保留 / 重复 / 已被占用 / 落库失败时为失败 JSON（含错误码）。</returns>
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
            return Task.FromResult(BridgeResult.FailJson("InvalidId", string.Empty, "pages.host.errors.InvalidId"));
        }

        HotkeyCode shortcut = HotKeyCodeOrEmpty(json);

        // 🔴 需求（用户明确要求）：「如果有全局钩子应该忽略不处理」。
        //    录制期间全局钩子那条通道的按键归录制流所有，不允许拿来设快捷键。
        if (GlobalHookActive)
        {
            return Task.FromResult(BridgeResult.FailJson("GlobalHookActive", string.Empty, "pages.host.errors.GlobalHookActive"));
        }

        lock (_homeGate)
        {
            (NavigationCardStore? store, string? dbError) = ResolveNavCardStoreLocked();
            if (store is null)
            {
                return Task.FromResult(FailDbNotConfigured(dbError));
            }

            // 🔴 系统级保留组合（Ctrl+Shift+Esc / Alt+Tab / Win+E …）：
            //    单独给一个错误码，前端据此显示「该组合被系统占用」而不是笼统的「无效快捷键」。
            //    需求（用户明确要求）：「不能占用电脑快捷键」。
            if (!shortcut.IsEmpty() && shortcut.GetSystemReservedReason() is not null)
            {
                return Task.FromResult(BridgeResult.FailJson("SystemReservedShortcut", string.Empty, "pages.host.errors.SystemReservedShortcut"));
            }

            // 🔴 键数不足（两个键的组合，如 Ctrl+F）：
            //    单独给一个错误码，前端据此显示「请至少用三个键」而不是笼统的「无效快捷键」。
            //    需求（用户明确要求，2026-10-30）：「两个组合直接拦截，会跟系统冲突」。
            if (!shortcut.IsEmpty() && shortcut.HasTooFewKeys())
            {
                return Task.FromResult(BridgeResult.FailJson("HotkeyTooFewKeys", string.Empty, "pages.host.errors.HotkeyTooFewKeys"));
            }

            // 与旧 ComboIsValid 同一条规则：有效组合，或干脆清空
            if (!shortcut.IsValid() && !shortcut.IsEmpty())
            {
                return Task.FromResult(BridgeResult.FailJson("InvalidShortcut", string.Empty, "pages.host.errors.InvalidShortcut"));
            }

            string keyboardValue = shortcut.ToString();
            if (!string.IsNullOrEmpty(keyboardValue)
                && store.IsKeyboardValueTaken(keyboardValue, cardId))
            {
                // 提示文案逐字对齐旧 Notification.Error("友情提示", "快捷键设置重复")
                return Task.FromResult(BridgeResult.FailJson("HotkeyDuplicate", string.Empty, "pages.host.errors.HotkeyDuplicate"));
            }

            // 🔴 真值探测：这个组合是不是**已经被别的程序**抢占了？
            //    静态名单只覆盖 Windows 自己的保留键；第三方 App 抢占的组合静态查不出来。
            //    不探的后果：用户保存成功、热键却注册不上 → "按了永远没反应"，且没有任何提示。
            if (!string.IsNullOrEmpty(keyboardValue) && ProbeHotkeyOccupied(shortcut, out string? occupyError))
            {
                return Task.FromResult(BridgeResult.FailJson(
                    "HotkeyOccupied",
                    occupyError ?? string.Empty,
                    "pages.host.errors.HotkeyOccupied"));
            }

            if (!store.UpdateShortcut(cardId, shortcut.ToJson(), keyboardValue))
            {
                return Task.FromResult(BridgeResult.FailJson("NotFound", string.Empty, "pages.host.errors.NotFound"));
            }

            // 热键注册必须回 UI 线程（RegisterHotKey 投递到注册线程的消息队列）
            NavCardHotkeyStats stats = RefreshNavCardHotkeysOnUi();

            NavigationCard? updated = store
                .QueryEnabled()
                .FirstOrDefault(c => c.Id == cardId);

            return Task.FromResult(BridgeResult.OkJson(new
            {
                card = updated is null ? null : ProjectCard(updated, ResolveNavCardHotkeysLocked()),
                hotkeysKey = stats.MessageKey,
                hotkeysParams = stats.Params,
            }));
        }
    }

    /// <summary>
    /// 取**当前页**在导航卡片里的状态（页头「加入收藏」按钮画什么、点了做什么）。
    /// </summary>
    /// <param name="route">前端当前路由 path，如 <c>/utility/adb</c>。</param>
    /// <param name="title">**已不消费**（旧版由前端传入当前语言标题）。保留参数是为了不改桥接调用签名；标题现在由 <see cref="RouteTitleKey"/> 从路由推导成词条 key。</param>
    /// <returns>页面状态 JSON：是否已知路由、词条 key、是否系统页、是否已收藏、卡片主键与当前热键；<c>dbError</c> 非空表示数据库不可用。</returns>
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
                    // 🔴 标题只回**词条 key**，文案由前端按当前语言渲染
                    titleKey = RouteTitleKey.TryFromRoute(route),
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
                // 🔴 标题只回**词条 key**；描述已迁前端 `pages.homeCardDesc.<key>`
                titleKey = RouteTitleKey.TryFromRoute(route),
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
    /// <param name="title">**已不消费**（旧版由前端传入当前语言标题）。保留参数是为了不改桥接调用签名；写库的 <c>Title</c> 现在只存词条 key（见 <see cref="RouteTitleKey"/>）。</param>
    /// <returns>成功为 <c>{ route, name, titleKey, favorited, card, hotkeysKey, hotkeysParams }</c> 的 JSON；系统页 / 数据库未配置时为失败 JSON。</returns>
    /// <remarks>
    /// <para>
    /// 逐条对齐旧 <c>MainWindowViewModel.OnFollowButton</c>（<c>:272-303</c>）：
    /// 已存在 → 按 <c>Name</c> 删行 + <c>IsFollow = false</c>；
    /// 不存在 → 插入新行（<c>Status=true / IsFollow=true / Title / Icon / ToolType / Shortcut={}</c>；
    /// <c>Description</c> 已停用，写空串）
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
                return Task.FromResult(BridgeResult.FailJson("SystemPage", string.Empty, "pages.host.errors.SystemPage"));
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
                    // 🔴 Title 列只存**词条 key**：界面文案由前端按当前语言解析，库里不留中文。
                    //    路由推导不出 key 时才退回路由本身（只影响未登记的新页面）。
                    int newId = store.AddFavorite(
                        route,
                        RouteTitleKey.TryFromRoute(route) ?? route,
                        string.Empty,
                        string.Empty,
                        PageToolEnum.Converters,
                        isSystem: false);
                    favorited = newId > 0;
                }

                NavCardHotkeyStats stats = RefreshNavCardHotkeysOnUi();
                NavigationCard? card = store.FindByName(route);

                return Task.FromResult(BridgeResult.OkJson(new
                {
                    route,
                    name = route,
                    // 🔴 未迁移页也写词条 key（按路由推导），库里不再存界面文案
                    titleKey = RouteTitleKey.TryFromRoute(route),
                    favorited,
                    card = card is null ? null : ProjectCard(card, ResolveNavCardHotkeysLocked()),
                    hotkeysKey = stats.MessageKey,
                    hotkeysParams = stats.Params,
                }));
            }
        }

        if (meta.IsSystem)
        {
            return Task.FromResult(BridgeResult.FailJson("SystemPage", string.Empty, "pages.host.errors.SystemPage"));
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
                // 🔴 Title 列只存**词条 key**（`pages.routeTitles.<key>`），描述不再写库
                int newId = store.AddFavorite(
                    legacyName,
                    RouteTitleKey.TryFromRoute(route) ?? string.Empty,
                    string.Empty,
                    meta.Icon,
                    meta.ToolType,
                    meta.IsSystem);
                favorited = newId > 0;
            }

            // 热键注册必须回 UI 线程（RegisterHotKey 投递到注册线程的消息队列）。
            NavCardHotkeyStats stats = RefreshNavCardHotkeysOnUi();

            NavigationCard? card = store.FindByName(legacyName);

            return Task.FromResult(BridgeResult.OkJson(new
            {
                route,
                name = legacyName,
                titleKey = RouteTitleKey.TryFromRoute(route),
                favorited,
                // 收藏成功后回卡片投影（前端可直接把它并进卡片墙，不必整表重拉）
                card = card is null ? null : ProjectCard(card, ResolveNavCardHotkeysLocked()),
                hotkeysKey = stats.MessageKey,
                hotkeysParams = stats.Params,
            }));
        }
    }

    /// <summary>
    /// 解析卡片的标题**词条 key**。
    /// </summary>
    /// <param name="card">卡片行。</param>
    /// <param name="route">已解析出的前端路由（可为空）。</param>
    /// <returns>词条 key（形如 <c>pages.routeTitles.&lt;key&gt;</c>）；库里的存量中文标题会按路由重新推导，推不出时返回 <c>null</c>。</returns>
    /// <remarks>
    /// <para>
    /// 新写入的行 <c>Title</c> 已经是 <c>pages.routeTitles.&lt;key&gt;</c>，直接采用。
    /// </para>
    /// <para>
    /// 🔴 <b>存量行兼容</b>：远程库里历史行的 <c>Title</c> 仍是中文标题。
    /// 这里不做「像不像 key」的模糊判断，而是明确地：只要不是词条前缀开头，
    /// 就按**路由**重新推导 key —— 路由是确定性映射，不会把中文误当 key，
    /// 也不会让存量卡片显示成空白。等库完成一次性迁移后，该分支自然不再命中。
    /// </para>
    /// </remarks>
    private static string? ResolveTitleKey(NavigationCard card, string? route)
    {
        if (!string.IsNullOrWhiteSpace(card.Title)
            && card.Title.StartsWith(RouteTitleKey.Prefix, StringComparison.Ordinal))
        {
            return card.Title;
        }

        return RouteTitleKey.TryFromRoute(route);
    }

    /// <summary>
    /// 把卡片投影成前端渲染所需的形状（JSON 键 camelCase）。
    /// </summary>
    /// <param name="card">卡片行。</param>
    /// <param name="hotkeys">全局热键注册表，可为 <c>null</c>（此时 <c>hotkeyRegistered</c> 恒为 <c>false</c>）。</param>
    /// <returns>匿名对象，含主键、名称、词条 key、图标、路由、快捷键与热键注册状态。</returns>
    private static object ProjectCard(NavigationCard card, NavigationCardHotkeys? hotkeys)
    {
        HotkeyCode shortcut = HotkeyCode.Parse(card.Shortcut);
        // 路由键卡片（未迁移页收藏，Name = 路由路径）：TryResolve 查不到时直接把 Name 当路由。
        string? route = LegacyPageRoutes.TryResolve(card.Name)
            ?? (card.Name?.StartsWith('/') == true ? card.Name : null);
        bool registered = hotkeys is not null && route is not null
            && hotkeys.Registered.Any(h => h.Id == card.Id);

        return new
        {
            id = card.Id,
            name = card.Name,
            // 🔴 标题只回**词条 key**（`pages.routeTitles.<key>`）；描述已迁前端词条
            titleKey = ResolveTitleKey(card, route),
            iconFluent = card.Icon,
            // 卡片与侧边栏同功能项必须是同一个图标：路由级码位由前端菜单常量优先解析，
            // 这里给的是「Fluent 名 → MDL2」的兜底值（见 NavCardIcons 注释）
            iconGlyph = NavCardIcons.Resolve(card.Icon),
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

    /// <summary>
    /// 解析快捷键 JSON；空 / 非对象一律回空组合（保存端再做有效性判定）。
    /// </summary>
    /// <param name="json">前端上报的快捷键 JSON，可为 <c>null</c> 或空白。</param>
    /// <returns>解析出的组合；输入为空时返回不含任何键的空组合。</returns>
    private static HotkeyCode HotKeyCodeOrEmpty(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new HotkeyCode();
        }

        return HotkeyCode.Parse(json);
    }

    /// <summary>
    /// 探测候选组合是否**已被别的程序占用**（真值，不靠静态名单猜）。
    /// </summary>
    /// <param name="shortcut">候选组合。</param>
    /// <param name="error">被占用时的原因说明。</param>
    /// <returns>被别的程序占用返回 <see langword="true"/>。</returns>
    /// <remarks>
    /// <para>
    /// 🔴 <b>为什么必须有这一层</b>：<see cref="HotkeyCode.GetSystemReservedReason"/>
    /// 只认 Windows 自己的保留键；某个播放器抢占了 <c>Ctrl+Alt+K</c> 时静态名单无从得知。
    /// 用户在这类组合上看到的现象是「保存成功、按了永远没反应」——
    /// 因为 <c>RegisterHotKey</c> 失败只写进诊断日志，不告诉任何人。
    /// </para>
    /// <para>
    /// 🔴 <b>探测必须在 UI 线程做</b>：<c>WM_HOTKEY</c> 投递到注册线程的消息队列，
    /// 与 <c>GlobalHotkeyService.TryRegister</c> 同一约束。
    /// </para>
    /// <para>
    /// ⚠️ <b>探测失败不阻断保存</b>：宿主热键服务还没起来、或 Win32 报了个别的错，
    /// 都按「不占用」处理 —— 真正的注册结果在随后的全量重建里还会再验一次，
    /// 那时失败会写进诊断摘要。宁可放过，不可误杀。
    /// </para>
    /// </remarks>
    private bool ProbeHotkeyOccupied(HotkeyCode shortcut, out string? error)
    {
        error = null;

        GlobalHotkeyService? service = _hotkeys;
        if (service is null)
        {
            // 热键服务未初始化（宿主刚起来的极早期）—— 探测不了就不阻断
            return false;
        }

        var probe = new GlobalHotkey(
            "probe:home-set-shortcut",
            shortcut.ToModifierKeys(),
            KeyInterop.KeyFromVirtualKey(shortcut.Code));

        try
        {
            // 🔴 局部元组承载结果：lambda 内部的 out 变量在 lambda 外不可见
            (int Code, string? Message) probeResult = _dispatcher.Invoke(() =>
            {
                int code = service.ProbeAvailability(probe, out string? probeMessage);
                return (Code: code, Message: probeMessage);
            });

            error = probeResult.Message;

            // 只有 1409（已被别的程序注册）才算「占用」；其它 Win32 错误是探测本身失败
            return probeResult.Code == GlobalHotkeyService.ErrorHotkeyAlreadyRegistered;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write($"[导航卡片] 快捷键占用探测失败：{ex.Message}");
            error = null;
            return false;
        }
    }

    /// <summary>
    /// 取（或建）卡片库。调用方须持 <see cref="_homeGate"/>。
    /// </summary>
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

    /// <summary>
    /// 取（或建）卡片热键注册表。调用方须持 <see cref="_homeGate"/>。
    /// </summary>
    /// <returns>注册表实例；全局热键服务尚未初始化时返回 <c>null</c>，此时调用方应跳过注册。</returns>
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

    /// <summary>
    /// 回 UI 线程重建卡片热键，返回**结构化**摘要（失败不抛，返回失败状态）。
    /// </summary>
    /// <returns>重建摘要（词条 key + 参数 + 各分类计数）；热键服务缺失或重建抛异常时返回 <c>StoreAvailable=false</c> 的失败摘要。</returns>
    /// <remarks>
    /// 摘要只回词条 key + 参数 —— 界面文案由前端按当前语言渲染；
    /// 中文诊断串仍写在 <see cref="NavigationCardHotkeys.LastRefreshSummary"/> 里供日志使用。
    /// </remarks>
    private NavCardHotkeyStats RefreshNavCardHotkeysOnUi()
    {
        NavigationCardHotkeys? hotkeys;
        lock (_homeGate)
        {
            hotkeys = ResolveNavCardHotkeysLocked();
        }

        if (hotkeys is null)
        {
            return new NavCardHotkeyStats(
                StoreAvailable: false,
                Registered: 0,
                NotSet: 0,
                NotMigrated: 0,
                BadCombo: 0,
                Blocked: 0,
                StoreError: "The global hotkey service is not initialized");
        }

        try
        {
            _dispatcher.Invoke(hotkeys.RefreshOnUi);
            return hotkeys.LastStats;
        }
        catch (Exception ex)
        {
            return new NavCardHotkeyStats(
                StoreAvailable: false,
                Registered: 0,
                NotSet: 0,
                NotMigrated: 0,
                BadCombo: 0,
                Blocked: 0,
                StoreError: ex.Message);
        }
    }
}
