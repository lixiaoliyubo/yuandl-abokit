// 【模块】Yuandl.Services.Desktop/Home/LegacyPageRoutes.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
namespace Yuandl.Services.Desktop.Home;

/// <summary>
/// 旧页面类名 → 新前端路由 的映射表 —— <c>NavigationCard.Name</c> 与新壳导航之间的唯一桥梁。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么需要它</b>：卡片 <see cref="Entity.Models.NavigationCard.Name"/>
/// 存的是**页面类名**（远程库实测 16 行：`AndroidKeytoolPage`、`AdbToolPage`…），
/// 而导航是路由路径（<c>/utility/adb</c>），必须有人把类名翻成路由。
/// </para>
/// <para>
/// <b>为什么放在宿主而不是前端</b>：全局快捷键的按下事件发生在宿主
/// （Win32 <c>RegisterHotKey</c> → <c>WM_HOTKEY</c>），此时宿主必须**自己**知道
/// 该跳到哪条路由才能推消息给前端；若映射只在前端，热键就成了「注册了但不知道跳哪」。
/// </para>
/// <para>
/// <b>为什么不用「导航项加字段」的做法</b>：菜单结构已移交前端
/// （<c>Yuandl.Web/src/navigation/menu.ts</c>），宿主不再持有路由清单；
/// 而热键注册发生在宿主，必须在这里独立维护一张「页面类名 → 路由」表。
/// 收进一张表 + 一条交叉校验（<c>Yuandl.Web/tools/check-menu-consistency.cjs</c>
/// 校验前端路由表与菜单一致），比散在各处更不容易漂移。
/// </para>
/// <para>
/// 🔴 <b>「页面是否有路由映射」决定热键是否注册</b>：表里查不到的类名
/// <b>不注册全局热键</b> ——
/// 组合键是系统级资源，注册了一个点了没反应的热键只会占住组合键、还让别的程序用不了。
/// 卡片本身仍照常渲染（数据在库里，渲染不依赖路由）。
/// </para>
/// </remarks>
internal static class LegacyPageRoutes
{
    /// <summary>
    /// 页面类名 → 前端路由路径。
    /// </summary>
    /// <remarks>
    /// 键 = 页面类名（不含命名空间）；
    /// 值 = 前端 <c>Yuandl.Web/src/router/index.ts</c> 里的 <c>path</c>。
    /// 覆盖全部已有落点的页面（含 HomePage 概览）。
    /// </remarks>
    private static readonly Dictionary<string, string> Routes = new(StringComparer.Ordinal)
    {
        // Encoding（8）
        ["Base64Page"] = "/encoding/base64",
        ["UrlEncoderDecoderPage"] = "/encoding/url",
        ["HtmlEncoderDecoderPage"] = "/encoding/html",
        ["GZipEncoderDecoderPage"] = "/encoding/gzip",
        ["CronParserToolPage"] = "/encoding/cron",
        ["JwtCheckPage"] = "/encoding/jwt",
        ["CertificatePage"] = "/encoding/certificate",
        ["QRCodePage"] = "/encoding/qrcode",

        // String（5）
        ["StringUtilitiesToolPage"] = "/string/utilities",
        ["RegexMatchPage"] = "/string/regex",
        ["TextReplacePage"] = "/string/text-replace",
        ["StringEscapePage"] = "/string/escape",
        ["TextToSpeechPage"] = "/string/texttospeech",

        // DataFormat（4）
        ["JsonFormatPage"] = "/dataformat/json",
        ["XmlFormatPage"] = "/dataformat/xml",
        ["SqlFormatPage"] = "/dataformat/sql",
        ["CssFormatPage"] = "/dataformat/css",

        // Converters（5）
        ["NumberBaseConverterPage"] = "/converters/number-base",
        ["JsonToCSharpPage"] = "/converters/json-to-code",
        ["JsonYamlPage"] = "/converters/json-yaml",
        ["IcoConverterPage"] = "/converters/ico",
        ["FFConverterPage"] = "/converters/ffmpeg",

        // Utility（8）
        ["UUIDGeneratorPage"] = "/utility/uuid",
        ["PasswordGeneratorPage"] = "/utility/password",
        ["HashGeneratorPage"] = "/utility/hash",
        ["MimeTypePage"] = "/utility/mime",
        ["TimestampToolPage"] = "/utility/timestamp",
        ["ClipboardManagerPage"] = "/utility/clipboard",
        ["AndroidKeytoolPage"] = "/utility/android-keytool",
        ["AdbToolPage"] = "/utility/adb",

        // Debugging（11）
        ["ApiClientPage"] = "/debugging/api-client",
        ["PingPage"] = "/debugging/ping",
        ["ColorPage"] = "/debugging/color",
        ["ColorPickerPage"] = "/debugging/color-picker",
        ["SocketPage"] = "/debugging/socket",
        ["MqttPage"] = "/debugging/mqtt",
        ["SerialPortPage"] = "/debugging/serial",
        ["DatabaseSyncPage"] = "/debugging/database-sync",
        ["PortManagerPage"] = "/debugging/port-manager",
        ["PortProxyPage"] = "/debugging/port-proxy",
        ["FrontEnvDevPage"] = "/debugging/front-env",

        // Management（11）
        ["SystemToolPage"] = "/management/system-tool",
        ["ChatPage"] = "/management/chat",
        ["WinStartupPage"] = "/management/win-startup",
        ["RegistryScanPage"] = "/management/registry-scan",
        ["ProcessPage"] = "/management/process",
        ["RemoteDesktopPage"] = "/management/remote-desktop",
        ["SoftManagePage"] = "/management/soft-manage",
        ["FileSearchPage"] = "/management/file-search",
        ["BookmarkPage"] = "/management/bookmark",
        ["JunkCleanerPage"] = "/management/junk-cleaner",
        ["WinsOptimizerPage"] = "/management/wins-optimizer",

        // Mediaing（3）
        ["GifGatherPage"] = "/mediaing/gif",
        ["MusicPage"] = "/mediaing/music",
        ["ScreenCutPage"] = "/mediaing/screencut",
        ["RecorderPage"] = "/mediaing/recorder",

        // Node
        ["HomePage"] = "/",
        ["SettingsPage"] = "/settings",
    };

