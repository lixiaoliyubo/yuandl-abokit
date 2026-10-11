using Yuandl.DevTools.Models;

namespace Yuandl.DevTools.Services.Home;

/// <summary>
/// 导航卡片图标换算 —— <c>NavigationCard.Icon</c> 存的是**旧工程 Fluent 图标名**，
/// 新壳统一用 Segoe MDL2 Assets，这里负责把前者翻成后者。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么必须换算</b>：远程库 <c>NavigationCard.Icon</c> 的存量取值全是
/// Fluent System Icons 的名字（<c>Bug24</c>、<c>Certificate24</c>…，来自旧
/// <c>SymbolIcon Symbol="{Binding Icon}"</c>）。新工程不打包 Fluent 字体，
/// 直接把名字当字符渲染只会得到豆腐块。
/// </para>
/// <para>
/// <b>三级解析顺序</b>（先准后兜）：
/// <list type="number">
/// <item><b>按路由查侧边导航项</b>（<see cref="ResolveForRoute"/>）：该页已迁进新壳、
/// 侧边栏有导航项时，**直接用导航项的码位** —— 侧边栏与卡片必须是同一个图标。</item>
/// <item><b>按 Fluent 名查 <see cref="Map"/></b>：页面尚未有导航项（未迁移页），
/// 用这里手工登记的码位。</item>
/// <item><b>兜底</b>：都没命中给 <see cref="FallbackGlyph"/>，并让前端能识别出来。</item>
/// </list>
/// </para>
/// <para>
/// 🔴 <b>为什么要有第 1 级</b>：只靠第 2 级会漏。旧工程 62 个页面用到 53 个不同的
/// Fluent 名，手工表不可能穷尽；一旦漏登记，该卡片就会退化成通用「卡片」字形，
/// 与侧边栏同功能项**显示成两个图标**（站内不一致）。第 1 级把「已迁移页」的图标
/// 交还给唯一的权威来源 <see cref="NavItems"/>，漏登记风险就只剩未迁移页。
/// </para>
/// <para>
/// <b>码位可信度</b>：<see cref="NavItems"/> 的码位经 <c>tools/check-glyphs.py</c>
/// 读 <c>segmdl2.ttf</c> 的 cmap 确认存在；<see cref="Map"/> 的手工条目同样核过，
/// 并用 PIL + <c>segmdl2.ttf</c> 实绘目视确认形状（不是凭记忆记码位）。
/// </para>
/// <para>
/// 🔴 <b>未命中给兜底字形，绝不原样渲染</b>：DB 里若出现表外的新 Fluent 名，
/// 渲染那个名字只会是豆腐块；兜底成「卡片」字形并让前端能识别出来。
/// </para>
/// </remarks>
internal static class NavCardIcons
{
    /// <summary>未命中时的兜底字形（卡片 <c>E8A9</c>，经 cmap 核实存在）。</summary>
    public const int FallbackGlyph = 0xE8A9;

    /// <summary>
    /// 路由 → 侧边导航项码位（取自 <see cref="NavItems"/>，启动时建一次索引）。
    /// </summary>
    /// <remarks>
    /// 键做与 <c>LegacyPageRoutes.NormalizeRoute</c> 同口径的归一（去 <c>#</c> 前缀、
    /// 去查询串、去末尾斜杠），这样传进来带 hash 的 path 也能命中。
    /// </remarks>
    private static readonly Dictionary<string, int> RouteGlyphs = BuildRouteGlyphs();

    private static Dictionary<string, int> BuildRouteGlyphs()
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (NavGroup group in NavItems.Groups)
        {
            foreach (NavItem item in group.Items)
            {
                string key = NormalizeRoute(item.Route);
                // 同路由重复时以先出现的为准（导航树本身不应有重复项）
                map.TryAdd(key, ParseItemIcon(item.Icon));
            }
        }

