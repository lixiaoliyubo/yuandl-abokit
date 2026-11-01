// 【模块】Yuandl.Services.Desktop/Home/NavCardIcons.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
namespace Yuandl.Services.Desktop.Home;

/// <summary>
/// 导航卡片图标换算 —— <c>NavigationCard.Icon</c> 存的是 **Fluent 图标名**，
/// 前端统一用 Segoe MDL2 Assets，这里负责把前者翻成后者。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么必须换算</b>：远程库 <c>NavigationCard.Icon</c> 的存量取值全是
/// Fluent System Icons 的名字（<c>Bug24</c>、<c>Certificate24</c>…）。
/// 前端不打包 Fluent 字体，
/// 直接把名字当字符渲染只会得到豆腐块。
/// </para>
/// <para>
/// 🔴 <b>路由级索引已移除</b>：此前这里先按路由查宿主 <c>NavItems</c> 的码位，
/// 以保证"侧边栏与卡片同一个图标"。菜单结构移交前端（<c>src/navigation/menu.ts</c>）后，
/// 宿主不再持有路由 → 码位的清单，该职责改由**前端**承担：
/// 前端先查菜单常量的码位，未命中再回落到本类给出的 <c>iconGlyph</c>。
/// 因此本类只保留「Fluent 名 → MDL2」这一级。
/// </para>
/// <para>
/// <b>码位可信度</b>：<see cref="Map"/> 的手工条目经 <c>tools/check-glyphs.py</c>
/// 读 <c>segmdl2.ttf</c> 的 cmap 确认存在，并用 PIL 实绘目视确认形状
/// （不是凭记忆记码位）。
/// </para>
/// <para>
/// 🔴 <b>未命中给兜底字形，绝不原样渲染</b>：DB 里若出现表外的新 Fluent 名，
/// 渲染那个名字只会是豆腐块；兜底成「卡片」字形并让前端能识别出来。
/// </para>
/// </remarks>
internal static class NavCardIcons
{
    /// <summary>
    /// 未命中时的兜底字形（卡片 <c>E8A9</c>，经 cmap 核实存在）。
    /// </summary>
    public const int FallbackGlyph = 0xE8A9;

    /// <summary>
    /// Fluent 图标名 → Segoe MDL2 Assets 码位。
    /// </summary>
    private static readonly Dictionary<string, int> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        // 沿用同功能侧边导航项的码位（NavItem.cs 里已 cmap 核过）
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

        // 无侧边导航项的页面（无路由落点 / 本轮新增），新挑码位
        ["Translate24"] = 0xE774,        // TranslatePage：Globe，「语言/世界」
        ["DeveloperBoard20"] = 0xE943,   // FrontEnvDevPage：Braces，「开发/代码」
        ["ScanCamera24"] = 0xE722,       // ScreenCutPage（本轮迁）：Camera，卡片与新增导航项共用
    };

    /// <summary>
    /// 换算成码位（只按 Fluent 名）。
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
    /// 完整解析：Fluent 名级 → 兜底。
    /// </summary>
    /// <param name="route">该页路由。**仅为兼容既有调用签名保留** —— 路由级图标已改由前端菜单常量解析（见本类 remarks），本方法不再使用它。</param>
    /// <param name="fluentIcon">DB 里的 Fluent 图标名。</param>
    /// <returns>MDL2 码位。</returns>
    public static int Resolve(string? route, string? fluentIcon)
        => Resolve(fluentIcon);

    /// <summary>
    /// 是否走到了兜底（<c>true</c> = 只能是通用「卡片」字形）。
    /// </summary>
    /// <remarks>
    /// 供诊断与 e2e 断言：<c>false</c> 才说明该卡片有专属图标。
    /// <paramref name="route"/> 仅为兼容既有签名保留，路由级图标已归前端。
    /// </remarks>
    /// <param name="route">该页路由。仅为兼容既有调用签名保留，本方法不读取。</param>
    /// <param name="fluentIcon">DB 里的 Fluent 图标名。</param>
    /// <returns><c>true</c> = 名称为空或不在换算表中，最终只能渲染兜底「卡片」字形。</returns>
    public static bool IsFallback(string? route, string? fluentIcon)
        => string.IsNullOrWhiteSpace(fluentIcon) || !Map.ContainsKey(fluentIcon.Trim());

    /// <summary>
    /// 该 Fluent 名是否命中了换算表（未命中即走了兜底，供诊断与 e2e 断言）。
    /// </summary>
    /// <param name="fluentIcon">DB 里的 Fluent 图标名。</param>
    /// <returns><c>true</c> = 名称非空且命中换算表，卡片有专属图标。</returns>
    public static bool IsKnown(string? fluentIcon)
        => !string.IsNullOrWhiteSpace(fluentIcon) && Map.ContainsKey(fluentIcon.Trim());
}
