import { createRouter, createWebHashHistory } from 'vue-router'
import type { RouteRecordRaw } from 'vue-router'
import { ref } from 'vue'

/**
 * 路由表 —— 取代原 WPF 端的 `[GalleryPage]` 反射发现机制（方案 §6.2）。
 * 页面发现从此由前端负责，后端不再参与。
 *
 * 采用 hash 模式：宿主用 WebView2 的虚拟主机映射承载静态目录，没有服务端 SPA 回退，
 * hash 模式可避免深层链接 404。
 */
const routes: RouteRecordRaw[] = [
  {
    path: '/',
    name: 'home',
    component: () => import('@/views/common/HomeView.vue'),
    meta: { titleKey: 'home', icon: 'HomeFilled' },
  },
  {
    path: '/bridge',
    name: 'bridge',
    component: () => import('@/views/common/HostBridgeView.vue'),
    meta: { titleKey: 'bridge', icon: 'Connection' },
  },
  {
    path: '/encoding/base64',
    name: 'encoding-base64',
    component: () => import('@/views/encoding/Base64View.vue'),
    meta: { titleKey: 'encodingBase64', icon: 'Key' },
  },
  {
    path: '/encoding/url',
    name: 'encoding-url',
    component: () => import('@/views/encoding/UrlCodecView.vue'),
    meta: { titleKey: 'encodingUrl', icon: 'Link' },
  },
  {
    path: '/encoding/html',
    name: 'encoding-html',
    component: () => import('@/views/encoding/HtmlCodecView.vue'),
    meta: { titleKey: 'encodingHtml', icon: 'Document' },
  },
  {
    // HTML 富文本清理：DOMParser 惰性文档 + 标签/属性白名单清洗，输出安全 HTML/纯文本/Markdown
    path: '/encoding/html-sanitize',
    name: 'encoding-html-sanitize',
    component: () => import('@/views/encoding/HtmlSanitizeView.vue'),
    meta: { titleKey: 'encodingHtmlSanitize', icon: 'Brush' },
  },
  {
    path: '/encoding/gzip',
    name: 'encoding-gzip',
    component: () => import('@/views/encoding/GzipCodecView.vue'),
    meta: { titleKey: 'encodingGzip', icon: 'Box' },
  },
  {
    path: '/encoding/cron',
    name: 'encoding-cron',
    component: () => import('@/views/encoding/CronParserView.vue'),
    meta: { titleKey: 'encodingCron', icon: 'Timer' },
  },
  {
    // JWT 验签 + 签发已合并为一个页面的两个 Tab（原「JWT 解密/加密」页下线），
    // 路由沿用 /encoding/jwt 这个更短的地址；旧的 /encoding/jwt-verify 见下方重定向。
    path: '/encoding/jwt',
    name: 'encoding-jwt',
    component: () => import('@/views/encoding/JwtVerifyView.vue'),
    meta: { titleKey: 'encodingJwt', icon: 'Stamp' },
  },
  {
    // ASCII / Unicode / URL / HTML 实体逐字符对照 + 整串转义 + ASCII 全表
    path: '/encoding/char-code',
    name: 'encoding-char-code',
    component: () => import('@/views/encoding/CharCodeView.vue'),
    meta: { titleKey: 'encodingCharCode', icon: 'Cpu' },
  },
  {
    // 乱码修复（UTF-8 ↔ GBK 误读还原）/ 编码互转 / BOM / 字节透视
    path: '/encoding/fix',
    name: 'encoding-fix',
    component: () => import('@/views/encoding/EncodingFixView.vue'),
    meta: { titleKey: 'encodingFix', icon: 'Refresh' },
  },
  {
    // 批量分段 + 逐段候选打分（utilities/encodingDetect.ts）
    path: '/encoding/detect',
    name: 'encoding-detect',
    component: () => import('@/views/encoding/EncodingDetectView.vue'),
    meta: { titleKey: 'encodingDetect', icon: 'Search' },
  },
  {
    path: '/encoding/certificate',
    name: 'encoding-certificate',
    component: () => import('@/views/encoding/CertificateView.vue'),
    meta: { titleKey: 'encodingCertificate', icon: 'Postcard' },
  },
  {
    // 生成/识别/摄像头全在宿主（ZXing + OpenCvSharp），纯逻辑与文案在 utils/barcode.ts
    path: '/encoding/qrcode',
    name: 'encoding-qrcode',
    component: () => import('@/views/encoding/QRCodeView.vue'),
    meta: { titleKey: 'encodingQrcode', icon: 'Grid' },
  },
  {
    // 二维码批量生成：多条内容循环走宿主 ZXing（native.BarcodeGenerate），导出走 file.WriteBase64
    path: '/encoding/qr-batch',
    name: 'encoding-qr-batch',
    component: () => import('@/views/encoding/QrBatchView.vue'),
    meta: { titleKey: 'encodingQrBatch', icon: 'Grid' },
  },
  {
    // 「JWT 验签」已并入「JWT 工具」（验签 / 签发 两个 Tab）；保留旧路由做重定向
    path: '/encoding/jwt-verify',
    redirect: '/encoding/jwt',
  },
  {
    path: '/string/utilities',
    name: 'string-utilities',
    component: () => import('@/views/string/StringUtilitiesToolView.vue'),
    meta: { titleKey: 'stringUtilities', icon: 'Operation' },
  },
  {
    path: '/string/regex',
    name: 'string-regex',
    component: () => import('@/views/string/RegexMatchView.vue'),
    meta: { titleKey: 'stringRegex', icon: 'Search' },
  },
  {
    // 把一条正则搬到 8 种目标语言：转义层级 / 命名分组 / 选项传法各自处理
    path: '/string/regex-codegen',
    name: 'string-regex-codegen',
    component: () => import('@/views/string/RegexCodegenView.vue'),
    meta: { titleKey: 'stringRegexCodegen', icon: 'Cpu' },
  },
  {
    // 正则 railroad 语法图：自写解析器 + SVG 布局（utils/railroad.ts），输入即渲染
    path: '/string/regex-viz',
    name: 'string-regex-viz',
    component: () => import('@/views/string/RegexVizView.vue'),
    meta: { titleKey: 'stringRegexViz', icon: 'Share' },
  },
  {
    // 文本 → 18 种 Unicode 花样字变体（utils/fancyText.ts），单击整行复制
    path: '/string/fancy-text',
    name: 'string-fancy-text',
    component: () => import('@/views/string/FancyTextView.vue'),
    meta: { titleKey: 'stringFancyText', icon: 'EditPen' },
  },
  {
    // 拼音/简繁转换：pinyin-pro（多音字整句匹配）+ opencc-js（地区词汇转换），纯前端
    path: '/string/pinyin',
    name: 'string-pinyin',
    component: () => import('@/views/string/PinyinConvertView.vue'),
    meta: { titleKey: 'stringPinyin', icon: 'Position' },
  },
  {
    path: '/string/text-replace',
    name: 'string-text-replace',
    component: () => import('@/views/string/TextReplaceView.vue'),
    meta: { titleKey: 'stringTextReplace', icon: 'Switch' },
  },
  {
    path: '/string/escape',
    name: 'string-escape',
    component: () => import('@/views/string/StringEscapeView.vue'),
    meta: { titleKey: 'stringEscape', icon: 'EditPen' },
  },
  {
    path: '/string/texttospeech',
    name: 'string-texttospeech',
    component: () => import('@/views/string/TextToSpeechView.vue'),
    meta: { titleKey: 'stringTexttospeech', icon: 'Microphone' },
  },
  {
    path: '/dataformat/json',
    name: 'dataformat-json',
    component: () => import('@/views/dataformat/JsonFormatView.vue'),
    meta: { titleKey: 'dataformatJson', icon: 'DataLine' },
  },
  {
    // JSONPath 查询（jsonpath-plus）：输入即查询，命中列表 + 选中项详情
    path: '/dataformat/json-path',
    name: 'dataformat-json-path',
    component: () => import('@/views/dataformat/JsonPathView.vue'),
    meta: { titleKey: 'dataformatJsonPath', icon: 'Search' },
  },
  {
    // 文本对比（自研行级 + 字符级 LCS，无第三方 diff 库）
    path: '/string/text-diff',
    name: 'string-text-diff',
    component: () => import('@/views/string/TextDiffView.vue'),
    meta: { titleKey: 'stringTextDiff', icon: 'Switch' },
  },
  {
    // 标准 unified diff 生成（LCS + 上下文窗口合并）/ 解析 / 应用（模糊定位）/ 反向
    path: '/string/patch',
    name: 'string-patch',
    component: () => import('@/views/string/UnifiedDiffView.vue'),
    meta: { titleKey: 'stringPatch', icon: 'DocumentCopy' },
  },
  {
    path: '/dataformat/xml',
    name: 'dataformat-xml',
    component: () => import('@/views/dataformat/XmlFormatView.vue'),
    meta: { titleKey: 'dataformatXml', icon: 'Tickets' },
  },
  {
    // OpenAPI / Swagger v2+v3 解析归一：接口列表 + 参数/请求体/响应/cURL + 导出 MD
    path: '/dataformat/openapi',
    name: 'dataformat-openapi',
    component: () => import('@/views/dataformat/OpenApiView.vue'),
    meta: { titleKey: 'dataformatOpenapi', icon: 'Connection' },
  },
  {
    // HTTP 头诊断：CORS / 缓存 / 安全头 / 通用问题，按级别汇总
    path: '/dataformat/http-headers',
    name: 'dataformat-http-headers',
    component: () => import('@/views/dataformat/HttpHeadersView.vue'),
    meta: { titleKey: 'dataformatHttpHeaders', icon: 'Aim' },
  },
  {
    // SQL 方言互转（MySQL/PostgreSQL/SQL Server/Oracle）+ WHERE → MongoDB
    path: '/dataformat/sql-dialect',
    name: 'dataformat-sql-dialect',
    component: () => import('@/views/dataformat/SqlDialectView.vue'),
    meta: { titleKey: 'dataformatSqlDialect', icon: 'Switch' },
  },
  {
    // Unix 权限计算器：数字 ↔ rwx 双向换算 + chmod 命令输出，纯前端
    path: '/utility/permission-calc',
    name: 'utility-permission-calc',
    component: () => import('@/views/utility/PermissionCalcView.vue'),
    meta: { titleKey: 'utilityPermissionCalc', icon: 'Key' },
  },
  {
    // 连接串解析器：URL 式 / 键值式两类格式，密码打码 + 反向拼装
    path: '/utility/conn-string',
    name: 'utility-conn-string',
    component: () => import('@/views/utility/ConnStringView.vue'),
    meta: { titleKey: 'utilityConnString', icon: 'Coin' },
  },
  {
    // 数字进制转换
    path: '/converters/number-base',
    name: 'converters-number-base',
    component: () => import('@/views/converters/NumberBaseView.vue'),
    meta: { titleKey: 'convertersNumberBase', icon: 'Switch' },
  },
  {
    // IEEE754 浮点数查看器：DataView 位拆解（符号/指数/尾数）+ 位模式反解，纯前端
    path: '/converters/float754',
    name: 'converters-float754',
    component: () => import('@/views/converters/FloatView.vue'),
    meta: { titleKey: 'convertersFloat754', icon: 'DataLine' },
  },
  {
    // 单位换算大全：10 域单位 + 人民币大写 + 大小写转换 + 汇率（frankfurter.app，无密钥 CORS 开放）
    path: '/converters/unit-convert',
    name: 'converters-unit-convert',
    component: () => import('@/views/converters/UnitConvertView.vue'),
    meta: { titleKey: 'convertersUnitConvert', icon: 'ScaleToOriginal' },
  },
  {
    // 两 Tab：JSON 转代码（7 种语言）/ SQL 转实体（四种方言 CREATE TABLE → 五种语言）
    path: '/converters/json-to-code',
    name: 'converters-json-to-code',
    component: () => import('@/views/converters/JsonToCodeView.vue'),
    meta: { titleKey: 'convertersJsonToCode', icon: 'Cpu' },
  },
  {
    path: '/converters/json-yaml',
    name: 'converters-json-yaml',
    component: () => import('@/views/converters/JsonYamlView.vue'),
    meta: { titleKey: 'convertersJsonYaml', icon: 'SwitchFilled' },
  },
  {
    // 以样例数据反推 JSON Schema（draft-07 子集），并对数据做校验
    path: '/converters/json-schema',
    name: 'converters-json-schema',
    component: () => import('@/views/converters/JsonSchemaView.vue'),
    meta: { titleKey: 'convertersJsonSchema', icon: 'Files' },
  },
  {
    // 保注释式规整（原地压缩缩进）+ 错误定位到行列
    path: '/converters/yaml-format',
    name: 'converters-yaml-format',
    component: () => import('@/views/converters/YamlFormatView.vue'),
    meta: { titleKey: 'convertersYamlFormat', icon: 'Document' },
  },
  {
    // XML ↔ JSON（fast-xml-parser）：属性前缀 / 文本键 / 类型保持 / 标签名净化
    path: '/converters/xml-json',
    name: 'converters-xml-json',
    component: () => import('@/views/converters/XmlJsonView.vue'),
    meta: { titleKey: 'convertersXmlJson', icon: 'Tickets' },
  },
  {
    // CSV ↔ JSON（手写 RFC 4180 状态机，支持引号内分隔符/换行、CRLF、类型推断）
    path: '/converters/csv-json',
    name: 'converters-csv-json',
    component: () => import('@/views/converters/CsvJsonView.vue'),
    meta: { titleKey: 'convertersCsvJson', icon: 'Grid' },
  },
  {
    path: '/converters/ico',
    name: 'converters-ico',
    component: () => import('@/views/converters/IcoConverterView.vue'),
    meta: { titleKey: 'convertersIco', icon: 'Picture' },
  },
  {
    // 转码（ffmpeg.exe 子进程 + 进度流解析 + 进程级并行）全在宿主（Services/FFConverter）；
    // 不截断前 30 秒、按目标格式类别分流参数、可配并发度
    path: '/converters/ffmpeg',
    name: 'converters-ffmpeg',
    component: () => import('@/views/mediaing/FFConverterView.vue'),
    meta: { titleKey: 'convertersFfmpeg', icon: 'Film' },
  },
  {
    path: '/utility/uuid',
    name: 'utility-uuid',
    component: () => import('@/views/utility/UuidGeneratorView.vue'),
    meta: { titleKey: 'utilityUuid', icon: 'Tickets' },
  },
  {
    path: '/utility/password',
    name: 'utility-password',
    component: () => import('@/views/utility/PasswordGeneratorView.vue'),
    meta: { titleKey: 'utilityPassword', icon: 'Lock' },
  },
  {
    // 加解密工具箱：WebCrypto（AES-GCM/CBC + PBKDF2、RSA-OAEP、SHA），纯前端不出网
    path: '/utility/crypto-toolbox',
    name: 'utility-crypto-toolbox',
    component: () => import('@/views/utility/CryptoToolboxView.vue'),
    meta: { titleKey: 'utilityCryptoToolbox', icon: 'Lock' },
  },
  {
    path: '/utility/hash',
    name: 'utility-hash',
    component: () => import('@/views/utility/HashGeneratorView.vue'),
    meta: { titleKey: 'utilityHash', icon: 'Document' },
  },
  {
    // 图片 ↔ Base64 双向：拖入/粘贴/读剪贴板取图，输出 data URL / 裸 Base64 / CSS
    path: '/utility/base64-image',
    name: 'utility-base64-image',
    component: () => import('@/views/utility/Base64ImageView.vue'),
    meta: { titleKey: 'utilityBase64Image', icon: 'Picture' },
  },
  {
    // 文本行处理：排序 / 去重 / 统计 / 词频 / 正则分组
    path: '/utility/text-sort',
    name: 'utility-text-sort',
    component: () => import('@/views/utility/TextSortView.vue'),
    meta: { titleKey: 'utilityTextSort', icon: 'Sort' },
  },
  {
    // MIME 类型查询已并入「开发者速查」的第四个 Tab；保留旧路由做重定向，
    // 避免用户收藏/历史记录里的 /utility/mime 变成 404。
    path: '/utility/mime',
    redirect: { path: '/utility/cheat-sheet', query: { tab: 'mime' } },
  },
  {
    // HTTP 状态码 / User-Agent / Content-Type 速查，单击整行复制
    path: '/utility/cheat-sheet',
    name: 'utility-cheat-sheet',
    component: () => import('@/views/utility/CheatSheetView.vue'),
    meta: { titleKey: 'utilityCheatSheet', icon: 'Collection' },
  },
  {
    // .gitignore / .env 模板生成（按技术栈勾选，纯数据 + 纯函数）
    path: '/utility/scaffold',
    name: 'utility-scaffold',
    component: () => import('@/views/utility/ScaffoldView.vue'),
    meta: { titleKey: 'utilityScaffold', icon: 'SetUp' },
  },
  {
    path: '/utility/timestamp',
    name: 'utility-timestamp',
    component: () => import('@/views/utility/TimestampToolView.vue'),
    meta: { titleKey: 'utilityTimestamp', icon: 'Clock' },
  },
  {
    // 区间 / 工作日 / 推算 / 年龄，纯函数在 utils/dateRange.ts
    path: '/utility/date-calc',
    name: 'utility-date-calc',
    component: () => import('@/views/utility/DateCalcView.vue'),
    meta: { titleKey: 'utilityDateCalc', icon: 'Calendar' },
  },
  {
    path: '/utility/clipboard',
    name: 'utility-clipboard',
    component: () => import('@/views/utility/ClipboardManagerView.vue'),
    meta: { titleKey: 'utilityClipboard', icon: 'CopyDocument' },
  },
  {
    path: '/utility/android-keytool',
    name: 'utility-android-keytool',
    component: () => import('@/views/utility/AndroidKeytoolView.vue'),
    meta: { titleKey: 'utilityAndroidKeytool', icon: 'Lock' },
  },
  {
    // 业务编排全在宿主（AdbSession）
    path: '/utility/adb',
    name: 'utility-adb',
    component: () => import('@/views/utility/AdbView.vue'),
    meta: { titleKey: 'utilityAdb', icon: 'Cellphone' },
  },
  {
    // 系统字体预览 + 屏幕放大镜标尺（抓屏在宿主 native.ReadScreenZoom）
    path: '/utility/font-zoom',
    name: 'utility-font-zoom',
    component: () => import('@/views/utility/FontZoomView.vue'),
    meta: { titleKey: 'utilityFontZoom', icon: 'View' },
  },
  {
    // 解析 + 重建：query 参数表可增删/启停，纯函数在 utils/urlParser.ts
    path: '/utility/url-parser',
    name: 'utility-url-parser',
    component: () => import('@/views/utility/UrlParserView.vue'),
    meta: { titleKey: 'utilityUrlParser', icon: 'Link' },
  },
  {
    path: '/debugging/ping',
    name: 'debugging-ping',
    component: () => import('@/views/debugging/PingView.vue'),
    meta: { titleKey: 'debuggingPing', icon: 'Connection' },
  },
  {
    // TCP Connect 端口探测，扫描逻辑在宿主（原生 Socket，浏览器 fetch 探不到非 HTTP 端口）
    path: '/debugging/port-scan',
    name: 'debugging-port-scan',
    component: () => import('@/views/debugging/PortScanView.vue'),
    meta: { titleKey: 'debuggingPortScan', icon: 'Connection' },
  },
  {
    // HTTP 报文解析：请求/响应双向，头部表格 + body 高亮 + 转 cURL
    path: '/debugging/http-message',
    name: 'debugging-http-message',
    component: () => import('@/views/debugging/HttpMessageView.vue'),
    meta: { titleKey: 'debuggingHttpMessage', icon: 'Promotion' },
  },
  {
    // Postman / Bruno 级 API 客户端（多协议 + 变量 + 代码生成 + 历史）。
    // 数据落远程库 `RequestGroup_info` / `Request_info`。
    path: '/debugging/api-client',
    name: 'debugging-api-client',
    component: () => import('@/views/debugging/ApiClientView.vue'),
    meta: { titleKey: 'debuggingApiClient', icon: 'Promotion' },
  },
  {
    path: '/management/system-tool',
    name: 'management-system-tool',
    component: () => import('@/views/management/SystemToolView.vue'),
    meta: { titleKey: 'managementSystemTool', icon: 'Setting' },
  },
  {
    // AI 助手页
    // 数据落远程库 `ChatSession_Info` / `ChatMessage_Info`。
    path: '/management/chat',
    name: 'management-chat',
    component: () => import('@/views/management/ChatView.vue'),
    meta: { titleKey: 'managementChat', icon: 'ChatDotRound' },
  },
  {
    path: '/management/win-startup',
    name: 'management-win-startup',
    component: () => import('@/views/management/WinStartupView.vue'),
    meta: { titleKey: 'managementWinStartup', icon: 'CaretTop' },
  },
  {
    path: '/management/registry-scan',
    name: 'management-registry-scan',
    component: () => import('@/views/management/RegistryScanView.vue'),
    meta: { titleKey: 'managementRegistryScan', icon: 'Search' },
  },
  {
    path: '/management/process',
    name: 'management-process',
    component: () => import('@/views/management/ProcessView.vue'),
    meta: { titleKey: 'managementProcess', icon: 'Cpu' },
  },
  {
    // 录制/回放全在宿主（全局低层钩子 + SendInput），前端只管脚本的增删改查。
    path: '/management/mouse-key',
    name: 'management-mouse-key',
    component: () => import('@/views/management/MouseKeyView.vue'),
    meta: { titleKey: 'managementMouseKey', icon: 'Pointer' },
  },
  {
    // 应用设置（新增页；本工程的"配置读写"统一入口）
    path: '/settings',
    name: 'settings',
    component: () => import('@/views/common/SettingsView.vue'),
    meta: { titleKey: 'settings', icon: 'Setting' },
  },
  {
    path: '/management/remote-desktop',
    name: 'management-remote-desktop',
    component: () => import('@/views/management/RemoteDesktopView.vue'),
    meta: { titleKey: 'managementRemoteDesktop', icon: 'Monitor' },
  },
  {
    path: '/debugging/color',
    name: 'debugging-color',
    component: () => import('@/views/debugging/ColorView.vue'),
    meta: { titleKey: 'debuggingColor', icon: 'Brush' },
  },
  {
    path: '/debugging/color-picker',
    name: 'debugging-color-picker',
    component: () => import('@/views/debugging/ColorPickerView.vue'),
    meta: { titleKey: 'debuggingColorPicker', icon: 'Eyedropper' },
  },
  {
    path: '/debugging/socket',
    name: 'debugging-socket',
    component: () => import('@/views/debugging/SocketDebugView.vue'),
    meta: { titleKey: 'debuggingSocket', icon: 'PhoneFilled' },
  },
  {
    path: '/debugging/mqtt',
    name: 'debugging-mqtt',
    component: () => import('@/views/debugging/MqttDebugView.vue'),
    meta: { titleKey: 'debuggingMqtt', icon: 'Link' },
  },
  {
    // SVG 工具三合一：查看/属性编辑/简单绘制，代码净化防注入，纯前端
    path: '/mediaing/svg-tool',
    name: 'mediaing-svg-tool',
    component: () => import('@/views/mediaing/SvgToolView.vue'),
    meta: { titleKey: 'mediaingSvgTool', icon: 'Picture' },
  },
  {
    // 证件照制作：Canvas 裁切对齐 + 简易换底 + 规格导出与六寸排版，纯前端
    path: '/mediaing/id-photo',
    name: 'mediaing-id-photo',
    component: () => import('@/views/mediaing/IdPhotoView.vue'),
    meta: { titleKey: 'mediaingIdPhoto', icon: 'Avatar' },
  },
  {
    // IP 归属地查询：ipapi.co 免费无密钥 CORS，纯前端
    path: '/debugging/ip-lookup',
    name: 'debugging-ip-lookup',
    component: () => import('@/views/debugging/IpLookupView.vue'),
    meta: { titleKey: 'debuggingIpLookup', icon: 'Connection' },
  },
  {
    // 世界时钟：IANA 时区实时卡片 + 夏令时感知的时差换算，纯前端
    path: '/utility/world-clock',
    name: 'utility-world-clock',
    component: () => import('@/views/utility/WorldClockView.vue'),
    meta: { titleKey: 'utilityWorldClock', icon: 'Clock' },
  },
  {
    // 番茄计时器：纯前端计时（时间戳防漂移）+ WebAudio 提示音 + 标题栏倒计时，无需宿主
    path: '/utility/pomodoro',
    name: 'utility-pomodoro',
    component: () => import('@/views/utility/PomodoroView.vue'),
    meta: { titleKey: 'utilityPomodoro', icon: 'Timer' },
  },
  {
    // 日历信息：lunar-typescript 月历 + 农历/干支/节气/宜忌/调休详情，纯前端
    path: '/utility/calendar',
    name: 'utility-calendar',
    component: () => import('@/views/utility/CalendarView.vue'),
    meta: { titleKey: 'utilityCalendar', icon: 'Calendar' },
  },
  {
    // 快捷键速查：纯前端静态数据（Windows/编辑/VS Code/浏览器/终端/Office），单击复制
    path: '/utility/shortcuts',
    name: 'utility-shortcuts',
    component: () => import('@/views/utility/ShortcutView.vue'),
    meta: { titleKey: 'utilityShortcuts', icon: 'Operation' },
  },
  {
    // Git 命令速查：纯前端静态数据，按场景分组 + 跨组搜索，危险命令标红
    path: '/utility/git-cheat',
    name: 'utility-git-cheat',
    component: () => import('@/views/utility/GitCheatView.vue'),
    meta: { titleKey: 'utilityGitCheat', icon: 'Files' },
  },
  {
    // Linux 命令速查：九组常用命令，跨组搜索 + 危险命令标红 + 单击复制
    path: '/utility/linux-cheat',
    name: 'utility-linux-cheat',
    component: () => import('@/views/utility/LinuxCheatView.vue'),
    meta: { titleKey: 'utilityLinuxCheat', icon: 'Monitor' },
  },
  {
    // 邮编查询：6 位码反查行政区 / 地区名正查邮编，内嵌地级市中心局码表，纯前端
    path: '/utility/postal-code',
    name: 'utility-postal-code',
    component: () => import('@/views/utility/PostalCodeView.vue'),
    meta: { titleKey: 'utilityPostalCode', icon: 'Location' },
  },
  {
    // 图片格式转换：等尺寸不缩放不加水印，批量 PNG/JPEG/WebP/BMP 互转，复用压缩页 Canvas 链路
    path: '/mediaing/image-convert',
    name: 'mediaing-image-convert',
    component: () => import('@/views/utility/ImageConvertView.vue'),
    meta: { titleKey: 'mediaingImageConvert', icon: 'Switch' },
  },
  {
    // 网站压力测试：宿主 HttpClient 并发池，QPS/延迟分位/错误率实时报告（仅自有服务）
    path: '/debugging/stress-test',
    name: 'debugging-stress-test',
    component: () => import('@/views/utility/StressTestView.vue'),
    meta: { titleKey: 'debuggingStressTest', icon: 'TrendCharts' },
  },
  {
    // 图片打码/局部遮挡：Canvas 框选 + 马赛克/模糊/纯色，纯前端
    path: '/mediaing/image-mask',
    name: 'mediaing-image-mask',
    component: () => import('@/views/mediaing/ImageMaskView.vue'),
    meta: { titleKey: 'mediaingImageMask', icon: 'PictureRounded' },
  },
  {
    // 九宫格切图：Canvas 四边切割线 + 3×3 网格预览，导出 zip 或宿主目录，纯前端
    path: '/mediaing/nine-slice',
    name: 'mediaing-nine-slice',
    component: () => import('@/views/mediaing/NineSliceView.vue'),
    meta: { titleKey: 'mediaingNineSlice', icon: 'Grid' },
  },
  {
    // EXIF 查看/隐私清除：自写 JPEG EXIF 解析（utils/exif.ts），清除=重写字节流删 APPn/COM，无损
    path: '/mediaing/exif',
    name: 'mediaing-exif',
    component: () => import('@/views/mediaing/ExifView.vue'),
    meta: { titleKey: 'mediaingExif', icon: 'Camera' },
  },
  {
    // 图片拼接（长图合成）：Canvas 纵向/横向/九宫格排版，预览 + 导出 PNG，纯前端
    path: '/mediaing/image-splice',
    name: 'mediaing-image-splice',
    component: () => import('@/views/mediaing/ImageSpliceView.vue'),
    meta: { titleKey: 'mediaingImageSplice', icon: 'Films' },
  },
  {
    // PDF 工具箱：pdf-lib 纯前端合并/拆分/删页/旋转/重排，全程本地不涉宿主
    path: '/dataformat/pdf-toolbox',
    name: 'dataformat-pdf-toolbox',
    component: () => import('@/views/dataformat/PdfToolboxView.vue'),
    meta: { titleKey: 'dataformatPdfToolbox', icon: 'Document' },
  },
  {
    // CSS 渐变生成器：线性/径向/圆锥色标编辑，实时预览 + CSS/Tailwind 输出，纯前端
    path: '/dataformat/css-gradient',
    name: 'dataformat-css-gradient',
    component: () => import('@/views/dataformat/CssGradientView.vue'),
    meta: { titleKey: 'dataformatCssGradient', icon: 'Brush' },
  },
  {
    // CSS 动画生成器：10 种预设动效 + 时长/曲线/重复参数，实时预览与 @keyframes 输出
    path: '/dataformat/css-anim',
    name: 'dataformat-css-anim',
    component: () => import('@/views/dataformat/CssAnimView.vue'),
    meta: { titleKey: 'dataformatCssAnim', icon: 'VideoPlay' },
  },
  {
    // Wake-on-LAN：宿主 UDP 广播魔术包（native.WakeOnLan），纯前端无法发原始 UDP
    path: '/debugging/wake-on-lan',
    name: 'debugging-wake-on-lan',
    component: () => import('@/views/debugging/WakeOnLanView.vue'),
    meta: { titleKey: 'debuggingWakeOnLan', icon: 'SwitchButton' },
  },
  {
    // Hosts 编辑器：读写在宿主 native.HostsRead/HostsWrite（非管理员经 cmd copy + runas 弹 UAC）
    path: '/debugging/hosts-editor',
    name: 'debugging-hosts-editor',
    component: () => import('@/views/debugging/HostsEditorView.vue'),
    meta: { titleKey: 'debuggingHostsEditor', icon: 'Notebook' },
  },
  {
    // HTTP Mock Server：宿主 TcpListener 手写 HTTP（HttpListener 需 urlacl 授权故不用），仅绑回环
    path: '/debugging/mock-server',
    name: 'debugging-mock-server',
    component: () => import('@/views/debugging/MockServerView.vue'),
    meta: { titleKey: 'debuggingMockServer', icon: 'Monitor' },
  },
  {
    // DNS over HTTPS JSON API（Cloudflare/Google），CORS 开放，纯前端
    path: '/debugging/dns-query',
    name: 'debugging-dns-query',
    component: () => import('@/views/debugging/DnsQueryView.vue'),
    meta: { titleKey: 'debuggingDnsQuery', icon: 'Connection' },
  },
  {
    // Whois 查询：宿主 TCP 43 直连（native.WhoisQuery，先问 IANA 拿权威服务器），结果结构化解析
    path: '/debugging/whois',
    name: 'debugging-whois',
    component: () => import('@/views/encoding/WhoisView.vue'),
    meta: { titleKey: 'debuggingWhois', icon: 'Search' },
  },
  {
    // IPv4/CIDR 子网计算，纯前端（utils/ipCalc.ts）
    path: '/debugging/ip-calc',
    name: 'debugging-ip-calc',
    component: () => import('@/views/debugging/IpCalcView.vue'),
    meta: { titleKey: 'debuggingIpCalc', icon: 'Connection' },
  },
  {
    // WebSocket 调试客户端：浏览器原生 WebSocket，无需宿主
    path: '/debugging/ws-debug',
    name: 'debugging-ws-debug',
    component: () => import('@/views/debugging/WsDebugView.vue'),
    meta: { titleKey: 'debuggingWsDebug', icon: 'Link' },
  },
  {
    path: '/debugging/serial',
    name: 'debugging-serial',
    component: () => import('@/views/debugging/SerialPortDebugView.vue'),
    meta: { titleKey: 'debuggingSerial', icon: 'Connection' },
  },
  {
    path: '/debugging/database-sync',
    name: 'debugging-database-sync',
    component: () => import('@/views/debugging/DatabaseSyncView.vue'),
    meta: { titleKey: 'debuggingDatabaseSync', icon: 'Coin' },
  },
  {
    path: '/debugging/port-manager',
    name: 'debugging-port-manager',
    component: () => import('@/views/debugging/PortManagerView.vue'),
    meta: { titleKey: 'debuggingPortManager', icon: 'Share' },
  },
  {
    path: '/debugging/port-proxy',
    name: 'debugging-port-proxy',
    component: () => import('@/views/debugging/PortProxyView.vue'),
    meta: { titleKey: 'debuggingPortProxy', icon: 'Connection' },
  },
  {
    // 建目录 / 装 pnpm / 配源 / 写机器级环境变量与系统 Path 全在宿主（Services/FrontEnvDev）；
    // 需管理员权限，页面在发起前弹确认（宿主不再弹 WPF 对话框）
    path: '/debugging/front-env',
    name: 'debugging-front-env',
    component: () => import('@/views/debugging/FrontEnvDevView.vue'),
    meta: { titleKey: 'debuggingFrontEnv', icon: 'SetUp' },
  },
  {
    path: '/management/soft-manage',
    name: 'management-soft-manage',
    component: () => import('@/views/management/SoftManageView.vue'),
    meta: { titleKey: 'managementSoftManage', icon: 'Box' },
  },
  {
    // Windows 服务 / 计划任务：服务走宿主 ServiceController（native.ServiceList/ServiceAction），任务走 schtasks CSV
    path: '/management/win-services',
    name: 'management-win-services',
    component: () => import('@/views/management/WinServicesView.vue'),
    meta: { titleKey: 'managementWinServices', icon: 'Setting' },
  },
  {
    path: '/management/file-search',
    name: 'management-file-search',
    component: () => import('@/views/management/FileSearchView.vue'),
    meta: { titleKey: 'managementFileSearch', icon: 'Search' },
  },
  {
    // 两棵目录树逐文件比对（遍历与 SHA-256 在宿主 native.DirCompare）
    path: '/management/directory-diff',
    name: 'management-directory-diff',
    component: () => import('@/views/management/DirectoryDiffView.vue'),
    meta: { titleKey: 'managementDirectoryDiff', icon: 'Files' },
  },
  {
    // 磁盘占用 treemap + 逐层下钻（递归统计算在宿主 native.DiskUsageScan）
    path: '/management/disk-usage',
    name: 'management-disk-usage',
    component: () => import('@/views/management/DiskUsageView.vue'),
    meta: { titleKey: 'managementDiskUsage', icon: 'PieChart' },
  },
  {
    // 重复文件扫描：三层过滤（大小→首尾块→SHA-256）在宿主 native.DuplicateScan，
    // 删除走回收站（native.DuplicateRecycle，SHFileOperation + FOF_ALLOWUNDO）
    path: '/management/duplicate-files',
    name: 'management-duplicate-files',
    component: () => import('@/views/management/DuplicateFilesView.vue'),
    meta: { titleKey: 'managementDuplicateFiles', icon: 'CopyDocument' },
  },
  {
    // 文件校验批量生成：宿主流式哈希（file.HashDirectory），选目录 → 清单表格 → CSV
    path: '/management/hash-list',
    name: 'management-hash-list',
    component: () => import('@/views/management/HashListView.vue'),
    meta: { titleKey: 'managementHashList', icon: 'Finished' },
  },
  {
    // 环境变量可视化：进程/用户/系统三层 + PATH 体检 + 同名命令冲突（宿主 native.EnvCollect）
    path: '/management/env-vars',
    name: 'management-env-vars',
    component: () => import('@/views/management/EnvVarsView.vue'),
    meta: { titleKey: 'managementEnvVars', icon: 'Operation' },
  },
  {
    path: '/management/bookmark',
    name: 'management-bookmark',
    component: () => import('@/views/management/BookmarkView.vue'),
    meta: { titleKey: 'managementBookmark', icon: 'Collection' },
  },
  {
    path: '/management/junk-cleaner',
    name: 'management-junk-cleaner',
    component: () => import('@/views/management/JunkCleanerView.vue'),
    meta: { titleKey: 'managementJunkCleaner', icon: 'Delete' },
  },
  {
    path: '/management/wins-optimizer',
    name: 'management-wins-optimizer',
    component: () => import('@/views/management/WinsOptimizerView.vue'),
    meta: { titleKey: 'managementWinsOptimizer', icon: 'MagicStick' },
  },
  {
    path: '/dataformat/sql',
    name: 'dataformat-sql',
    component: () => import('@/views/dataformat/SqlFormatView.vue'),
    meta: { titleKey: 'dataformatSql', icon: 'Files' },
  },
  {
    path: '/dataformat/css',
    name: 'dataformat-css',
    component: () => import('@/views/dataformat/CssFormatView.vue'),
    meta: { titleKey: 'dataformatCss', icon: 'Brush' },
  },
  {
    // JS / TS / JSON 格式化：Prettier standalone + babel/estree 插件，纯前端
    path: '/dataformat/js',
    name: 'dataformat-js',
    component: () => import('@/views/dataformat/JsFormatView.vue'),
    meta: { titleKey: 'dataformatJs', icon: 'Tickets' },
  },
  {
    // Markdown 编辑器（新增页）：Vditor 三种模式 + 完整工具栏，
    // 图片走 file 桥落本地目录，纯前端能力（不触系统边界）
    path: '/dataformat/markdown',
    name: 'dataformat-markdown',
    component: () => import('@/views/dataformat/MarkdownEditorView.vue'),
    meta: { titleKey: 'dataformatMarkdown', icon: 'Document' },
  },
  {
    // CSV/TSV/自定义分隔 → Markdown 表格，按显示宽度（CJK 算 2 列）对齐
    path: '/dataformat/md-table',
    name: 'dataformat-md-table',
    component: () => import('@/views/dataformat/MdTableView.vue'),
    meta: { titleKey: 'dataformatMdTable', icon: 'Grid' },
  },
  {
    // 屏幕捕获 / 选区覆盖层 / GIF LZW 编码全在宿主（Services/Gif），前端只做配置与成品预览
    path: '/mediaing/gif',
    name: 'mediaing-gif',
    component: () => import('@/views/mediaing/GifRecorderView.vue'),
    meta: { titleKey: 'mediaingGif', icon: 'VideoPlay' },
  },
  {
    // 图片压缩/格式转换/水印（Canvas 全本机，不上传），多张打包为 zip
    path: '/mediaing/image-compress',
    name: 'mediaing-image-compress',
    component: () => import('@/views/mediaing/ImageCompressView.vue'),
    meta: { titleKey: 'mediaingImageCompress', icon: 'PictureFilled' },
  },
  {
    // 播放引擎（NAudio）/队列/小窗口/桌面歌词全在宿主（Services/Music），页面只是视图之一
    path: '/mediaing/music',
    name: 'mediaing-music',
    component: () => import('@/views/mediaing/MusicView.vue'),
    meta: { titleKey: 'mediaingMusic', icon: 'Headset' },
  },
  {
    // 全屏覆盖层 / 冻结快照 / 按选区抓屏 / 剪贴板全在宿主（Services/ScreenCut）；
    // OCR（PaddleOCRSharp）整段裁掉（用户明确授权），故没有「OCR 识别」按钮
    path: '/mediaing/screencut',
    name: 'mediaing-screencut',
    component: () => import('@/views/mediaing/ScreenCutView.vue'),
    meta: { titleKey: 'mediaingScreencut', icon: 'Camera' },
  },
  {
    // 多屏选区覆盖层 / 录制引擎（ScreenRecorderLib → Media Foundation）全在宿主
    // （Services/Recorder）；前端只做 25 项配置 + 发起 + 收结果
    path: '/mediaing/recorder',
    name: 'mediaing-recorder',
    component: () => import('@/views/mediaing/RecorderView.vue'),
    meta: { titleKey: 'mediaingRecorder', icon: 'VideoCamera' },
  },
  {
    // JSON 按键路径深比较（对象按键、数组按索引），四色差异树
    path: '/dataformat/json-diff',
    name: 'dataformat-json-diff',
    component: () => import('@/views/utility/JsonDiffView.vue'),
    meta: { titleKey: 'dataformatJsonDiff', icon: 'DocumentCopy' },
  },
  {
    // 代码截图（CodeShot）：CodeMirror 预览 + html2canvas 导出 PNG（固定深色窗口卡）
    path: '/mediaing/code-shot',
    name: 'mediaing-code-shot',
    component: () => import('@/views/mediaing/CodeShotView.vue'),
    meta: { titleKey: 'mediaingCodeShot', icon: 'Camera' },
  },
  {
    // SSH/SFTP 客户端：宿主 SSH.NET 会话 + xterm.js 终端轮询
    path: '/debugging/ssh',
    name: 'debugging-ssh',
    component: () => import('@/views/debugging/SshView.vue'),
    meta: { titleKey: 'debuggingSsh', icon: 'Monitor' },
  },
  {
    // 数据库管理：连接串即用 + 表数据/结构/SQL 三标签 + 多格式导出（写操作有宿主闸门）
    path: '/debugging/db-browse',
    name: 'debugging-db-browse',
    component: () => import('@/views/debugging/DbBrowseView.vue'),
    meta: { titleKey: 'debuggingDbBrowse', icon: 'Coin' },
  },
  {
    // 全局字号设置已并入设置页「外观」卡片；保留旧路由做重定向
    path: '/management/font-scale',
    redirect: '/settings',
  },
  {
    // Base 家族编解码：Base32/58/62/85 手写实现，UTF-8 兜底（Base64 走独立页）
    path: '/encoding/base-family',
    name: 'encoding-base-family',
    component: () => import('@/views/encoding/BaseFamilyView.vue'),
    meta: { titleKey: 'encodingBaseFamily', icon: 'Postcard' },
  },
  {
    // 文本统计：Word 口径字数 / 句子段落 / 阅读时长 / 字符 Top（写作向，区别于字符串工具）
    path: '/string/text-stats',
    name: 'string-text-stats',
    component: () => import('@/views/string/TextStatsView.vue'),
    meta: { titleKey: 'stringTextStats', icon: 'TrendCharts' },
  },
  {
    // GraphQL 格式化：美化/压缩/结构校验/操作与变量提取（零依赖手写分词）
    path: '/dataformat/graphql',
    name: 'dataformat-graphql',
    component: () => import('@/views/dataformat/GraphqlFormatView.vue'),
    meta: { titleKey: 'dataformatGraphql', icon: 'Grid' },
  },
  {
    // CSS 变量管理：透视本应用当前主题全部 --el-*/--yd-* 变量，色块预览一键复制
    path: '/utility/css-vars',
    name: 'utility-css-vars',
    component: () => import('@/views/common/CssVarsView.vue'),
    meta: { titleKey: 'utilityCssVars', icon: 'Aim' },
  },
  {
    path: '/:pathMatch(.*)*',
    name: 'not-found',
    component: () => import('@/views/common/NotFoundView.vue'),
    meta: { titleKey: 'notFound' },
  },
]