    /// <summary>
    /// 尝试把页面类名解析成路由。
    /// </summary>
    /// <param name="legacyPageName"><c>NavigationCard.Name</c> 的值。</param>
    /// <returns>命中返回路由；无映射 / 空值返回 <see langword="null"/>。</returns>
    public static string? TryResolve(string? legacyPageName)
    {
        if (string.IsNullOrWhiteSpace(legacyPageName))
        {
            return null;
        }

        return Routes.TryGetValue(legacyPageName.Trim(), out string? route) ? route : null;
    }

    /// <summary>
    /// 该页面是否已有路由落点（无落点的卡片仍渲染、但不可导航）。
    /// </summary>
    /// <param name="legacyPageName"><c>NavigationCard.Name</c> 的值，允许前后空白。</param>
    /// <returns>表内存在该页面的路由映射时为 <c>true</c>，否则（含空值）为 <c>false</c>。</returns>
    public static bool IsMigrated(string? legacyPageName) => TryResolve(legacyPageName) is not null;

    /// <summary>
    /// 路由 → 旧页面类名 的**反向**查找。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 用途：页头「加入收藏」只会拿到当前路由（前端只知道路由），但收藏的键
    /// （<c>NavigationCard.Name</c>）是旧页面类名 —— 必须由宿主翻回去，
    /// 才能保证「收藏键」与「卡片键」是同一个值。若让前端自己拼类名，
    /// 就等于把这张映射表复制第二份，必然漂移。
    /// </para>
    /// <para>
    /// 🔴 <b>一对多时取「已登记的第一条」</b>：本表当前不存在同路由多类名的情况，
    /// 但 <c>/</c> 与 <c>HomePage</c> 这类若有分歧，取登记在前的那条（字典顺序稳定）。
    /// </para>
    /// </remarks>
    /// <param name="route">前端路由 path，如 <c>/utility/adb</c>。</param>
    /// <returns>命中返回旧页面类名；未知路由返回 <see langword="null"/>。</returns>
    public static string? TryResolveName(string? route)
    {
        if (string.IsNullOrWhiteSpace(route))
        {
            return null;
        }

        string normalized = NormalizeRoute(route);
        foreach ((string name, string path) in Routes)
        {
            if (string.Equals(path, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return name;
            }
        }

        return null;
    }

    /// <summary>
    /// 归一化前端上报的路由。
    /// </summary>
    /// <remarks>
    /// 前端是 hash 路由（<c>#/utility/adb</c>），但 <c>route.path</c> 给出的是
    /// <c>/utility/adb</c> —— 这里再兜一层：去掉 <c>#</c> 前缀、去掉查询串与末尾斜杠，
    /// 让「<c>/utility/adb/</c>」「<c>#/utility/adb</c>」都能命中同一条。
    /// 根路由 <c>/</c> 必须原样保留（不能把空串当根）。
    /// </remarks>
    /// <param name="route">前端上报的路由（可带 <c>#</c> 前缀、查询串或末尾斜杠，内部会归一化）。</param>
    /// <returns>归一化后的路由 path：根路由恒为 <c>"/"</c>，其余去掉 <c>#</c> 前缀、查询串与末尾斜杠。</returns>
    private static string NormalizeRoute(string route)
    {
        string value = route.Trim();
        int hash = value.IndexOf('#');
        if (hash >= 0)
        {
            value = value[(hash + 1)..];
        }

        int query = value.IndexOf('?');
        if (query >= 0)
        {
            value = value[..query];
        }

        if (value.Length == 0)
        {
            return "/";
        }

        if (value.Length > 1 && value.EndsWith('/'))
        {
            value = value.TrimEnd('/');
        }

        return value.Length == 0 ? "/" : value;
    }

    /// <summary>
    /// 全部映射（e2e 交叉校验用：每条 Route 都必须真实存在于前端路由表与导航注册表）。
    /// </summary>
    public static IReadOnlyDictionary<string, string> All => Routes;
}
