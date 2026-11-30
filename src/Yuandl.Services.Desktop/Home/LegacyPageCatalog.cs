// 【模块】src/Yuandl.Services.Desktop/Home/LegacyPageCatalog.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using Yuandl.Entity.Enums;

namespace Yuandl.Services.Desktop.Home;

/// <summary>
/// 旧页面的**元数据**（图标 / 所属组）—— 页头「加入收藏」写库时要用。
/// </summary>
/// <param name="Name">旧页面类名（<c>NavigationCard.Name</c>，也是收藏键）。</param>
/// <param name="Icon">旧 <c>[GalleryPage]</c> 的图标名（Fluent，如 <c>Bug24</c>）。</param>
/// <param name="ToolType">所属工具组。</param>
/// <remarks>
/// 🔴 <b>标题与描述已移出本表</b>：界面文案 100% 归前端词条
/// （标题 <c>pages.routeTitles.&lt;key&gt;</c>、描述 <c>pages.homeCardDesc.&lt;key&gt;</c>），
/// 宿主只保留「写库必需的**数据**」——图标是数据（Fluent 名）、工具组是枚举、
/// 页面类名是收藏键。
/// </remarks>
public sealed record LegacyPageMeta(
    string Name,
    string Icon,
    PageToolEnum ToolType)
{
    /// <summary>
    /// 是否系统页（<see cref="PageToolEnum.Node"/>）—— 这类页**不显示**收藏按钮。
    /// </summary>
    public bool IsSystem => ToolType == PageToolEnum.Node;
}