export const router = createRouter({
  history: createWebHashHistory(),
  routes,
})

/**
 * 路由 chunk 加载中（供 App.vue 显示骨架屏）。
 * ---------------------------------------------------------------------------
 * 页面组件全部是 `() => import('@/views/Xxx.vue')` 懒加载，首次进入有 chunk
 * 下载空窗 —— 表现为「空白 → 内容突然出现」。App.vue 消费这个 ref 显示
 * 骨架屏，把这段空窗填上。
 *
 * 🔴 必须是**这一个** ref（从本模块导出），不要在别处再声明一份 ——
 *    两份不同步会导致骨架屏永远不消失或永不出现。
 */
export const routeLoading = ref(false)

/** 骨架屏最小展示时长：太短的切换会闪一下骨架屏，反而更晃。 */
const ROUTE_LOADING_MIN_MS = 120

/** 记录进入时刻，用于保证最短展示时长。 */
let routeLoadingStartedAt = 0

router.beforeEach(() => {
  routeLoading.value = true
  routeLoadingStartedAt = Date.now()
})

/**
 * 动态 import 失败整页刷新，让新的模块图重新建立。
 * ---------------------------------------------------------------------------
 * 这是 Vite 开发期最经典的坑：改了某个页面之后，旧的页面 chunk 已经被销毁，
 * 但浏览器还持有旧模块图 —— 点过去就报
 *   `Failed to fetch dynamically imported module: http://localhost:8868/src/views/X.vue`
 * 之后**所有**懒加载页面都跟着失败（模块图已坏），表现为"一个页面崩，全站打不开"。
 * 唯一可靠的恢复方式是整页刷新（宿主侧还会清缓存）。
 *
 * 用 sessionStorage 记一次标记：若刷新后立刻又失败（说明不是缓存问题而是真的
 * 代码错误），就不再刷新，避免陷入无限刷新循环。
 */