        return map;
    }

    /// <summary>
    /// 把 <c>NavItem.Icon</c> 解析成码位。
    /// </summary>
    /// <remarks>
    /// 🔴 <b><c>NavItem.Icon</c> 存的是字形本身，不是十六进制串</b>：C# 源码里写的是
    /// <c>"\uE8AB"</c>，运行时就是一个 PUA 单字符（<c>'\uE8AB'</c>）。
    /// 最初按 <c>NavigationTree</c> 文档里「原样传十六进制串」的说法去
    /// <c>int.TryParse(HexNumber)</c>，结果**全部解析失败、静默退化成兜底字形**
    /// （表现为所有卡片图标长得一样）。
    /// 这里与前端 <c>stores/nav.ts#glyphFromHex</c> 采用**同一判据**：
    /// 单字符且落在 PUA 区 → 直接取码位；否则按十六进制串解析。
    /// </remarks>
    private static int ParseItemIcon(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return FallbackGlyph;
        }

        // 正常路径：就是一个字形字符
        if (value.Length == 1)
        {
            return value[0];
        }

        // 容忍 "E8AB" / "0xE8AB" 这类十六进制串
        string hex = value.Trim();
        if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            hex = hex[2..];
        }

        return int.TryParse(hex, System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture, out int code)
            ? code
            : FallbackGlyph;
    }

    /// <summary>与 <c>LegacyPageRoutes</c> 同口径的路由归一。</summary>
    private static string NormalizeRoute(string route)
    {
        string r = (route ?? string.Empty).Trim();
        if (r.StartsWith('#'))
        {
            r = r[1..];
        }

        int cut = r.IndexOfAny(['?', '#']);
        if (cut >= 0)
        {
            r = r[..cut];
        }

        if (r.Length > 1 && r.EndsWith('/'))
        {
            r = r.TrimEnd('/');
        }

        return r.Length == 0 ? "/" : r;
    }

    /// <summary>Fluent 图标名 → Segoe MDL2 Assets 码位。</summary>
    private static readonly Dictionary<string, int> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        // ---- 沿用同功能侧边导航项的码位（NavItem.cs 里已 cmap 核过）----
        ["Certificate24"] = 0xE72E,      // AndroidKeytoolPage →「Android 证书生成」
        ["Bug24"] = 0xE8EA,              // AdbToolPage        →「ADB 工具」（CellPhone）
        ["DesktopEdit24"] = 0xEF3C,      // ColorPickerPage    →「取色工具」（Eyedropper）
        ["Pin24"] = 0xE968,              // PingPage           →「Ping 网络测试」
        ["SerialPort24"] = 0xE839,       // SerialPortPage     →「串口调试」（Ethernet）
        ["PlugDisconnected24"] = 0xE71B, // MqttPage           →「MQTT 测试」（Link）
        ["System24"] = 0xE713,           // SystemToolPage     →「系统工具」（Setting）
        ["BracesCheckmark16"] = 0xE7A7,  // RegexMatchPage     →「正则表达式」
        ["TextTTag16"] = 0xE8AB,         // TextReplacePage    →「本文批量替换」（Switch）
        ["GlobeDesktop24"] = 0xE7F8,     // RemoteDesktopPage  →「远程桌面」（Laptop）
        ["MusicNote2Play20"] = 0xE8D6,   // MusicPage          →「音乐播放器」（MusicNote）
        ["WindowDevTools24"] = 0xE945,   // WinsOptimizerPage  →「系统优化」（LightningBolt）
        ["Database24"] = 0xE895,         // DatabaseSyncPage   →「数据库同步」（Sync）

        // ---- 无侧边导航项的页面（尚未迁移 / 本轮新增），新挑码位 ----
        ["Translate24"] = 0xE774,        // TranslatePage（未迁）：Globe，「语言/世界」
        ["DeveloperBoard20"] = 0xE943,   // FrontEnvDevPage（未迁）：Braces，「开发/代码」
        ["ScanCamera24"] = 0xE722,       // ScreenCutPage（本轮迁）：Camera，卡片与新增导航项共用
    };

    /// <summary>
    /// 优先按**路由**取侧边导航项的码位（已迁移页的权威来源）。
    /// </summary>
    /// <param name="route">前端路由 path（可带 <c>#</c>/查询串/末尾斜杠）。</param>
    /// <returns>命中返回该导航项码位；该路由没有导航项时返回 <c>null</c>（交给下一级）。</returns>
    public static int? ResolveForRoute(string? route)
    {
        if (string.IsNullOrWhiteSpace(route))
        {
            return null;
        }

        return RouteGlyphs.TryGetValue(NormalizeRoute(route), out int glyph) ? glyph : null;
    }

    /// <summary>
    /// 换算成码位（只按 Fluent 名，不含路由级）。
    /// </summary>
    /// <param name="fluentIcon">DB 里的 Fluent 图标名。</param>
    /// <returns>MDL2 码位；未命中返回 <see cref="FallbackGlyph"/>。</returns>
    public static int Resolve(string? fluentIcon)
    {
        if (string.IsNullOrWhiteSpace(fluentIcon))
        {
            return FallbackGlyph;
        }

        return Map.TryGetValue(fluentIcon.Trim(), out int glyph) ? glyph : FallbackGlyph;
    }

    /// <summary>
    /// <b>完整三级解析</b>：路由级 → Fluent 名级 → 兜底。调用方首选这个重载。
    /// </summary>
    /// <param name="route">该页路由（可为空；为空则跳过路由级）。</param>
    /// <param name="fluentIcon">DB 里的 Fluent 图标名。</param>
    /// <returns>MDL2 码位。</returns>
    public static int Resolve(string? route, string? fluentIcon)
        => ResolveForRoute(route) ?? Resolve(fluentIcon);

    /// <summary>
    /// 完整三级解析是否走到了兜底（<c>true</c> = 只能是通用「卡片」字形）。
    /// </summary>
    /// <remarks>供诊断与 e2e 断言：<c>false</c> 才说明该卡片有专属图标。</remarks>
    public static bool IsFallback(string? route, string? fluentIcon)
        => ResolveForRoute(route) is null
           && (string.IsNullOrWhiteSpace(fluentIcon) || !Map.ContainsKey(fluentIcon.Trim()));

    /// <summary>该 Fluent 名是否命中了换算表（未命中即走了兜底，供诊断与 e2e 断言）。</summary>
    public static bool IsKnown(string? fluentIcon)
        => !string.IsNullOrWhiteSpace(fluentIcon) && Map.ContainsKey(fluentIcon.Trim());
}