/// <summary>
/// 页面元数据表 —— 图标 / 组，供「加入收藏」写库。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么需要它</b>：前端只上报一条**路由**，宿主必须把这条路由翻回
/// <c>Icon / ToolType</c> 写进 <c>NavigationCard</c>；标题则由
/// <see cref="RouteTitleKey"/> 从路由推导成词条 key 后写入。
/// </para>
/// <para>
/// 🔴 <b>数据的来源与校验</b>：图标与工具组取自旧 <c>[GalleryPage]</c> 特性，
/// 由 <c>tools/</c> 的脚本抽取，不做手工誊抄 —— 誊抄必然引入错别字。
/// </para>
/// </remarks>
internal static class LegacyPageCatalog
{
    /// <summary>
    /// 旧页面类名 → 元数据。
    /// </summary>
    private static readonly Dictionary<string, LegacyPageMeta> Pages = new(StringComparer.Ordinal)
    {
        // Encoding（8）
        ["Base64Page"] = new("Base64Page", "ImageAltText24", PageToolEnum.Encoding),
        ["UrlEncoderDecoderPage"] = new("UrlEncoderDecoderPage", "Link24", PageToolEnum.Encoding),
        ["HtmlEncoderDecoderPage"] = new("HtmlEncoderDecoderPage", "DocumentEndnote24", PageToolEnum.Encoding),
        ["GZipEncoderDecoderPage"] = new("GZipEncoderDecoderPage", "FolderZip24", PageToolEnum.Encoding),
        ["CronParserToolPage"] = new("CronParserToolPage", "Link24", PageToolEnum.Encoding),
        ["JwtCheckPage"] = new("JwtCheckPage", "KeyMultiple20", PageToolEnum.Encoding),
        ["CertificatePage"] = new("CertificatePage", "Certificate24", PageToolEnum.Encoding),
        ["QRCodePage"] = new("QRCodePage", "QrCode24", PageToolEnum.Encoding),

        // String（5）
        ["StringUtilitiesToolPage"] = new("StringUtilitiesToolPage", "TextClearFormatting24", PageToolEnum.String),
        ["RegexMatchPage"] = new("RegexMatchPage", "BracesCheckmark16", PageToolEnum.String),
        ["TextReplacePage"] = new("TextReplacePage", "TextTTag16", PageToolEnum.String),
        ["StringEscapePage"] = new("StringEscapePage", "TextTTag16", PageToolEnum.String),
        ["TextToSpeechPage"] = new("TextToSpeechPage", "DocumentEndnote24", PageToolEnum.String),

        // DataFormat（4）
        ["JsonFormatPage"] = new("JsonFormatPage", "Braces28", PageToolEnum.DataFormat),
        ["XmlFormatPage"] = new("XmlFormatPage", "DocumentEndnote24", PageToolEnum.DataFormat),
        ["SqlFormatPage"] = new("SqlFormatPage", "TaskListSquareLtr24", PageToolEnum.DataFormat),
        ["CssFormatPage"] = new("CssFormatPage", "DocumentCss24", PageToolEnum.DataFormat),

        // Converters（5）
        ["NumberBaseConverterPage"] = new("NumberBaseConverterPage", "NumberSymbolSquare24", PageToolEnum.Converters),
        ["JsonToCSharpPage"] = new("JsonToCSharpPage", "CodeCs16", PageToolEnum.Converters),
        ["JsonYamlPage"] = new("JsonYamlPage", "DocumentTextLink24", PageToolEnum.Converters),
        ["IcoConverterPage"] = new("IcoConverterPage", "Icons24", PageToolEnum.Converters),
        ["FFConverterPage"] = new("FFConverterPage", "LearningApp24", PageToolEnum.Converters),

        // Utility（8）
        ["UUIDGeneratorPage"] = new("UUIDGeneratorPage", "Likert24", PageToolEnum.Utility),
        ["PasswordGeneratorPage"] = new("PasswordGeneratorPage", "Password24", PageToolEnum.Utility),
        ["HashGeneratorPage"] = new("HashGeneratorPage", "Fingerprint24", PageToolEnum.Utility),
        ["MimeTypePage"] = new("MimeTypePage", "DocumentSearch24", PageToolEnum.Utility),
        ["TimestampToolPage"] = new("TimestampToolPage", "TimePicker24", PageToolEnum.Utility),
        ["ClipboardManagerPage"] = new("ClipboardManagerPage", "ClipboardPaste24", PageToolEnum.Utility),
        ["AndroidKeytoolPage"] = new("AndroidKeytoolPage", "Certificate24", PageToolEnum.Utility),
        ["AdbToolPage"] = new("AdbToolPage", "Bug24", PageToolEnum.Utility),

        // Debugging（12，其中 DotNetInstall 无路由落点）
        ["ApiClientPage"] = new("ApiClientPage", "Pin24", PageToolEnum.Debugging),
        ["PingPage"] = new("PingPage", "Pin24", PageToolEnum.Debugging),
        ["ColorPage"] = new("ColorPage", "Color24", PageToolEnum.Debugging),
        ["ColorPickerPage"] = new("ColorPickerPage", "DesktopEdit24", PageToolEnum.Debugging),
        ["SocketPage"] = new("SocketPage", "PhoneTablet24", PageToolEnum.Debugging),
        ["MqttPage"] = new("MqttPage", "PlugDisconnected24", PageToolEnum.Debugging),
        ["SerialPortPage"] = new("SerialPortPage", "SerialPort24", PageToolEnum.Debugging),
        ["DatabaseSyncPage"] = new("DatabaseSyncPage", "Database24", PageToolEnum.Debugging),
        ["PortManagerPage"] = new("PortManagerPage", "PortUsbA24", PageToolEnum.Debugging),
        ["PortProxyPage"] = new("PortProxyPage", "PortUsbA24", PageToolEnum.Debugging),
        ["FrontEnvDevPage"] = new("FrontEnvDevPage", "DeveloperBoard20", PageToolEnum.Debugging),
        ["DotNetInstallPage"] = new("DotNetInstallPage", "SearchSettings20", PageToolEnum.Debugging),

        // Management（13，其中 MouseKey / VideoManage 无路由落点）
        ["SystemToolPage"] = new("SystemToolPage", "System24", PageToolEnum.Management),
        ["ChatPage"] = new("ChatPage", "Bot24", PageToolEnum.Management),
        ["WinStartupPage"] = new("WinStartupPage", "Classification24", PageToolEnum.Management),
        ["RegistryScanPage"] = new("RegistryScanPage", "TextBulletListTree24", PageToolEnum.Management),
        ["ProcessPage"] = new("ProcessPage", "Memory16", PageToolEnum.Management),
        ["RemoteDesktopPage"] = new("RemoteDesktopPage", "GlobeDesktop24", PageToolEnum.Management),
        ["SoftManagePage"] = new("SoftManagePage", "Delete24", PageToolEnum.Management),
        ["FileSearchPage"] = new("FileSearchPage", "DocumentSearch24", PageToolEnum.Management),
        ["BookmarkPage"] = new("BookmarkPage", "Link24", PageToolEnum.Management),
        ["JunkCleanerPage"] = new("JunkCleanerPage", "Delete24", PageToolEnum.Management),
        ["WinsOptimizerPage"] = new("WinsOptimizerPage", "WindowDevTools24", PageToolEnum.Management),
        ["MouseKeyPage"] = new("MouseKeyPage", "KeyboardMouse16", PageToolEnum.Management),
        ["VideoManagePage"] = new("VideoManagePage", "VideoClipMultiple20", PageToolEnum.Management),

        // Mediaing（5，其中 VideoCrop 无路由落点）
        ["GifGatherPage"] = new("GifGatherPage", "Gif24", PageToolEnum.Mediaing),
        ["MusicPage"] = new("MusicPage", "MusicNote2Play20", PageToolEnum.Mediaing),
        ["ScreenCutPage"] = new("ScreenCutPage", "ScanCamera24", PageToolEnum.Mediaing),
        ["RecorderPage"] = new("RecorderPage", "CameraDome24", PageToolEnum.Mediaing),
        ["VideoCropPage"] = new("VideoCropPage", "VideoSwitch24", PageToolEnum.Mediaing),

        // Node（2）
        ["HomePage"] = new("HomePage", "Home24", PageToolEnum.Node),
        ["SettingsPage"] = new("SettingsPage", "Settings24", PageToolEnum.Node),
    };

    /// <summary>
    /// 按旧页面类名取元数据。
    /// </summary>
    /// <param name="legacyPageName">旧页面类名，允许前后空白；为 <c>null</c>/空白时直接返回 <c>null</c>。</param>
    /// <returns>命中的元数据；未收录该页面时返回 <c>null</c>。</returns>
    public static LegacyPageMeta? Find(string? legacyPageName)
    {
        if (string.IsNullOrWhiteSpace(legacyPageName))
        {
            return null;
        }

        return Pages.TryGetValue(legacyPageName.Trim(), out LegacyPageMeta? meta) ? meta : null;
    }

    /// <summary>
    /// 全部条目（e2e 交叉校验用：应与 <see cref="LegacyPageRoutes.All"/> 的键集一致）。
    /// </summary>
    public static IReadOnlyDictionary<string, LegacyPageMeta> All => Pages;
}
