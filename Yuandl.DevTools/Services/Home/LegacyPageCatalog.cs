using Yuandl.Entity.Enums;

namespace Yuandl.DevTools.Services.Home;

/// <summary>
/// 旧页面的**元数据**（标题 / 描述 / 图标 / 所属组）—— 页头「加入收藏」写库时要用。
/// </summary>
/// <param name="Name">旧页面类名（<c>NavigationCard.Name</c>，也是收藏键）。</param>
/// <param name="Title">旧 <c>[GalleryPage]</c> 的标题（如「ADB工具」）。</param>
/// <param name="Description">旧 <c>[GalleryPage]</c> 的描述。</param>
/// <param name="Icon">旧 <c>[GalleryPage]</c> 的图标名（Fluent，如 <c>Bug24</c>）。</param>
/// <param name="ToolType">所属工具组。</param>
public sealed record LegacyPageMeta(
    string Name,
    string Title,
    string Description,
    string Icon,
    PageToolEnum ToolType)
{
    /// <summary>是否系统页（<see cref="PageToolEnum.Node"/>）—— 旧版对这类页**不显示**收藏按钮。</summary>
    public bool IsSystem => ToolType == PageToolEnum.Node;
}

/// <summary>
/// 旧页面元数据表 —— 逐条搬自旧工程的 <c>[GalleryPage(标题, 组, 描述, 图标)]</c> 特性。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么需要它</b>：旧版「加入收藏」写库时，<c>Title / Description / Icon / ToolType</c>
/// 全部取自当前页的 <c>NavigationEntity</c>（由 <c>[GalleryPage]</c> 反射构造）。
/// 新壳的前端只上报一条**路由**，宿主必须把这条路由翻回那四个值，
/// 写进 <c>NavigationCard</c> 的行才与旧版**逐字一致** ——
/// 否则同一页在「旧版收藏出来的卡片」与「新版收藏出来的卡片」上标题不同，
/// 卡片墙上会出现两张看起来不一样的同名卡。
/// </para>
/// <para>
/// <b>为什么不用 <c>NavItem</c> 承载</b>：<c>NavItem</c> 只有 <c>Title/Route/Icon</c>，
/// 没有描述与工具组；且它的 <c>Icon</c> 已经是 MDL2 字形，而这里要的是**写库用的 Fluent 名**。
/// 两者语义不同，强行合并会把"写库值"和"渲染值"搅在一起。
/// </para>
/// <para>
/// 🔴 <b>数据的来源与校验</b>：全部取值由 <c>tools/</c> 的脚本从旧工程
/// <c>Views/Pages/**/*.xaml.cs</c> 的 <c>[GalleryPage]</c> 特性抽取（含 GBK 编码兜底），
/// 不做手工誊抄 —— 誊抄必然引入错别字（旧数据里本就有「Htttp模拟请求」这种拼写，
/// 必须**原样保留**才对得上）。
/// </para>
/// </remarks>
internal static class LegacyPageCatalog
{
    /// <summary>旧页面类名 → 元数据。</summary>
    private static readonly Dictionary<string, LegacyPageMeta> Pages = new(StringComparer.Ordinal)
    {
        // ---- Encoding（8）----
        ["Base64Page"] = new("Base64Page", "Base64加密/解密", "将数据编码为 Base64 格式，便于在文本环境中传输和存储，支持解码操作", "ImageAltText24", PageToolEnum.Encoding),
        ["UrlEncoderDecoderPage"] = new("UrlEncoderDecoderPage", "URL 编码/解码", "对 URL 中的特殊字符进行编码，以确保 URL 的有效性，支持解码操作以还原原始字符串", "Link24", PageToolEnum.Encoding),
        ["HtmlEncoderDecoderPage"] = new("HtmlEncoderDecoderPage", "Html 编码/解码", "将 HTML 特殊字符转换为对应的 HTML 实体，或将 HTML 实体转换回字符，确保网页内容的正确显示。\r\n", "DocumentEndnote24", PageToolEnum.Encoding),
        ["GZipEncoderDecoderPage"] = new("GZipEncoderDecoderPage", "GZip 编码/解码工具", "对数据进行 GZip 压缩和解压缩，减少数据传输的大小，提高效率", "FolderZip24", PageToolEnum.Encoding),
        ["CronParserToolPage"] = new("CronParserToolPage", "Cron 表达式解析", "解析 Cron 表达式，帮助用户理解和生成定时任务的时间设置", "Link24", PageToolEnum.Encoding),
        ["JwtCheckPage"] = new("JwtCheckPage", "Jwt解密/加密", "对 JSON Web Token (JWT) 进行加密和解密，确保数据的安全传输和验证", "KeyMultiple20", PageToolEnum.Encoding),
        ["CertificatePage"] = new("CertificatePage", "证书解码器", "解析和解码数字证书，显示证书的详细信息，便于安全性检查", "Certificate24", PageToolEnum.Encoding),
        ["QRCodePage"] = new("QRCodePage", "QrCode加密/解密", "生成和解析二维码，便于信息的快速分享和读取", "QrCode24", PageToolEnum.Encoding),

        // ---- String（5）----
        ["StringUtilitiesToolPage"] = new("StringUtilitiesToolPage", "字符串实用工具", "提供多种字符串处理功能，如大写转换、排序、查找和替换等", "TextClearFormatting24", PageToolEnum.String),
        ["RegexMatchPage"] = new("RegexMatchPage", "正则表达式", "提供正则表达式的测试和验证工具，便于字符串匹配和处理", "BracesCheckmark16", PageToolEnum.String),
        ["TextReplacePage"] = new("TextReplacePage", "本文批量替换", "在文本中进行批量查找和替换，提升文本处理效率", "TextTTag16", PageToolEnum.String),
        ["StringEscapePage"] = new("StringEscapePage", "本文转义/反转义", "对文本进行转义和反转义，便于在不同开发环境中使用", "TextTTag16", PageToolEnum.String),
        ["TextToSpeechPage"] = new("TextToSpeechPage", "本文转语音", "将文本转换为语音，支持导出语言，便于信息的语音输出", "DocumentEndnote24", PageToolEnum.String),

        // ---- DataFormat（4）----
        ["JsonFormatPage"] = new("JsonFormatPage", "Json格式化", "将 JSON 数据进行格式化，便于阅读和调试，支持压缩和美化操作", "Braces28", PageToolEnum.DataFormat),
        ["XmlFormatPage"] = new("XmlFormatPage", "Xml格式化", "将 XML 数据进行格式化，便于阅读和调试，支持压缩和美化操作", "DocumentEndnote24", PageToolEnum.DataFormat),
        ["SqlFormatPage"] = new("SqlFormatPage", "Sql格式化", "对 SQL 查询语句进行格式化，提升可读性，便于调试和优化", "TaskListSquareLtr24", PageToolEnum.DataFormat),
        ["CssFormatPage"] = new("CssFormatPage", "Css格式化", "对 CSS 代码进行格式化，提升可读性，便于维护和调试", "DocumentCss24", PageToolEnum.DataFormat),

        // ---- Converters（5）----
        ["NumberBaseConverterPage"] = new("NumberBaseConverterPage", "进制转换", "在不同进制（如二进制、十进制、十六进制）之间进行转换，便于数值处理", "NumberSymbolSquare24", PageToolEnum.Converters),
        ["JsonToCSharpPage"] = new("JsonToCSharpPage", "JSON转实体类", "JSON转实体类工具", "CodeCs16", PageToolEnum.Converters),
        ["JsonYamlPage"] = new("JsonYamlPage", "JSON ↔ YAML", "在 JSON 和 YAML 格式之间进行转换，便于不同格式的数据处理和存储", "DocumentTextLink24", PageToolEnum.Converters),
        ["IcoConverterPage"] = new("IcoConverterPage", "Ico转换", "将图像文件转换为 ICO 格式，便于创建图标文件，支持多种图像格式的输入", "Icons24", PageToolEnum.Converters),
        ["FFConverterPage"] = new("FFConverterPage", "媒体格式转换", "支持多种音频和视频格式之间的转换，便于媒体文件的使用和播放", "LearningApp24", PageToolEnum.Converters),

        // ---- Utility（8）----
        ["UUIDGeneratorPage"] = new("UUIDGeneratorPage", "UUID 生成", "通用唯一识别码（UUID）生成工具", "Likert24", PageToolEnum.Utility),
        ["PasswordGeneratorPage"] = new("PasswordGeneratorPage", "密码生成", "生成随机密码，支持自定义长度和复杂度，增强账户安全性", "Password24", PageToolEnum.Utility),
        ["HashGeneratorPage"] = new("HashGeneratorPage", "哈希散列（Hash）生成工具", "生成数据的哈希值，支持多种哈希算法（如 MD5、SHA-1、SHA-256），用于数据完整性验证", "Fingerprint24", PageToolEnum.Utility),
        ["MimeTypePage"] = new("MimeTypePage", "MIME类型查询", "查询文件扩展名对应的MIME类型，支持模糊搜索", "DocumentSearch24", PageToolEnum.Utility),
        ["TimestampToolPage"] = new("TimestampToolPage", "Unix 时间戳转换", "在 Unix 时间戳和可读日期之间进行转换，便于时间数据的处理", "TimePicker24", PageToolEnum.Utility),
        ["ClipboardManagerPage"] = new("ClipboardManagerPage", "剪贴板管理", "记录剪贴板历史，支持文本与图片的搜索、复制和删除", "ClipboardPaste24", PageToolEnum.Utility),
        ["AndroidKeytoolPage"] = new("AndroidKeytoolPage", "Android证书生成", "Android平台打包发布apk应用，需要使用数字证书（.keystore文件）进行签名", "Certificate24", PageToolEnum.Utility),
        ["AdbToolPage"] = new("AdbToolPage", "ADB工具", "通过adb我们可以在Eclipse中方便通过DDMS来调试Android程序", "Bug24", PageToolEnum.Utility),

        // ---- Debugging（12，含尚未迁移的 DotNetInstall）----
        ["ApiClientPage"] = new("ApiClientPage", "Htttp模拟请求", "HTTP POST/GET 模拟请求工具", "Pin24", PageToolEnum.Debugging),
        ["PingPage"] = new("PingPage", "Ping检测", "检测本地计算机与目标主机之间的连通性和网络通信质量", "Pin24", PageToolEnum.Debugging),
        ["ColorPage"] = new("ColorPage", "常用颜色", "提供常用颜色的选择和显示，便于设计和开发使用", "Color24", PageToolEnum.Debugging),
        ["ColorPickerPage"] = new("ColorPickerPage", "取色工具", "从屏幕上获取颜色值，支持多种颜色格式的显示和复制", "DesktopEdit24", PageToolEnum.Debugging),
        ["SocketPage"] = new("SocketPage", "Socket调试", "调试网络 Socket 通信，支持数据的发送和接收，便于网络应用的测试", "PhoneTablet24", PageToolEnum.Debugging),
        ["MqttPage"] = new("MqttPage", "MQTT测试", "测试和调试 MQTT 协议的消息传递，支持发布和订阅功能", "PlugDisconnected24", PageToolEnum.Debugging),
        ["SerialPortPage"] = new("SerialPortPage", "串口调试", "调试串口通信，支持数据的发送和接收，便于设备间的通信测试", "SerialPort24", PageToolEnum.Debugging),
        ["DatabaseSyncPage"] = new("DatabaseSyncPage", "数据库同步", "数据库结构和数据同步工具", "Database24", PageToolEnum.Debugging),
        ["PortManagerPage"] = new("PortManagerPage", "端口管理", "端口管理", "PortUsbA24", PageToolEnum.Debugging),
        ["PortProxyPage"] = new("PortProxyPage", "端口转发", "端口转发", "PortUsbA24", PageToolEnum.Debugging),
        ["FrontEnvDevPage"] = new("FrontEnvDevPage", "环境部署", "一键配置Node.js开发环境，包括pnpm、TypeScript等工具", "DeveloperBoard20", PageToolEnum.Debugging),
        ["DotNetInstallPage"] = new("DotNetInstallPage", "DotNet版本管理", ".NET Version Manager，在计算机上安装指定的 .NET 工具。", "SearchSettings20", PageToolEnum.Debugging),

        // ---- Management（12，含尚未迁移的 MouseKey / VideoManage）----
        ["SystemToolPage"] = new("SystemToolPage", "系统工具", "Windows系统工具", "System24", PageToolEnum.Management),
        ["ChatPage"] = new("ChatPage", "AI 助手", "AI 聊天助手", "Bot24", PageToolEnum.Management),
        ["WinStartupPage"] = new("WinStartupPage", "开机启动", "管理开机启动项，控制系统启动时加载的程序", "Classification24", PageToolEnum.Management),
        ["RegistryScanPage"] = new("RegistryScanPage", "注册表扫描", "Windows系统注册表扫描工具", "TextBulletListTree24", PageToolEnum.Management),
        ["ProcessPage"] = new("ProcessPage", "系统进程", "查看和管理系统进程，支持进程的启动、结束和信息查看", "Memory16", PageToolEnum.Management),
        ["RemoteDesktopPage"] = new("RemoteDesktopPage", "远程桌面", "Windows系统远程桌面工具", "GlobeDesktop24", PageToolEnum.Management),
        ["SoftManagePage"] = new("SoftManagePage", "软件卸载", "管理和卸载系统中的软件，清理不必要的应用程序", "Delete24", PageToolEnum.Management),
        ["FileSearchPage"] = new("FileSearchPage", "文件搜索", "文件搜索工具", "DocumentSearch24", PageToolEnum.Management),
        ["BookmarkPage"] = new("BookmarkPage", "书签管理", "网页书签管理工具", "Link24", PageToolEnum.Management),
        ["JunkCleanerPage"] = new("JunkCleanerPage", "垃圾清理", "清理系统垃圾文件，释放磁盘空间", "Delete24", PageToolEnum.Management),
        ["WinsOptimizerPage"] = new("WinsOptimizerPage", "系统优化", "Windows提供系统优化建议和工具，提升系统性能和响应速度", "WindowDevTools24", PageToolEnum.Management),
        ["MouseKeyPage"] = new("MouseKeyPage", "鼠标键盘录制", "记录用户的鼠标和键盘操作，便于回放和分析", "KeyboardMouse16", PageToolEnum.Management),
        ["VideoManagePage"] = new("VideoManagePage", "视频管理", "批量管理和播放视频文件", "VideoClipMultiple20", PageToolEnum.Management),

        // ---- Mediaing（5，含尚未迁移的 VideoCrop）----
        ["GifGatherPage"] = new("GifGatherPage", "Gif录制", "录制屏幕活动并保存为 GIF 动画，便于分享和展示", "Gif24", PageToolEnum.Mediaing),
        ["MusicPage"] = new("MusicPage", "音乐播放器", "播放本地音频文件，支持多种音频格式，提供基本的播放控制功能", "MusicNote2Play20", PageToolEnum.Mediaing),
        ["ScreenCutPage"] = new("ScreenCutPage", "截图工具", "截图工具用于快速捕捉屏幕内容，支持全屏、窗口和区域截图。用户可以选择特定区域进行捕捉，并在截图后进行简单的编辑和标注。支持将截图保存为多种格式，便于分享和记录信息", "ScanCamera24", PageToolEnum.Mediaing),
        ["RecorderPage"] = new("RecorderPage", "录屏", "录制屏幕活动，支持音频录制，便于制作教程和演示", "CameraDome24", PageToolEnum.Mediaing),
        // ⚠️ VideoCropPage 的 [GalleryPage] 只有 3 个参数（旧工程该处是**编译不通过的历史残留**，
        //    经确认未参与构建），此处按"取已有信息 + 组内最近语义"补齐，仅用于收藏写库。
        ["VideoCropPage"] = new("VideoCropPage", "视频剪辑", "视频剪辑", "VideoSwitch24", PageToolEnum.Mediaing),

        // ---- Node（2）----
        ["HomePage"] = new("HomePage", "首页", "快捷页面", "Home24", PageToolEnum.Node),
        ["SettingsPage"] = new("SettingsPage", "设置", "", "Settings24", PageToolEnum.Node),
    };

    /// <summary>按旧页面类名取元数据。</summary>
    public static LegacyPageMeta? Find(string? legacyPageName)
    {
        if (string.IsNullOrWhiteSpace(legacyPageName))
        {
            return null;
        }

        return Pages.TryGetValue(legacyPageName.Trim(), out LegacyPageMeta? meta) ? meta : null;
    }

    /// <summary>全部条目（e2e 交叉校验用：应与 <see cref="LegacyPageRoutes.All"/> 的键集一致）。</summary>
    public static IReadOnlyDictionary<string, LegacyPageMeta> All => Pages;
}
