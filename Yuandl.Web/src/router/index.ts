import { nextTick } from 'vue'
import { createRouter, createWebHashHistory } from 'vue-router'
import type { RouteRecordRaw } from 'vue-router'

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
    component: () => import('@/views/time/CronParserView.vue'),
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
    // Unicode 编码转换：任意两种口径（转义 / 实体 / URL / 字节）双向互转
    path: '/encoding/unicode-convert',
    name: 'encoding-unicode-convert',
    component: () => import('@/views/encoding/UnicodeConvertView.vue'),
    meta: { titleKey: 'encodingUnicodeConvert', icon: 'Switch' },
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
    // 本地开发证书颁发中心：自签根 CA + 签发多域名服务器证书 + 装信任 + 导出
    path: '/encoding/dev-cert',
    name: 'encoding-dev-cert',
    component: () => import('@/views/encoding/DevCertCenterView.vue'),
    meta: { titleKey: 'encodingDevCert', icon: 'Postcard' },
  },
  {
    // RSA / ECDSA 签名验证：密钥对/签名/验签全在宿主（native.Signature*），自动试常见填充
    path: '/encoding/signature',
    name: 'encoding-signature',
    component: () => import('@/views/encoding/SignatureView.vue'),
    meta: { titleKey: 'encodingSignature', icon: 'Key' },
  },
  {
    // 生成/识别全前端（bwip-js + zxing-wasm，见 api/web/barcode.ts）；历史行关联宿主图片仓库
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
    // HTML 格式化（B3 #7）：自写 tokenizer，美化/压缩/校验
    path: '/dataformat/html',
    name: 'dataformat-html',
    component: () => import('@/views/dataformat/HtmlFormatView.vue'),
    meta: { titleKey: 'dataformatHtml', icon: 'Tickets' },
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
    component: () => import('@/views/network/HttpHeadersView.vue'),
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
    component: () => import('@/views/files/PermissionCalcView.vue'),
    meta: { titleKey: 'utilityPermissionCalc', icon: 'Key' },
  },
  {
    // 连接串解析器：URL 式 / 键值式两类格式，密码打码 + 反向拼装
    path: '/utility/conn-string',
    name: 'utility-conn-string',
    component: () => import('@/views/database/ConnStringView.vue'),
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
    // Tailwind ↔ CSS 双向互转：类名 ↔ 声明块，支持任意值与变体前缀（utils/tailwindMap.ts）
    path: '/converters/tailwind',
    name: 'converters-tailwind',
    component: () => import('@/views/converters/TailwindView.vue'),
    meta: { titleKey: 'convertersTailwind', icon: 'Switch' },
  },
  {
    // CSS 单位换算：px / rem / em / vw / vh / % / pt 整表互转，基准可调（utils/cssUnits.ts）
    path: '/converters/css-units',
    name: 'converters-css-units',
    component: () => import('@/views/converters/CssUnitsView.vue'),
    meta: { titleKey: 'convertersCssUnits', icon: 'Switch' },
  },
  {
    // Word / PDF / 图片互转：PDF 与图片方向纯前端（pdf.js / pdf-lib / docx），Word 方向走宿主 LibreOffice
    path: '/converters/doc-convert',
    name: 'converters-doc-convert',
    component: () => import('@/views/converters/DocConvertView.vue'),
    meta: { titleKey: 'convertersDocConvert', icon: 'DocumentCopy' },
  },
  {
    // 两 Tab：JSON 转代码（7 种语言）/ SQL 转实体（四种方言 CREATE TABLE → 五种语言）
    path: '/converters/json-to-code',
    name: 'converters-json-to-code',
    component: () => import('@/views/dataformat/JsonToCodeView.vue'),
    meta: { titleKey: 'convertersJsonToCode', icon: 'Cpu' },
  },
  {
    path: '/converters/json-yaml',
    name: 'converters-json-yaml',
    component: () => import('@/views/dataformat/JsonYamlView.vue'),
    meta: { titleKey: 'convertersJsonYaml', icon: 'SwitchFilled' },
  },
  {
    // 以样例数据反推 JSON Schema（draft-07 子集），并对数据做校验
    path: '/converters/json-schema',
    name: 'converters-json-schema',
    component: () => import('@/views/dataformat/JsonSchemaView.vue'),
    meta: { titleKey: 'convertersJsonSchema', icon: 'Files' },
  },
  {
    // 保注释式规整（原地压缩缩进）+ 错误定位到行列
    path: '/converters/yaml-format',
    name: 'converters-yaml-format',
    component: () => import('@/views/dataformat/YamlFormatView.vue'),
    meta: { titleKey: 'convertersYamlFormat', icon: 'Document' },
  },
  {
    // Excel ↔ JSON / CSV：多工作表 + 表头行 + 类型推断，xlsx 动态 import，导出走 file 域
    path: '/converters/excel',
    name: 'converters-excel',
    component: () => import('@/views/converters/ExcelView.vue'),
    meta: { titleKey: 'convertersExcel', icon: 'Grid' },
  },
  {
    // XML ↔ JSON（fast-xml-parser）：属性前缀 / 文本键 / 类型保持 / 标签名净化
    path: '/converters/xml-json',
    name: 'converters-xml-json',
    component: () => import('@/views/dataformat/XmlJsonView.vue'),
    meta: { titleKey: 'convertersXmlJson', icon: 'Tickets' },
  },
  {
    // CSV ↔ JSON（手写 RFC 4180 状态机，支持引号内分隔符/换行、CRLF、类型推断）
    path: '/converters/csv-json',
    name: 'converters-csv-json',
    component: () => import('@/views/dataformat/CsvJsonView.vue'),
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
    component: () => import('@/views/media/FFConverterView.vue'),
    meta: { titleKey: 'convertersFfmpeg', icon: 'Film' },
  },
  {
    path: '/utility/uuid',
    name: 'utility-uuid',
    component: () => import('@/views/encoding/UuidGeneratorView.vue'),
    meta: { titleKey: 'utilityUuid', icon: 'Tickets' },
  },
  {
    path: '/utility/password',
    name: 'utility-password',
    component: () => import('@/views/encoding/PasswordGeneratorView.vue'),
    meta: { titleKey: 'utilityPassword', icon: 'Lock' },
  },
  {
    // 加解密工具箱：WebCrypto（AES-GCM/CBC + PBKDF2、RSA-OAEP、SHA），纯前端不出网
    path: '/utility/crypto-toolbox',
    name: 'utility-crypto-toolbox',
    component: () => import('@/views/encoding/CryptoToolboxView.vue'),
    meta: { titleKey: 'utilityCryptoToolbox', icon: 'Lock' },
  },
  {
    path: '/utility/hash',
    name: 'utility-hash',
    component: () => import('@/views/encoding/HashGeneratorView.vue'),
    meta: { titleKey: 'utilityHash', icon: 'Document' },
  },
  {
    // 图片 ↔ Base64 双向：拖入/粘贴/读剪贴板取图，输出 data URL / 裸 Base64 / CSS
    path: '/utility/base64-image',
    name: 'utility-base64-image',
    component: () => import('@/views/converters/Base64ImageView.vue'),
    meta: { titleKey: 'utilityBase64Image', icon: 'Picture' },
  },
  {
    // 文本行处理：排序 / 去重 / 统计 / 词频 / 正则分组
    path: '/utility/text-sort',
    name: 'utility-text-sort',
    component: () => import('@/views/string/TextSortView.vue'),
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
    component: () => import('@/views/time/TimestampToolView.vue'),
    meta: { titleKey: 'utilityTimestamp', icon: 'Clock' },
  },
  {
    // 区间 / 工作日 / 推算 / 年龄，纯函数在 utils/dateRange.ts
    path: '/utility/date-calc',
    name: 'utility-date-calc',
    component: () => import('@/views/time/DateCalcView.vue'),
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
    component: () => import('@/views/network/PingView.vue'),
    meta: { titleKey: 'debuggingPing', icon: 'Connection' },
  },
  {
    // TCP Connect 端口探测，扫描逻辑在宿主（原生 Socket，浏览器 fetch 探不到非 HTTP 端口）
    path: '/debugging/port-scan',
    name: 'debugging-port-scan',
    component: () => import('@/views/network/PortScanView.vue'),
    meta: { titleKey: 'debuggingPortScan', icon: 'Connection' },
  },
  {
    // HTTP 报文解析：请求/响应双向，头部表格 + body 高亮 + 转 cURL
    path: '/debugging/http-message',
    name: 'debugging-http-message',
    component: () => import('@/views/network/HttpMessageView.vue'),
    meta: { titleKey: 'debuggingHttpMessage', icon: 'Promotion' },
  },
  {
    // Postman / Bruno 级 API 客户端（多协议 + 变量 + 代码生成 + 历史）。
    // 数据落远程库 `RequestGroup_info` / `Request_info`。
    path: '/debugging/api-client',
    name: 'debugging-api-client',
    component: () => import('@/views/network/ApiClientView.vue'),
    meta: { titleKey: 'debuggingApiClient', icon: 'Promotion' },
  },
  {
    // cURL ↔ 多语言代码互转：复用 #64 的 curlParser 解析，再按请求模型生成 7 种语言调用代码（纯前端）
    path: '/debugging/curl-convert',
    name: 'debugging-curl-convert',
    component: () => import('@/views/network/CurlConvertView.vue'),
    meta: { titleKey: 'debuggingCurlConvert', icon: 'Switch' },
  },
  {
    path: '/management/system-tool',
    name: 'management-system-tool',
    component: () => import('@/views/system/SystemToolView.vue'),
    meta: { titleKey: 'managementSystemTool', icon: 'Setting' },
  },
  {
    // AI 助手页
    // 数据落远程库 `ChatSession_Info` / `ChatMessage_Info`。
    path: '/management/chat',
    name: 'management-chat',
    component: () => import('@/views/utility/ChatView.vue'),
    meta: { titleKey: 'managementChat', icon: 'ChatDotRound' },
  },
  {
    path: '/management/win-startup',
    name: 'management-win-startup',
    component: () => import('@/views/system/WinStartupView.vue'),
    meta: { titleKey: 'managementWinStartup', icon: 'CaretTop' },
  },
  {
    // Windows 事件日志查看器：过滤+分页在宿主（native.EventLogQuery），Security 需提权
    path: '/management/event-log',
    name: 'management-event-log',
    component: () => import('@/views/system/EventLogView.vue'),
    meta: { titleKey: 'managementEventLog', icon: 'Document' },
  },
  {
    // 计划任务管理：枚举走 Task Scheduler COM（宿主已有），动作 schtasks.exe 子进程
    path: '/management/task-scheduler',
    name: 'management-task-scheduler',
    component: () => import('@/views/system/TaskSchedulerView.vue'),
    meta: { titleKey: 'managementTaskScheduler', icon: 'Timer' },
  },
  {
    path: '/management/registry-scan',
    name: 'management-registry-scan',
    component: () => import('@/views/system/RegistryScanView.vue'),
    meta: { titleKey: 'managementRegistryScan', icon: 'Search' },
  },
  {
    path: '/management/process',
    name: 'management-process',
    component: () => import('@/views/system/ProcessView.vue'),
    meta: { titleKey: 'managementProcess', icon: 'Cpu' },
  },
  {
    // 录制/回放全在宿主（全局低层钩子 + SendInput），前端只管脚本的增删改查。
    path: '/management/mouse-key',
    name: 'management-mouse-key',
    component: () => import('@/views/system/MouseKeyView.vue'),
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
    component: () => import('@/views/network/RemoteDesktopView.vue'),
    meta: { titleKey: 'managementRemoteDesktop', icon: 'Monitor' },
  },
  {
    path: '/debugging/color',
    name: 'debugging-color',
    component: () => import('@/views/utility/ColorView.vue'),
    meta: { titleKey: 'debuggingColor', icon: 'Brush' },
  },
  {
    path: '/debugging/color-picker',
    name: 'debugging-color-picker',
    component: () => import('@/views/utility/ColorPickerView.vue'),
    meta: { titleKey: 'debuggingColorPicker', icon: 'Eyedropper' },
  },
  {
    // WCAG 配色检查：对比度计算 + AA/AAA 判定 + 色觉模拟 + 达标建议色，纯前端
    path: '/debugging/a11y-color',
    name: 'debugging-a11y-color',
    component: () => import('@/views/utility/A11yColorView.vue'),
    meta: { titleKey: 'debuggingA11yColor', icon: 'View' },
  },
  {
    path: '/debugging/socket',
    name: 'debugging-socket',
    component: () => import('@/views/network/SocketDebugView.vue'),
    meta: { titleKey: 'debuggingSocket', icon: 'PhoneFilled' },
  },
  {
    path: '/debugging/mqtt',
    name: 'debugging-mqtt',
    component: () => import('@/views/network/MqttDebugView.vue'),
    meta: { titleKey: 'debuggingMqtt', icon: 'Link' },
  },
  {
    // SVG 工具三合一：查看/属性编辑/简单绘制，代码净化防注入，纯前端
    path: '/mediaing/svg-tool',
    name: 'mediaing-svg-tool',
    component: () => import('@/views/media/SvgToolView.vue'),
    meta: { titleKey: 'mediaingSvgTool', icon: 'Picture' },
  },
  {
    // SVG 优化压缩：svgo 浏览器构建动态加载，前后字节数与体积占比，纯前端
    path: '/mediaing/svg-optimize',
    name: 'mediaing-svg-optimize',
    component: () => import('@/views/media/SvgOptimizeView.vue'),
    meta: { titleKey: 'mediaingSvgOptimize', icon: 'Picture' },
  },
  {
    // SVG 精灵图：批量导入 → 去重合并 symbol → HTML 片段 / Vue 组件（utils/svgSprite.ts）
    path: '/mediaing/svg-sprite',
    name: 'mediaing-svg-sprite',
    component: () => import('@/views/media/SvgSpriteView.vue'),
    meta: { titleKey: 'mediaingSvgSprite', icon: 'Picture' },
  },
  {
    // 证件照制作：Canvas 裁切对齐 + 简易换底 + 规格导出与六寸排版，纯前端
    path: '/mediaing/id-photo',
    name: 'mediaing-id-photo',
    component: () => import('@/views/media/IdPhotoView.vue'),
    meta: { titleKey: 'mediaingIdPhoto', icon: 'Avatar' },
  },
  {
    // IP 归属地查询：ipapi.co 免费无密钥 CORS，纯前端
    path: '/debugging/ip-lookup',
    name: 'debugging-ip-lookup',
    component: () => import('@/views/network/IpLookupView.vue'),
    meta: { titleKey: 'debuggingIpLookup', icon: 'Connection' },
  },
  {
    // 世界时钟：IANA 时区实时卡片 + 夏令时感知的时差换算，纯前端
    path: '/utility/world-clock',
    name: 'utility-world-clock',
    component: () => import('@/views/time/WorldClockView.vue'),
    meta: { titleKey: 'utilityWorldClock', icon: 'Clock' },
  },
  {
    // 番茄计时器：纯前端计时（时间戳防漂移）+ WebAudio 提示音 + 标题栏倒计时，无需宿主
    path: '/utility/pomodoro',
    name: 'utility-pomodoro',
    component: () => import('@/views/time/PomodoroView.vue'),
    meta: { titleKey: 'utilityPomodoro', icon: 'Timer' },
  },
  {
    // 日历信息：lunar-typescript 月历 + 农历/干支/节气/宜忌/调休详情，纯前端
    path: '/utility/calendar',
    name: 'utility-calendar',
    component: () => import('@/views/time/CalendarView.vue'),
    meta: { titleKey: 'utilityCalendar', icon: 'Calendar' },
  },
  {
    // 快捷键速查：纯前端静态数据（Windows/编辑/VS Code/浏览器/终端/Office），单击复制
    path: '/utility/shortcuts',
    name: 'utility-shortcuts',
    component: () => import('@/views/system/ShortcutView.vue'),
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
    // 天气查询：Open-Meteo 免 Key 接口，实况 + 逐小时 + 7 天 + 空气质量，纯前端直连
    path: '/utility/weather',
    name: 'utility-weather',
    component: () => import('@/views/utility/WeatherView.vue'),
    meta: { titleKey: 'utilityWeather', icon: 'Sunny' },
  },
  {
    // 图片格式转换：等尺寸不缩放不加水印，批量 PNG/JPEG/WebP/BMP 互转，复用压缩页 Canvas 链路
    path: '/mediaing/image-convert',
    name: 'mediaing-image-convert',
    component: () => import('@/views/converters/ImageConvertView.vue'),
    meta: { titleKey: 'mediaingImageConvert', icon: 'Switch' },
  },
  {
    // 网站压力测试：宿主 HttpClient 并发池，QPS/延迟分位/错误率实时报告（仅自有服务）
    path: '/debugging/stress-test',
    name: 'debugging-stress-test',
    component: () => import('@/views/network/StressTestView.vue'),
    meta: { titleKey: 'debuggingStressTest', icon: 'TrendCharts' },
  },
  {
    // 图片打码/局部遮挡：Canvas 框选 + 马赛克/模糊/纯色，纯前端
    path: '/mediaing/image-mask',
    name: 'mediaing-image-mask',
    component: () => import('@/views/media/ImageMaskView.vue'),
    meta: { titleKey: 'mediaingImageMask', icon: 'PictureRounded' },
  },
  {
    // 九宫格切图：Canvas 四边切割线 + 3×3 网格预览，导出 zip 或宿主目录，纯前端
    path: '/mediaing/nine-slice',
    name: 'mediaing-nine-slice',
    component: () => import('@/views/media/NineSliceView.vue'),
    meta: { titleKey: 'mediaingNineSlice', icon: 'Grid' },
  },
  {
    // EXIF 查看/隐私清除：自写 JPEG EXIF 解析（utils/exif.ts），清除=重写字节流删 APPn/COM，无损
    path: '/mediaing/exif',
    name: 'mediaing-exif',
    component: () => import('@/views/media/ExifView.vue'),
    meta: { titleKey: 'mediaingExif', icon: 'Camera' },
  },
  {
    // 图片拼接（长图合成）：Canvas 纵向/横向/九宫格排版，预览 + 导出 PNG，纯前端
    path: '/mediaing/image-splice',
    name: 'mediaing-image-splice',
    component: () => import('@/views/media/ImageSpliceView.vue'),
    meta: { titleKey: 'mediaingImageSplice', icon: 'Films' },
  },
  {
    // 响应式图片 srcset：多档宽度 Canvas 缩放 → srcset / <picture> 片段（纯前端）
    path: '/mediaing/srcset',
    name: 'mediaing-srcset',
    component: () => import('@/views/media/SrcsetView.vue'),
    meta: { titleKey: 'mediaingSrcset', icon: 'Picture' },
  },
  {
    // favicon / PWA 图标：多尺寸 PNG + 多尺寸 ICO + manifest/HTML 片段（utils/ico.ts 打包，纯前端）
    path: '/mediaing/favicon',
    name: 'mediaing-favicon',
    component: () => import('@/views/media/FaviconView.vue'),
    meta: { titleKey: 'mediaingFavicon', icon: 'Picture' },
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
    // 贝塞尔缓动编辑器：拖控制点调 cubic-bezier，实时预览并输出 CSS / Tailwind / animation 片段
    path: '/dataformat/easing',
    name: 'dataformat-easing',
    component: () => import('@/views/dataformat/EasingView.vue'),
    meta: { titleKey: 'dataformatEasing', icon: 'TrendCharts' },
  },
  {
    // Markdown 目录生成器：识别 ATX 标题（跳过围栏代码块），按 GitHub slug 规则生成锚点
    path: '/dataformat/md-toc',
    name: 'dataformat-md-toc',
    component: () => import('@/views/dataformat/MdTocView.vue'),
    meta: { titleKey: 'dataformatMdToc', icon: 'List' },
  },
  {
    // CSS Grid / Flexbox 可视化生成器：调容器与子项 → 实时预览 → 输出 CSS
    path: '/dataformat/css-layout',
    name: 'dataformat-css-layout',
    component: () => import('@/views/dataformat/CssLayoutView.vue'),
    meta: { titleKey: 'dataformatCssLayout', icon: 'Grid' },
  },
  {
    // 阴影 / 边框生成器：多层 box-shadow + 八值圆角 + outline，预览与复制同源
    path: '/dataformat/box-shadow',
    name: 'dataformat-box-shadow',
    component: () => import('@/views/dataformat/BoxShadowView.vue'),
    meta: { titleKey: 'dataformatBoxShadow', icon: 'Grid' },
  },
  {
    // clip-path 形状裁剪：拖顶点编辑多边形 + 圆形/椭圆/内缩/path，输出 CSS、Tailwind、SVG
    path: '/dataformat/clip-path',
    name: 'dataformat-clip-path',
    component: () => import('@/views/dataformat/CssClipPathView.vue'),
    meta: { titleKey: 'dataformatClipPath', icon: 'Crop' },
  },
  {
    // 毛玻璃效果生成器：backdrop-filter 磨砂玻璃卡片，预览与复制同源
    path: '/dataformat/glass',
    name: 'dataformat-glass',
    component: () => import('@/views/dataformat/CssGlassView.vue'),
    meta: { titleKey: 'dataformatGlass', icon: 'MagicStick' },
  },
  {
    // 文字阴影生成器：多层 text-shadow + 预设，与阴影生成器同构
    path: '/dataformat/text-shadow',
    name: 'dataformat-text-shadow',
    component: () => import('@/views/dataformat/TextShadowView.vue'),
    meta: { titleKey: 'dataformatTextShadow', icon: 'EditPen' },
  },
  {
    // 调色板生成器：主色派生明度色阶与和谐配色，输出 CSS 变量 / SCSS / Tailwind / JSON
    path: '/dataformat/palette',
    name: 'dataformat-palette',
    component: () => import('@/views/dataformat/PaletteView.vue'),
    meta: { titleKey: 'dataformatPalette', icon: 'Brush' },
  },
  {
    // CSS 按钮生成器：外观 + hover/active 效果可视化调参，预览是真按钮
    path: '/dataformat/css-button',
    name: 'dataformat-css-button',
    component: () => import('@/views/dataformat/CssButtonView.vue'),
    meta: { titleKey: 'dataformatCssButton', icon: 'Pointer' },
  },
  {
    // HTML → Markdown：turndown + GFM 动态 import，可交接给 Markdown 编辑器
    path: '/dataformat/html-to-md',
    name: 'dataformat-html-to-md',
    component: () => import('@/views/dataformat/HtmlToMdView.vue'),
    meta: { titleKey: 'dataformatHtmlToMd', icon: 'Document' },
  },
  {
    // TOML / INI 互转：smol-toml + ini 动态 import，统一中间对象三向转换
    path: '/dataformat/toml',
    name: 'dataformat-toml',
    component: () => import('@/views/dataformat/TomlView.vue'),
    meta: { titleKey: 'dataformatToml', icon: 'Document' },
  },
  {
    // 媒体查询断点生成器：内置三套方案 + 自定义断点表，出移动优先/桌面优先/区间三种写法
    path: '/dataformat/media-query',
    name: 'dataformat-media-query',
    component: () => import('@/views/dataformat/MediaQueryView.vue'),
    meta: { titleKey: 'dataformatMediaQuery', icon: 'Monitor' },
  },
  {
    // Wake-on-LAN：宿主 UDP 广播魔术包（native.WakeOnLan），纯前端无法发原始 UDP
    path: '/debugging/wake-on-lan',
    name: 'debugging-wake-on-lan',
    component: () => import('@/views/network/WakeOnLanView.vue'),
    meta: { titleKey: 'debuggingWakeOnLan', icon: 'SwitchButton' },
  },
  {
    // Hosts 编辑器：读写在宿主 native.HostsRead/HostsWrite（非管理员经 cmd copy + runas 弹 UAC）
    path: '/debugging/hosts-editor',
    name: 'debugging-hosts-editor',
    component: () => import('@/views/network/HostsEditorView.vue'),
    meta: { titleKey: 'debuggingHostsEditor', icon: 'Notebook' },
  },
  {
    // HTTP Mock Server：宿主 TcpListener 手写 HTTP（HttpListener 需 urlacl 授权故不用），仅绑回环
    path: '/debugging/mock-server',
    name: 'debugging-mock-server',
    component: () => import('@/views/network/MockServerView.vue'),
    meta: { titleKey: 'debuggingMockServer', icon: 'Monitor' },
  },
  {
    // DNS over HTTPS JSON API（Cloudflare/Google），CORS 开放，纯前端
    path: '/debugging/dns-query',
    name: 'debugging-dns-query',
    component: () => import('@/views/network/DnsQueryView.vue'),
    meta: { titleKey: 'debuggingDnsQuery', icon: 'Connection' },
  },
  {
    // Whois 查询：宿主 TCP 43 直连（native.WhoisQuery，先问 IANA 拿权威服务器），结果结构化解析
    path: '/debugging/whois',
    name: 'debugging-whois',
    component: () => import('@/views/network/WhoisView.vue'),
    meta: { titleKey: 'debuggingWhois', icon: 'Search' },
  },
  {
    // IPv4/CIDR 子网计算，纯前端（utils/ipCalc.ts）
    path: '/debugging/ip-calc',
    name: 'debugging-ip-calc',
    component: () => import('@/views/network/IpCalcView.vue'),
    meta: { titleKey: 'debuggingIpCalc', icon: 'Connection' },
  },
  {
    // WebSocket 调试客户端：浏览器原生 WebSocket，无需宿主
    path: '/debugging/ws-debug',
    name: 'debugging-ws-debug',
    component: () => import('@/views/network/WsDebugView.vue'),
    meta: { titleKey: 'debuggingWsDebug', icon: 'Link' },
  },
  {
    path: '/debugging/serial',
    name: 'debugging-serial',
    component: () => import('@/views/network/SerialPortDebugView.vue'),
    meta: { titleKey: 'debuggingSerial', icon: 'Connection' },
  },
  {
    path: '/debugging/database-sync',
    name: 'debugging-database-sync',
    component: () => import('@/views/database/DatabaseSyncView.vue'),
    meta: { titleKey: 'debuggingDatabaseSync', icon: 'Coin' },
  },
  {
    path: '/debugging/port-manager',
    name: 'debugging-port-manager',
    component: () => import('@/views/network/PortManagerView.vue'),
    meta: { titleKey: 'debuggingPortManager', icon: 'Share' },
  },
  {
    path: '/debugging/port-proxy',
    name: 'debugging-port-proxy',
    component: () => import('@/views/network/PortProxyView.vue'),
    meta: { titleKey: 'debuggingPortProxy', icon: 'Connection' },
  },
  {
    // 建目录 / 装 pnpm / 配源 / 写机器级环境变量与系统 Path 全在宿主（Services/FrontEnvDev）；
    // 需管理员权限，页面在发起前弹确认（宿主不再弹 WPF 对话框）
    path: '/debugging/front-env',
    name: 'debugging-front-env',
    component: () => import('@/views/network/FrontEnvDevView.vue'),
    meta: { titleKey: 'debuggingFrontEnv', icon: 'SetUp' },
  },
  {
    path: '/management/soft-manage',
    name: 'management-soft-manage',
    component: () => import('@/views/system/SoftManageView.vue'),
    meta: { titleKey: 'managementSoftManage', icon: 'Box' },
  },
  {
    // Windows 服务 / 计划任务：服务走宿主 ServiceController（native.ServiceList/ServiceAction），任务走 schtasks CSV
    path: '/management/win-services',
    name: 'management-win-services',
    component: () => import('@/views/system/WinServicesView.vue'),
    meta: { titleKey: 'managementWinServices', icon: 'Setting' },
  },
  {
    path: '/management/file-search',
    name: 'management-file-search',
    component: () => import('@/views/files/FileSearchView.vue'),
    meta: { titleKey: 'managementFileSearch', icon: 'Search' },
  },
  {
    // 文件批量重命名：规则链 + 干跑预览 + 两阶段执行 + 撤销（宿主 native.BatchRename*）
    path: '/management/batch-rename',
    name: 'management-batch-rename',
    component: () => import('@/views/files/BatchRenameView.vue'),
    meta: { titleKey: 'managementBatchRename', icon: 'EditPen' },
  },
  {
    // 十六进制查看器：宿主 1MB 分块 + 前端虚拟滚动，支持 ?? 通配搜索与双文件字节对比
    path: '/management/hex-viewer',
    name: 'management-hex-viewer',
    component: () => import('@/views/files/HexViewerView.vue'),
    meta: { titleKey: 'managementHexViewer', icon: 'Grid' },
  },
  {
    // Bundle 体积分析：宿主扫平铺清单（native.BundleStatsScan），聚合/树图在前端；也吃 stats.json
    path: '/management/bundle-analyzer',
    name: 'management-bundle-analyzer',
    component: () => import('@/views/files/BundleAnalyzerView.vue'),
    meta: { titleKey: 'managementBundleAnalyzer', icon: 'DataAnalysis' },
  },
  {
    // 依赖许可证清单：node_modules / packages.lock.json 自动识别（native.LicenseListScan）
    path: '/management/licenses',
    name: 'management-licenses',
    component: () => import('@/views/files/LicenseListView.vue'),
    meta: { titleKey: 'managementLicenses', icon: 'Document' },
  },
  {
    // 文件占用解锁：Restart Manager 定位占用进程（native.FileLockFind/Kill）
    path: '/management/file-lock',
    name: 'management-file-lock',
    component: () => import('@/views/files/FileLockView.vue'),
    meta: { titleKey: 'managementFileLock', icon: 'Lock' },
  },
  {
    // 两棵目录树逐文件比对（遍历与 SHA-256 在宿主 native.DirCompare）
    path: '/management/directory-diff',
    name: 'management-directory-diff',
    component: () => import('@/views/files/DirectoryDiffView.vue'),
    meta: { titleKey: 'managementDirectoryDiff', icon: 'Files' },
  },
  {
    // 磁盘占用 treemap + 逐层下钻（递归统计算在宿主 native.DiskUsageScan）
    path: '/management/disk-usage',
    name: 'management-disk-usage',
    component: () => import('@/views/files/DiskUsageView.vue'),
    meta: { titleKey: 'managementDiskUsage', icon: 'PieChart' },
  },
  {
    // 重复文件扫描：三层过滤（大小→首尾块→SHA-256）在宿主 native.DuplicateScan，
    // 删除走回收站（native.DuplicateRecycle，SHFileOperation + FOF_ALLOWUNDO）
    path: '/management/duplicate-files',
    name: 'management-duplicate-files',
    component: () => import('@/views/files/DuplicateFilesView.vue'),
    meta: { titleKey: 'managementDuplicateFiles', icon: 'CopyDocument' },
  },
  {
    // 文件校验批量生成：宿主流式哈希（file.HashDirectory），选目录 → 清单表格 → CSV
    path: '/management/hash-list',
    name: 'management-hash-list',
    component: () => import('@/views/encoding/HashListView.vue'),
    meta: { titleKey: 'managementHashList', icon: 'Finished' },
  },
  {
    // 环境变量可视化：进程/用户/系统三层 + PATH 体检 + 同名命令冲突（宿主 native.EnvCollect）
    path: '/management/env-vars',
    name: 'management-env-vars',
    component: () => import('@/views/system/EnvVarsView.vue'),
    meta: { titleKey: 'managementEnvVars', icon: 'Operation' },
  },
  {
    path: '/management/bookmark',
    name: 'management-bookmark',
    component: () => import('@/views/utility/BookmarkView.vue'),
    meta: { titleKey: 'managementBookmark', icon: 'Collection' },
  },
  {
    path: '/management/junk-cleaner',
    name: 'management-junk-cleaner',
    component: () => import('@/views/files/JunkCleanerView.vue'),
    meta: { titleKey: 'managementJunkCleaner', icon: 'Delete' },
  },
  {
    path: '/management/wins-optimizer',
    name: 'management-wins-optimizer',
    component: () => import('@/views/system/WinsOptimizerView.vue'),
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
    component: () => import('@/views/media/GifRecorderView.vue'),
    meta: { titleKey: 'mediaingGif', icon: 'VideoPlay' },
  },
  {
    // 视频直链解析（#8 方案 C）：yt-dlp --dump-json 只解析直链展示，不下载
    path: '/mediaing/video-link',
    name: 'mediaing-video-link',
    component: () => import('@/views/media/VideoLinkView.vue'),
    meta: { titleKey: 'mediaingVideoLink', icon: 'VideoPlay' },
  },
  {
    // 视频文案提取（ffmpeg 抽音 + Whisper.net 进程内转写 + 模型下载落盘全在宿主 Services/VideoTranscript）
    path: '/mediaing/video-transcript',
    name: 'mediaing-video-transcript',
    component: () => import('@/views/media/VideoTranscriptView.vue'),
    meta: { titleKey: 'mediaingVideoTranscript', icon: 'VideoPlay' },
  },
  {
    // 图片压缩/格式转换/水印（Canvas 全本机，不上传），多张打包为 zip
    path: '/mediaing/image-compress',
    name: 'mediaing-image-compress',
    component: () => import('@/views/media/ImageCompressView.vue'),
    meta: { titleKey: 'mediaingImageCompress', icon: 'PictureFilled' },
  },
  {
    // 播放引擎（NAudio）/队列/桌面歌词全在宿主（Services/Music），页面只是视图之一
    path: '/mediaing/music',
    name: 'mediaing-music',
    component: () => import('@/views/media/MusicView.vue'),
    meta: { titleKey: 'mediaingMusic', icon: 'Headset' },
  },
  {
    // 全屏覆盖层 / 冻结快照 / 按选区抓屏 / 剪贴板全在宿主（Services/ScreenCut）；
    // OCR（PaddleOCRSharp）整段裁掉（用户明确授权），故没有「OCR 识别」按钮
    path: '/mediaing/screencut',
    name: 'mediaing-screencut',
    component: () => import('@/views/media/ScreenCutView.vue'),
    meta: { titleKey: 'mediaingScreencut', icon: 'Camera' },
  },
  {
    // 多屏选区覆盖层 / 录制引擎（ScreenRecorderLib → Media Foundation）全在宿主
    // （Services/Recorder）；前端只做 25 项配置 + 发起 + 收结果
    path: '/mediaing/recorder',
    name: 'mediaing-recorder',
    component: () => import('@/views/media/RecorderView.vue'),
    meta: { titleKey: 'mediaingRecorder', icon: 'VideoCamera' },
  },
  {
    // JSON 按键路径深比较（对象按键、数组按索引），四色差异树
    path: '/dataformat/json-diff',
    name: 'dataformat-json-diff',
    component: () => import('@/views/dataformat/JsonDiffView.vue'),
    meta: { titleKey: 'dataformatJsonDiff', icon: 'DocumentCopy' },
  },
  {
    // 代码截图（CodeShot）：CodeMirror 预览 + html2canvas 导出 PNG（固定深色窗口卡）
    path: '/mediaing/code-shot',
    name: 'mediaing-code-shot',
    component: () => import('@/views/media/CodeShotView.vue'),
    meta: { titleKey: 'mediaingCodeShot', icon: 'Camera' },
  },
  {
    // HTML 转视频：宿主起独立无头 Chrome，经 CDP 的 Page.startScreencast 逐帧收图，
    // 再用 ffmpeg 把 JPEG 序列编码成 mp4；编码帧率取「帧数 ÷ 实际秒数」的实测值，
    // 保证成片时长与页面真实播放时长一致（写死帧率会整体漂移）
    path: '/mediaing/html-video',
    name: 'mediaing-html-video',
    component: () => import('@/views/media/HtmlVideoView.vue'),
    meta: { titleKey: 'mediaingHtmlVideo', icon: 'VideoCamera' },
  },
  {
    // 字幕转语音：解析 SRT → Edge TTS 逐句合成 → 超长句 atempo 变速 →
    // 按起始时间拼接垫轨 → 编码成品音频；成品可在「HTML 转视频」里混入视频
    path: '/mediaing/subtitle-tts',
    name: 'mediaing-subtitle-tts',
    component: () => import('@/views/media/SubtitleTtsView.vue'),
    meta: { titleKey: 'mediaingSubtitleTts', icon: 'Headset' },
  },
  {
    // SSH/SFTP 客户端：宿主 SSH.NET 会话 + xterm.js 终端轮询
    path: '/debugging/ssh',
    name: 'debugging-ssh',
    component: () => import('@/views/network/SshView.vue'),
    meta: { titleKey: 'debuggingSsh', icon: 'Monitor' },
  },
  {
    // 数据库管理：连接串即用 + 表数据/结构/SQL 三标签 + 多格式导出（写操作有宿主闸门）
    path: '/debugging/db-browse',
    name: 'debugging-db-browse',
    component: () => import('@/views/database/DbBrowseView.vue'),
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
    // Git 命令构建器：按场景填参数拼命令，危险操作显式标红（纯前端）
    path: '/utility/git-command',
    name: 'utility-git-command',
    component: () => import('@/views/utility/GitCommandView.vue'),
    meta: { titleKey: 'utilityGitCommand', icon: 'Operation' },
  },
  {
    // Prettier / ESLint 配置生成器：按技术栈产出 .prettierrc / eslint.config.js / 安装命令（纯前端）
    path: '/utility/lint-config',
    name: 'utility-lint-config',
    component: () => import('@/views/utility/LintConfigView.vue'),
    meta: { titleKey: 'utilityLintConfig', icon: 'SetUp' },
  },
  {
    // Vite 项目一键搭建：向导参数 → 骨架文件 → 包管理器安装（宿主 ViteScaffoldService）
    path: '/utility/vite-scaffold',
    name: 'utility-vite-scaffold',
    component: () => import('@/views/utility/ViteScaffoldView.vue'),
    meta: { titleKey: 'utilityViteScaffold', icon: 'SetUp' },
  },
  {
    // Vite 配置生成器：勾选项 → vite.config.ts（utils/viteConfigTemplate.ts，纯前端）
    path: '/utility/vite-config',
    name: 'utility-vite-config',
    component: () => import('@/views/utility/ViteConfigView.vue'),
    meta: { titleKey: 'utilityViteConfig', icon: 'SetUp' },
  },
  {
    // 环境配置生成器：主配置 → .env.* / env.d.ts / define 片段（utils/envConfigTemplate.ts，纯前端）
    path: '/utility/env-config',
    name: 'utility-env-config',
    component: () => import('@/views/utility/EnvConfigView.vue'),
    meta: { titleKey: 'utilityEnvConfig', icon: 'SetUp' },
  },
  {
    // .gitignore / .editorconfig 生成器：技术栈多选合并去重 + editorconfig 表单（utils/devConfigTemplates.ts，纯前端）
    path: '/utility/dev-config-gen',
    name: 'utility-dev-config-gen',
    component: () => import('@/views/utility/DevConfigGenView.vue'),
    meta: { titleKey: 'utilityDevConfigGen', icon: 'SetUp' },
  },
  {
    // Docker Compose 片段生成：预设服务 + 校验 + 输出 yml（utils/composeTemplates.ts，纯前端）
    path: '/utility/docker-compose',
    name: 'utility-docker-compose',
    component: () => import('@/views/utility/DockerComposeView.vue'),
    meta: { titleKey: 'utilityDockerCompose', icon: 'SetUp' },
  },
  {
    // 剪贴板智能识别：读一次剪贴板 → 识别链 → 跳对应工具（utils/clipboardDetect.ts，纯前端）
    path: '/utility/smart-paste',
    name: 'utility-smart-paste',
    component: () => import('@/views/utility/SmartPasteView.vue'),
    meta: { titleKey: 'utilitySmartPaste', icon: 'DocumentCopy' },
  },
  {
    // 流水线配置生成器：GitHub Actions / Gitee Go / GitLab CI × 多技术栈，表单 → YAML（utils/pipeline）
    path: '/utility/gh-actions',
    name: 'utility-gh-actions',
    component: () => import('@/views/utility/GhActionsView.vue'),
    meta: { titleKey: 'utilityGhActions', icon: 'SetUp' },
  },
  {
    // Nginx / Caddy 配置生成与校验：表单生成 + 宿主子进程真校验（native.WebServerValidate）
    path: '/utility/web-server-config',
    name: 'utility-web-server-config',
    component: () => import('@/views/utility/WebServerConfigView.vue'),
    meta: { titleKey: 'utilityWebServerConfig', icon: 'Connection' },
  },
  {
    // Kubernetes YAML 生成器：Deployment / Service / Ingress / ConfigMap + 基础校验
    path: '/utility/k8s-yaml',
    name: 'utility-k8s-yaml',
    component: () => import('@/views/utility/K8sYamlView.vue'),
    meta: { titleKey: 'utilityK8sYaml', icon: 'SetUp' },
  },
  {
    // SQL IN / 参数化生成器：一列值 → IN 列表 / 命名参数 / MyBatis foreach（纯前端）
    path: '/debugging/sql-in',
    name: 'debugging-sql-in',
    component: () => import('@/views/database/SqlInView.vue'),
    meta: { titleKey: 'debuggingSqlIn', icon: 'Grid' },
  },
  {
    // SSH config 生成器：主机别名/跳板机/端口转发 → ~/.ssh/config 文本 + 配置校验（纯前端）
    path: '/debugging/ssh-config',
    name: 'debugging-ssh-config',
    component: () => import('@/views/network/SshConfigView.vue'),
    meta: { titleKey: 'debuggingSshConfig', icon: 'Connection' },
  },
  {
    // CSS 变量管理：透视本应用当前主题全部 --el-*/--ydl-* 变量，色块预览一键复制
    path: '/utility/css-vars',
    name: 'utility-css-vars',
    component: () => import('@/views/common/CssVarsView.vue'),
    meta: { titleKey: 'utilityCssVars', icon: 'Aim' },
  },
  {
    // AI 工具（方案 §5）：5 个页面共用宿主 AiToolService 与同一条流式通道
    path: '/ai/code-review',
    name: 'ai-code-review',
    component: () => import('@/views/ai/AiCodeReviewView.vue'),
    meta: { titleKey: 'aiCodeReview', icon: 'View' },
  },
  {
    path: '/ai/regex',
    name: 'ai-regex',
    component: () => import('@/views/ai/AiRegexView.vue'),
    meta: { titleKey: 'aiRegex', icon: 'MagicStick' },
  },
  {
    path: '/ai/diagnose',
    name: 'ai-diagnose',
    component: () => import('@/views/ai/AiDiagnoseView.vue'),
    meta: { titleKey: 'aiDiagnose', icon: 'FirstAidKit' },
  },
  {
    path: '/ai/sql-optimize',
    name: 'ai-sql-optimize',
    component: () => import('@/views/ai/AiSqlOptimizeView.vue'),
    meta: { titleKey: 'aiSqlOptimize', icon: 'DataLine' },
  },
  {
    path: '/ai/explain',
    name: 'ai-explain',
    component: () => import('@/views/ai/AiExplainView.vue'),
    meta: { titleKey: 'aiExplain', icon: 'ChatLineSquare' },
  },
  {
    // JWT 签发器（#40）：header 可改 + RS/PS/ES/HS 四类算法整链路签发；
    // 非对称签名在宿主（Services/Crypto/JwtSignService），HS 在前端 WebCrypto
    path: '/encoding/jwt-issue',
    name: 'encoding-jwt-issue',
    component: () => import('@/views/encoding/JwtIssueView.vue'),
    meta: { titleKey: 'encodingJwtIssue', icon: 'DocumentAdd' },
  },
  {
    // SQL → ER 图（#41）：CREATE TABLE 解析在前端，mermaid 懒加载渲染 + 导出 SVG/PNG
    path: '/debugging/sql-er',
    name: 'debugging-sql-er',
    component: () => import('@/views/database/SqlErView.vue'),
    meta: { titleKey: 'debuggingSqlEr', icon: 'Share' },
  },
  {
    // Redis 调试客户端（#44）：宿主持连接（StackExchange.Redis），前端只发命令
    path: '/debugging/redis',
    name: 'debugging-redis',
    component: () => import('@/views/database/RedisView.vue'),
    meta: { titleKey: 'debuggingRedis', icon: 'Coin' },
  },
  {
    // 运行时版本管理器（#42）：dotnet --list-sdks / --list-runtimes + node + PATH 冲突
    path: '/management/runtimes',
    name: 'management-runtimes',
    component: () => import('@/views/system/RuntimesView.vue'),
    meta: { titleKey: 'managementRuntimes', icon: 'DeveloperTools' },
  },
  {
    // GIF 拆帧 / 合成（#43）：拆帧导出 PNG 区间 + 多图合成 GIF（宿主 Services/Media）
    path: '/mediaing/gif-frames',
    name: 'mediaing-gif-frames',
    component: () => import('@/views/media/GifFramesView.vue'),
    meta: { titleKey: 'mediaingGifFrames', icon: 'Pictures' },
  },
  {
    // Markdown → Word（#45）：纯前端解析 + docx 动态 import，字节走 file 域落盘
    path: '/dataformat/md-to-docx',
    name: 'dataformat-md-to-docx',
    component: () => import('@/views/dataformat/MdToDocxView.vue'),
    meta: { titleKey: 'dataformatMdToDocx', icon: 'Document' },
  },
  {
    // 文件时间戳批量修改（#46）：干跑预览 + 批量写入，宿主 Services/FileSystem
    path: '/management/file-time',
    name: 'management-file-time',
    component: () => import('@/views/files/FileTimeView.vue'),
    meta: { titleKey: 'managementFileTime', icon: 'Timer' },
  },
  {
    // AI 提示词模板库（#47）：数据落 AiPrompt_Info，走 data 域通用 CRUD
    path: '/ai/prompts',
    name: 'ai-prompts',
    component: () => import('@/views/ai/AiPromptLibraryView.vue'),
    meta: { titleKey: 'aiPrompts', icon: 'Collection' },
  },
  {
    // 多引擎翻译（移植自「开发工具集」Translator）：Bing/DeepL 网页端点无 CORS，必须走宿主 HttpClient
    path: '/ai/translate',
    name: 'ai-translate',
    component: () => import('@/views/ai/TranslateView.vue'),
    meta: { titleKey: 'aiTranslate', icon: 'Promotion' },
  },
  {
    // API 密钥保险箱（#48）：DPAPI 整包加密落本机，明文不进前端
    path: '/utility/vault',
    name: 'utility-vault',
    component: () => import('@/views/utility/VaultView.vue'),
    meta: { titleKey: 'utilityVault', icon: 'Lock' },
  },
  {
    // 窗口探测器（#49）：EnumWindows + GW_CHILD 逐层展开控件树
    path: '/management/window-spy',
    name: 'management-window-spy',
    component: () => import('@/views/system/WindowSpyView.vue'),
    meta: { titleKey: 'managementWindowSpy', icon: 'Aim' },
  },
  {
    // 屏幕明暗调节：GDI Gamma Ramp 系统级全屏调节（亮度/对比度/伽马/色温/饱和度）
    path: '/management/screen-adjust',
    name: 'management-screen-adjust',
    component: () => import('@/views/system/ScreenAdjustView.vue'),
    meta: { titleKey: 'managementScreenAdjust', icon: 'Sunny' },
  },
  {
    // 文件 / 文件夹监控：FileSystemWatcher 攒批回推（新增/修改/删除/重命名）
    path: '/management/file-watcher',
    name: 'management-file-watcher',
    component: () => import('@/views/files/FileWatcherView.vue'),
    meta: { titleKey: 'managementFileWatcher', icon: 'View' },
  },
  {
    // Git 仓库体检（#50）：只读解析 .git（pack idx + 对象头），不依赖本机 Git
    path: '/management/git-health',
    name: 'management-git-health',
    component: () => import('@/views/files/GitHealthView.vue'),
    meta: { titleKey: 'managementGitHealth', icon: 'DataAnalysis' },
  },
  {
    // Git 代码审查（#10 GitDiffReviewer 复刻）：变更集 + 行内 diff + 就地编辑保存
    path: '/management/git-review',
    name: 'management-git-review',
    component: () => import('@/views/files/GitReviewView.vue'),
    meta: { titleKey: 'managementGitReview', icon: 'DocumentCopy' },
  },
  {
    // 进程句柄查看（#51）：NtQuerySystemInformation + GetFinalPathNameByHandle
    path: '/management/handles',
    name: 'management-handles',
    component: () => import('@/views/system/HandleViewerView.vue'),
    meta: { titleKey: 'managementHandles', icon: 'Link' },
  },
  {
    // 依赖树与锁文件审计（#52）：package-lock / pnpm-lock / yarn.lock → 依赖图
    path: '/management/dep-tree',
    name: 'management-dep-tree',
    component: () => import('@/views/files/DepTreeView.vue'),
    meta: { titleKey: 'managementDepTree', icon: 'Share' },
  },
  {
    // .NET 程序集查看器（附录 B-4）：MetadataReader 只读解析，不加载不执行
    path: '/management/assembly-inspect',
    name: 'management-assembly-inspect',
    component: () => import('@/views/files/AssemblyInspectView.vue'),
    meta: { titleKey: 'managementAssemblyInspect', icon: 'Box' },
  },
  {
    // Windows 防火墙规则管理（B-14）：FwPolicy2 COM 在宿主，普通用户可读、写需管理员
    path: '/management/firewall',
    name: 'management-firewall',
    component: () => import('@/views/system/FirewallView.vue'),
    meta: { titleKey: 'managementFirewall', icon: 'Lock' },
  },
  {
    // IIS 站点 / 应用池管理（B-10）：Microsoft.Web.Administration 在宿主；未装 IIS 降级引导
    path: '/management/iis',
    name: 'management-iis',
    component: () => import('@/views/system/IisView.vue'),
    meta: { titleKey: 'managementIis', icon: 'Server' },
  },
  {
    // 敏感信息扫描（#54）：指纹规则 + 熵检测，输出只含掩码
    path: '/management/secret-scan',
    name: 'management-secret-scan',
    component: () => import('@/views/files/SecretScanView.vue'),
    meta: { titleKey: 'managementSecretScan', icon: 'Key' },
  },
  {
    // 日志时间线对齐（#55）：多文件流式读取 + UTC 归并 + 时区偏移识别
    path: '/management/log-timeline',
    name: 'management-log-timeline',
    component: () => import('@/views/files/LogTimelineView.vue'),
    meta: { titleKey: 'managementLogTimeline', icon: 'Timer' },
  },
  {
    // OpenAPI → TS / axios 客户端（#53）：复用 utils/openapi.ts 的解析结果
    path: '/converters/openapi-client',
    name: 'converters-openapi-client',
    component: () => import('@/views/converters/OpenApiClientView.vue'),
    meta: { titleKey: 'convertersOpenapiClient', icon: 'Connection' },
  },
  {
    // JSON Schema → Element Plus 表单（#56）：输出可编辑配置 + 实时预览
    path: '/converters/schema-form',
    name: 'converters-schema-form',
    component: () => import('@/views/converters/SchemaFormView.vue'),
    meta: { titleKey: 'convertersSchemaForm', icon: 'Grid' },
  },
  {
    path: '/:pathMatch(.*)*',
    name: 'not-found',
    component: () => import('@/views/common/NotFoundView.vue'),
    meta: { titleKey: 'notFound' },
  },
]

