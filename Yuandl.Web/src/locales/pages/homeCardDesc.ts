/**
 * 首页卡片墙 —— 卡片描述词条（中文 / English 成对）。
 * 命名空间：`pages.homeCardDesc`
 *
 * 🔴 键与 `routeTitles` **完全同构**（同一路由名派生的 key）——
 *    标题、描述、菜单项三处指向同一页面时键必须一致，否则必然漂移。
 *    `NavigationCard.Title` 存 `pages.routeTitles.<key>`，描述则由前端按同一个
 *    `<key>` 从本文件取，数据库不再保存任何界面文案。
 *
 * 🔴 覆盖 `LegacyPageCatalog` 的**全部 62 个页面**，不是库里的存量行数 ——
 *    `HomeToggleFavorite` 允许任意已迁移页面加入收藏并写库，
 *    少一条就会让收藏出来的卡片描述空白。
 */

import type { PageMessages } from '../catalog-types/types'

const zh = {
  // Encoding（8）
  encodingBase64: "将数据编码为 Base64 格式，便于在文本环境中传输和存储，支持解码操作",
  encodingUnicodeConvert: "文本与 Unicode 转义串双向互转，支持 JS、C#、HTML 实体、URL、UTF-8/UTF-16 字节等口径",
  encodingUrl: "对 URL 中的特殊字符进行编码，以确保 URL 的有效性，支持解码操作以还原原始字符串",
  encodingHtml: "将 HTML 特殊字符转换为对应的 HTML 实体，或将 HTML 实体转换回字符，确保网页内容的正确显示",
  encodingGzip: "对数据进行 GZip 压缩和解压缩，减少数据传输的大小，提高效率",
  encodingCron: "解析 Cron 表达式，帮助用户理解和生成定时任务的时间设置",
  encodingJwt: "对 JSON Web Token (JWT) 进行加密和解密，确保数据的安全传输和验证",
  encodingCertificate: "解析和解码数字证书，显示证书的详细信息，便于安全性检查",
  encodingDevCert: "自签本地根证书并签发多域名开发证书，装信任、导出 PFX，打通本地 HTTPS",
  encodingQrcode: "生成和解析二维码，便于信息的快速分享和读取",

  // String（5）
  stringUtilities: "提供多种字符串处理功能，如大写转换、排序、查找和替换等",
  stringRegex: "提供正则表达式的测试和验证工具，便于字符串匹配和处理",
  stringTextReplace: "在文本中进行批量查找和替换，提升文本处理效率",
  stringEscape: "对文本进行转义和反转义，便于在不同开发环境中使用",
  stringTexttospeech: "将文本转换为语音，支持导出音频，便于信息的语音输出",

  // DataFormat（4）
  dataformatJson: "将 JSON 数据进行格式化，便于阅读和调试，支持压缩和美化操作",
  dataformatXml: "将 XML 数据进行格式化，便于阅读和调试，支持压缩和美化操作",
  dataformatSql: "对 SQL 查询语句进行格式化，提升可读性，便于调试和优化",
  dataformatCss: "对 CSS 代码进行格式化，提升可读性，便于维护和调试",
  dataformatClipPath:
    "可视化拖拽顶点生成 clip-path 裁剪形状，支持多边形、圆形、椭圆与内缩矩形，输出 CSS、Tailwind 和 SVG",
  dataformatGlass: "backdrop-filter 磨砂玻璃效果可视化调参，实时预览后直接复制 CSS",
  dataformatTextShadow: "多层文字阴影可视化调参，内置霓虹、描边、立体字等常用预设",
  dataformatPalette: "从主色派生明度色阶与和谐配色，复制为 CSS 变量、SCSS、Tailwind 或 JSON",
  dataformatCssButton: "可视化调按钮外观与悬停效果，实时预览后直接复制 CSS",

  // Converters（5）
  convertersNumberBase: "在不同进制（如二进制、十进制、十六进制）之间进行转换，便于数值处理",
  convertersJsonToCode: "将 JSON 文本生成对应语言的实体类代码",
  convertersJsonYaml: "在 JSON 和 YAML 格式之间进行转换，便于不同格式的数据处理和存储",
  convertersIco: "将图像文件转换为 ICO 格式，便于创建图标文件，支持多种图像格式的输入",
  convertersFfmpeg: "支持多种音频和视频格式之间的转换，便于媒体文件的使用和播放",
  convertersDocConvert:
    "Word、PDF、图片互相转换：PDF 转图片、图片转 PDF/Word、Word 转 PDF/图片，全部在本机完成",

  // Utility（9）
  utilityUuid: "通用唯一识别码（UUID）生成工具",
  utilityPassword: "生成随机密码，支持自定义长度和复杂度，增强账户安全性",
  utilityHash: "生成数据的哈希值，支持多种哈希算法（如 MD5、SHA-1、SHA-256），用于数据完整性验证",
  utilityMime: "查询文件扩展名对应的 MIME 类型，支持模糊搜索",
  utilityTimestamp: "在 Unix 时间戳和可读日期之间进行转换，便于时间数据的处理",
  utilityClipboard: "记录剪贴板历史，支持文本与图片的搜索、复制和删除",
  utilityAndroidKeytool: "Android 平台打包发布 APK 应用，需要使用数字证书（.keystore 文件）进行签名",
  utilityAdb: "通过 adb 命令调试与管理 Android 设备",
  utilityDotnetInstall: ".NET 版本管理器，在计算机上安装指定的 .NET 工具",

  // Debugging（11）
  debuggingApiClient: "HTTP POST/GET 模拟请求工具",
  debuggingPing: "检测本地计算机与目标主机之间的连通性和网络通信质量",
  debuggingColor: "提供常用颜色的选择和显示，便于设计和开发使用",
  debuggingColorPicker: "从屏幕上获取颜色值，支持多种颜色格式的显示和复制",
  debuggingSocket: "调试网络 Socket 通信，支持数据的发送和接收，便于网络应用的测试",
  debuggingMqtt: "测试和调试 MQTT 协议的消息传递，支持发布和订阅功能",
  debuggingSerial: "调试串口通信，支持数据的发送和接收，便于设备间的通信测试",
  debuggingDatabaseSync: "数据库结构和数据同步工具",
  debuggingPortManager: "查看与管理本机端口占用情况",
  debuggingPortProxy: "将本机端口转发到其他主机或端口",
  debuggingFrontEnv: "一键配置 Node.js 开发环境，包括 pnpm、TypeScript 等工具",

  // Management（13）
  managementSystemTool: "Windows 系统工具",
  managementChat: "AI 聊天助手",
  managementWinStartup: "管理开机启动项，控制系统启动时加载的程序",
  managementRegistryScan: "Windows 系统注册表扫描工具",
  managementProcess: "查看和管理系统进程，支持进程的启动、结束和信息查看",
  managementRemoteDesktop: "Windows 系统远程桌面工具",
  managementSoftManage: "管理和卸载系统中的软件，清理不必要的应用程序",
  managementFileSearch: "按名称或内容搜索本机文件",
  managementBookmark: "网页书签管理工具",
  managementJunkCleaner: "清理系统垃圾文件，释放磁盘空间",
  managementWinsOptimizer: "提供系统优化建议和工具，提升系统性能和响应速度",
  managementMouseKey: "记录用户的鼠标和键盘操作，便于回放和分析",
  managementVideoManage: "批量管理和播放视频文件",
  managementAssemblyInspect: "只读解析 .NET dll / exe：目标框架、程序集引用、公开类型树与程序集特性，不执行目标代码",
  managementFirewall: "查看与启停 Windows 防火墙规则：按程序、端口、方向、动作筛选，支持新建端口规则（写操作需管理员）",
  managementIis: "管理本机 IIS 站点与应用池：查看绑定与状态、启停站点、回收应用池（未安装 IIS 时显示安装引导）",

  // Mediaing（5）
  mediaingGif: "录制屏幕活动并保存为 GIF 动画，便于分享和展示",
  mediaingMusic: "播放本地音频文件，支持多种音频格式，提供基本的播放控制功能",
  mediaingScreencut: "快速捕捉屏幕内容，支持全屏、窗口和区域截图，并可进行简单的编辑和标注",
  mediaingRecorder: "录制屏幕活动，支持音频录制，便于制作教程和演示",
  mediaingVideoCrop: "裁剪与剪辑视频片段",
  mediaingVideoTranscript: "从视频/音频中离线提取口播文案，支持时间戳分段与 SRT 导出",

  // Node（2）
  home: "快捷页面",
  settings: "应用设置",
} as const