const CHUNK_RELOAD_KEY = 'yd-chunk-reloaded'

router.onError((error, to) => {
  const message = error instanceof Error ? error.message : String(error)
  const isChunkError =
    /Failed to fetch dynamically imported module|Importing a module script failed|error loading dynamically imported module/i.test(
      message,
    )

  if (!isChunkError) {
    return
  }

  if (sessionStorage.getItem(CHUNK_RELOAD_KEY) === '1') {
    // 已经刷过一次还是失败：不是缓存问题，交给上层 errorHandler 显示兜底页
    sessionStorage.removeItem(CHUNK_RELOAD_KEY)
    console.error('[router] 模块加载反复失败，已停止自动刷新：', message, to.fullPath)
    return
  }

  sessionStorage.setItem(CHUNK_RELOAD_KEY, '1')
  console.warn('[router] 检测到模块加载失败，正在刷新以重建模块图：', message)
  window.location.reload()
})

// 🔴 模块加载失败时必须关掉骨架屏 —— 否则整页永远停在骨架状态
router.onError(() => {
  routeLoading.value = false
})

// 正常导航成功后清掉标记，下次再出问题仍可自动恢复
router.afterEach(() => {
  sessionStorage.removeItem(CHUNK_RELOAD_KEY)

  // 骨架屏最短展示时长：120ms 内的快速切换直接跳过，不闪骨架屏
  const elapsed = Date.now() - routeLoadingStartedAt
  const remain = Math.max(0, ROUTE_LOADING_MIN_MS - elapsed)
  window.setTimeout(() => {
    routeLoading.value = false
  }, remain)
})

/**
 * 可由路由表生成的菜单项 —— 阶段 3 的预留扩展点。
 *
 * 侧边导航的"唯一权威"是原生壳（见 README §4.2），故阶段 0 前端不消费此常量；
 * 等阶段 3 改为"前端路由表驱动原生导航"后，宿主启动时通过桥接拉取本表即可，
 * 避免原生 `NavItems` 与前端路由两处维护。保留至此以免丢扩展点。
 */
export const menuRoutes = routes.filter((r) => r.meta?.titleKey && r.name !== 'not-found')

export default router