// 🔴 UX 方案 #3 评审结论（2026-10-30）：**冷启动**停在首页；2026-10-31 用户补充：
//    应用内刷新（F5 / 右键「重新加载」）必须**留在当前页**，不能跳回首页。
//    两种场景用 sessionStorage 哨兵区分：会话里已有哨兵 = 本次是页面刷新 →
//    保留 hash（初始导航直接落在原页）；没有哨兵 = 冷启动（WebView2 重启）→
//    清掉 hash 落首页（tab 列表已持久化，用户点 tab 即回原页）。
//    sessionStorage 恰好「页面重载存活、进程退出清空」，就是这个分界线。
//    ⚠️ 必须放在 `createRouter` **之前**：CDP 实测工厂调用会立刻把当前
//    URL 写进 history.state，放在其后只清 URL 时 state 里已快照旧路由，
//    初始导航仍按 state 跳回旧页 —— 补丁等于白打。
//    replaceState 不产生历史记录、不触发导航。
const SESSION_ALIVE_KEY = 'yd-session-alive'
const isPageReload =
  typeof window !== 'undefined' && window.sessionStorage.getItem(SESSION_ALIVE_KEY) === '1'
if (typeof window !== 'undefined') {
  window.sessionStorage.setItem(SESSION_ALIVE_KEY, '1')
}
if (
  typeof window !== 'undefined' &&
  !isPageReload &&
  window.location.hash &&
  window.location.hash !== '#/'
) {
  window.history.replaceState(null, '', window.location.pathname + window.location.search)
}