const en: PageMessages<typeof zh> = {
  // Encoding
  encodingBase64:
    "Encode data to Base64 for transport and storage in text environments, with decoding back to the original data",
  encodingUnicodeConvert:
    "Two-way conversion between text and Unicode escapes: JS, C#, HTML entities, URL and UTF-8/UTF-16 bytes",
  encodingUrl:
    "Percent-encode special characters so URLs stay valid, and decode them back to the original string",
  encodingHtml:
    "Convert special characters to HTML entities and back, so web content displays correctly",
  encodingGzip:
    "Compress and decompress data with GZip to reduce transfer size and improve efficiency",
  encodingCron:
    "Parse cron expressions to understand and generate scheduled task timings",
  encodingJwt:
    "Encode and decode JSON Web Tokens (JWT) for secure transfer and verification",
  encodingCertificate:
    "Parse and decode digital certificates and show their details for security review",
  encodingDevCert:
    "Create a local root CA, issue multi-domain dev certificates, install trust and export PFX for local HTTPS",
  encodingQrcode:
    "Generate and parse QR codes for quick information sharing and scanning",

  // String
  stringUtilities:
    "Multiple string utilities such as case conversion, sorting, search and replace",
  stringRegex:
    "Test and validate regular expressions for string matching and processing",
  stringTextReplace: "Batch find and replace across text to speed up editing",
  stringEscape:
    "Escape and unescape text for use across different development environments",
  stringTexttospeech:
    "Convert text to speech and export the audio for spoken output",

  // DataFormat
  dataformatJson:
    "Format JSON for easier reading and debugging, with minify and beautify options",
  dataformatXml:
    "Format XML for easier reading and debugging, with minify and beautify options",
  dataformatSql:
    "Format SQL queries to improve readability for debugging and tuning",
  dataformatCss:
    "Format CSS for better readability, easier maintenance and debugging",
  dataformatClipPath:
    "Drag vertices to build clip-path shapes, covering polygon, circle, ellipse and inset with CSS, Tailwind and SVG output",
  dataformatGlass: "Tune backdrop-filter glassmorphism visually and copy the CSS out",
  dataformatTextShadow: "Layer text shadows with presets for neon, outline and 3D looks",
  dataformatPalette: "Derive shades and harmony colors from one base color, copy as CSS vars, SCSS, Tailwind or JSON",
  dataformatCssButton: "Style buttons and hover effects visually, then copy the CSS out",

  // Converters
  convertersNumberBase:
    "Convert between number bases such as binary, decimal and hexadecimal",
  convertersJsonToCode: "Generate entity class code in the target language from JSON",
  convertersJsonYaml:
    "Convert between JSON and YAML for different data handling and storage needs",
  convertersIco:
    "Convert images to ICO to create icon files, with support for many input formats",
  convertersFfmpeg:
    "Convert between audio and video formats for easier playback and reuse",
  convertersDocConvert:
    "Convert between Word, PDF and images: PDF to images, images to PDF/Word, Word to PDF/images — all processed locally",

  // Utility
  utilityUuid: "Generate universally unique identifiers (UUID)",
  utilityPassword:
    "Generate random passwords with custom length and complexity for stronger account security",
  utilityHash:
    "Compute data hashes with MD5, SHA-1, SHA-256 and more for integrity verification",
  utilityMime: "Look up the MIME type for a file extension, with fuzzy search",
  utilityTimestamp: "Convert between Unix timestamps and human-readable dates",
  utilityClipboard:
    "Keep clipboard history with search, copy and delete for text and images",
  utilityAndroidKeytool:
    "Create the digital certificate (.keystore) required to sign Android APK releases",
  utilityAdb: "Debug and manage Android devices with adb commands",
  utilityDotnetInstall:
    ".NET Version Manager — install specific .NET tools on this computer",

  // Debugging
  debuggingApiClient: "Send simulated HTTP GET and POST requests",
  debuggingPing:
    "Check connectivity and network quality between this computer and a target host",
  debuggingColor: "Browse and copy common colors for design and development",
  debuggingColorPicker: "Pick colors from the screen and copy them in several formats",
  debuggingSocket:
    "Debug socket connections with send and receive for network testing",
  debuggingMqtt: "Test and debug MQTT messaging with publish and subscribe",
  debuggingSerial:
    "Debug serial port communication with send and receive for device testing",
  debuggingDatabaseSync: "Synchronize database schema and data",
  debuggingPortManager: "Inspect and manage port usage on this computer",
  debuggingPortProxy: "Forward a local port to another host or port",
  debuggingFrontEnv:
    "One-click Node.js development setup, including pnpm and TypeScript",

  // Management
  managementSystemTool: "Windows system tools",
  managementChat: "AI chat assistant",
  managementWinStartup: "Manage startup entries that launch when Windows starts",
  managementRegistryScan: "Scan the Windows registry",
  managementProcess:
    "View and manage system processes, including start, stop and details",
  managementRemoteDesktop: "Windows remote desktop tools",
  managementSoftManage:
    "Manage and uninstall software to remove unwanted applications",
  managementFileSearch: "Search local files by name or content",
  managementBookmark: "Manage web bookmarks",
  managementJunkCleaner: "Clean junk files to free up disk space",
  managementWinsOptimizer:
    "Apply Windows optimization tweaks to improve performance and responsiveness",
  managementMouseKey:
    "Record mouse and keyboard actions for playback and analysis",
  managementVideoManage: "Manage and play video files in batches",
  managementAssemblyInspect:
    "Read-only inspection of .NET dll / exe files: target framework, assembly references, public type tree and assembly attributes, without executing the target code",
  managementFirewall:
    "View and toggle Windows firewall rules: filter by program, port, direction and action; create port rules (writes need admin)",
  managementIis:
    "Manage local IIS sites and app pools: inspect bindings and state, start / stop sites, recycle pools (shows install guidance when IIS is absent)",

  // Mediaing
  mediaingGif: "Record screen activity as GIF animations for sharing",
  mediaingMusic:
    "Play local audio files in several formats with basic playback controls",
  mediaingScreencut:
    "Capture the screen — full screen, window or region — then annotate and save in several formats",
  mediaingRecorder: "Record the screen with audio for tutorials and demos",
  mediaingVideoCrop: "Trim and edit video clips",
  mediaingVideoTranscript:
    "Extract spoken text from video/audio fully offline, with timestamped segments and SRT export",

  // Node
  home: "Quick access to all tools",
  settings: "Application settings",
}

export default { zh, en }