export const router = createRouter({
  history: createWebHashHistory(),
  routes,
})

/**
 * 路由 chunk 加载中（供 App.vue 显示骨架屏）。
 * 页面组件全部是 `() => import('@/views/Xxx.vue')` 懒加载，首次进入有 chunk
 * 下载空窗 —— 表现为「空白 → 内容突然出现」。App.vue 消费这个 ref 显示
 * 骨架屏，把这段空窗填上。
 *
 * 🔴 必须是**这一个** ref（从本模块导出），不要在别处再声明一份 ——
 *    两份不同步会导致骨架屏永远不消失或永不出现。
 */
export const routeLoading = ref(false)

/** 骨架屏最小展示时长：一旦显示就至少留这么久，避免闪现。 */
const ROUTE_LOADING_MIN_MS = 120

/**
 * 骨架屏显示延迟：beforeEach 先挂延迟定时器，若导航在延迟内完成
 * （keep-alive 缓存页切换是毫秒级、无 chunk 下载），afterEach 直接取消 ——
 * 🔴 缓存页切换完全不显示骨架层（曾经的写法每次导航必置 routeLoading=true
 *    且「最短展示 120ms」反而保证必闪 120ms —— 用户反馈的「切 tab 闪一下」
 *    就是它）。首次打开页 chunk 下载超过延迟才真正出现。
 */
const ROUTE_LOADING_SHOW_DELAY_MS = 60

/** 记录进入时刻，用于保证最短展示时长。 */
let routeLoadingStartedAt = 0

/** beforeEach 挂起的显示定时器（afterEach/onError 取消）。 */
let routeLoadingShowTimer = 0

router.beforeEach(() => {
  routeLoadingStartedAt = Date.now()
  window.clearTimeout(routeLoadingShowTimer)
  routeLoadingShowTimer = window.setTimeout(() => {
    routeLoading.value = true
  }, ROUTE_LOADING_SHOW_DELAY_MS)
})

/**
 * 动态 import 失败整页刷新，让新的模块图重新建立。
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
  window.clearTimeout(routeLoadingShowTimer)
  routeLoading.value = false
})

// 正常导航成功后清掉标记，下次再出问题仍可自动恢复
router.afterEach(() => {
  sessionStorage.removeItem(CHUNK_RELOAD_KEY)

  // 取消还没到延迟的显示定时器：缓存页切换在这里就结束了，骨架层不出现
  window.clearTimeout(routeLoadingShowTimer)
  if (!routeLoading.value) return

  // 🔴 骨架屏必须盖到新页面**挂载完成之后**再收：导航确认后 Vue 才同步渲染
  //    新组件，重页面的首次挂载（CodeMirror / Vditor / mermaid 初始化）会阻塞
  //    主线程几十到几百毫秒 —— 旧逻辑在 afterEach 就安排收骨架，挂载卡顿期
  //    没有任何加载反馈，用户感知为「切页卡住」。nextTick 等渲染 flush（含
  //    挂载）走完，双 rAF 再等新页真正上屏一帧，最后补足最短展示时长。
  const elapsed = Date.now() - routeLoadingStartedAt
  const remain = Math.max(0, ROUTE_LOADING_MIN_MS - elapsed)
  void nextTick(() => {
    requestAnimationFrame(() => {
      requestAnimationFrame(() => {
        window.setTimeout(() => {
          routeLoading.value = false
        }, remain)
      })
    })
  })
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
