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
    component: () => import('@/views/HomeView.vue'),
    meta: { title: '概览', icon: 'HomeFilled' },
  },
  {
    path: '/bridge',
    name: 'bridge',
    component: () => import('@/views/HostBridgeView.vue'),
    meta: { title: '宿主桥接自检', icon: 'Connection' },
  },
  {
    // 首个端到端迁移样例：迁移自旧工程 Views/Pages/Encoding/Base64Page
    path: '/encoding/base64',
    name: 'encoding-base64',
    component: () => import('@/views/Base64View.vue'),
    meta: { title: 'Base64 加密/解密', icon: 'Key' },
  },
  {
    path: '/encoding/url',
    name: 'encoding-url',
    component: () => import('@/views/UrlCodecView.vue'),
    meta: { title: 'URL 编码/解码', icon: 'Link' },
  },
  {
    path: '/encoding/html',
    name: 'encoding-html',
    component: () => import('@/views/HtmlCodecView.vue'),
    meta: { title: 'HTML 编码/解码', icon: 'Document' },
  },
  {
    // 迁移自旧工程 Views/Pages/Encoding/GZipEncoderDecoderPage
    path: '/encoding/gzip',
    name: 'encoding-gzip',
    component: () => import('@/views/GzipCodecView.vue'),
    meta: { title: 'GZip 压缩/解压', icon: 'Box' },
  },
  {
    // 迁移自旧工程 Views/Pages/Encoding/CronParserToolPage
    path: '/encoding/cron',
    name: 'encoding-cron',
    component: () => import('@/views/CronParserView.vue'),
    meta: { title: 'Cron 表达式解析', icon: 'Timer' },
  },
  {
    // 迁移自旧工程 Views/Pages/Encoding/JwtCheckPage
    path: '/encoding/jwt',
    name: 'encoding-jwt',
    component: () => import('@/views/JwtCheckView.vue'),
    meta: { title: 'JWT 解密/加密', icon: 'Stamp' },
  },
  {
    // 迁移自旧工程 Views/Pages/Encoding/CertificatePage
    path: '/encoding/certificate',
    name: 'encoding-certificate',
    component: () => import('@/views/CertificateView.vue'),
    meta: { title: '证书解析', icon: 'Postcard' },
  },
  {
    // 迁移自旧工程 Views/Pages/Encoding/QRCodePage（§6.54）
    // 生成/识别/摄像头全在宿主（ZXing + OpenCvSharp），纯逻辑与文案在 utils/barcode.ts
    path: '/encoding/qrcode',
    name: 'encoding-qrcode',
    component: () => import('@/views/QRCodeView.vue'),
    meta: { title: '二维码/条形码', icon: 'Grid' },
  },
  {
    // 迁移自旧工程 Views/Pages/String/StringUtilitiesToolPage
    path: '/string/utilities',
    name: 'string-utilities',
    component: () => import('@/views/StringUtilitiesToolView.vue'),
    meta: { title: '字符串工具', icon: 'Operation' },
  },
  {
    // 迁移自旧工程 Views/Pages/String/RegexMatchPage
    path: '/string/regex',
    name: 'string-regex',
    component: () => import('@/views/RegexMatchView.vue'),
    meta: { title: '正则表达式', icon: 'Search' },
  },
  {
    // 迁移自旧工程 Views/Pages/String/TextReplacePage
    path: '/string/text-replace',
    name: 'string-text-replace',
    component: () => import('@/views/TextReplaceView.vue'),
    meta: { title: '本文批量替换', icon: 'Switch' },
  },
  {
    path: '/string/escape',
    name: 'string-escape',
    component: () => import('@/views/StringEscapeView.vue'),
    meta: { title: '字符串转义', icon: 'EditPen' },
  },
  {
    // 迁移自旧工程 Views/Pages/String/TextToSpeechPage（Edge TTS 在线合成）
    path: '/string/texttospeech',
    name: 'string-texttospeech',
    component: () => import('@/views/TextToSpeechView.vue'),
    meta: { title: '文本转语音', icon: 'Microphone' },
  },
  {
    path: '/dataformat/json',
    name: 'dataformat-json',
    component: () => import('@/views/JsonFormatView.vue'),
    meta: { title: 'JSON 格式化', icon: 'DataLine' },
  },
  {
    path: '/dataformat/xml',
    name: 'dataformat-xml',
    component: () => import('@/views/XmlFormatView.vue'),
    meta: { title: 'XML 格式化', icon: 'Tickets' },
  },
  {
    // 迁移自旧工程 Views/Pages/Converters/NumberBaseConverterPage
    path: '/converters/number-base',
    name: 'converters-number-base',
    component: () => import('@/views/NumberBaseView.vue'),
    meta: { title: '数字进制转换', icon: 'Switch' },
  },
  {
    // 迁移自旧工程 Views/Pages/Converters/JsonToCSharpPage
    path: '/converters/json-to-code',
    name: 'converters-json-to-code',
    component: () => import('@/views/JsonToCodeView.vue'),
    meta: { title: 'JSON 转实体类', icon: 'Cpu' },
  },
  {
    // 迁移自旧工程 Views/Pages/Converters/JsonYamlPage
    path: '/converters/json-yaml',
    name: 'converters-json-yaml',
    component: () => import('@/views/JsonYamlView.vue'),
    meta: { title: 'JSON / YAML 互转', icon: 'SwitchFilled' },
  },
  {
    // 迁移自旧工程 Views/Pages/Converters/IcoConverterPage
    path: '/converters/ico',
    name: 'converters-ico',
    component: () => import('@/views/IcoConverterView.vue'),
    meta: { title: 'Ico 转换', icon: 'Picture' },
  },
  {
    // 迁移自旧工程 Views/Pages/Converters/FFConverterPage
    // 转码（ffmpeg.exe 子进程 + 进度流解析 + 进程级并行）全在宿主（Services/FFConverter）；
    // 与旧版的差异：不再截断前 30 秒、按目标格式类别分流参数、可配并发度（README §6.62）
    path: '/converters/ffmpeg',
    name: 'converters-ffmpeg',
    component: () => import('@/views/FFConverterView.vue'),
    meta: { title: '音视频格式转换', icon: 'Film' },
  },
  {
    // 迁移自旧工程 Views/Pages/Utility/UUIDGeneratorPage
    path: '/utility/uuid',
    name: 'utility-uuid',
    component: () => import('@/views/UuidGeneratorView.vue'),
    meta: { title: 'UUID 生成器', icon: 'Tickets' },
  },
  {
    // 迁移自旧工程 Views/Pages/Utility/PasswordGeneratorPage
    path: '/utility/password',
    name: 'utility-password',
    component: () => import('@/views/PasswordGeneratorView.vue'),
    meta: { title: '密码生成器', icon: 'Lock' },
  },
  {
    // 迁移自旧工程 Views/Pages/Utility/HashGeneratorPage
    path: '/utility/hash',
    name: 'utility-hash',
    component: () => import('@/views/HashGeneratorView.vue'),
    meta: { title: '哈希生成器', icon: 'Document' },
  },
  {
    // 迁移自旧工程 Views/Pages/Utility/MimeTypePage
    path: '/utility/mime',
    name: 'utility-mime',
    component: () => import('@/views/MimeTypeView.vue'),
    meta: { title: 'MIME 类型查询', icon: 'Files' },
  },
  {
    // 迁移自旧工程 Views/Pages/Utility/TimestampToolPage
    path: '/utility/timestamp',
    name: 'utility-timestamp',
    component: () => import('@/views/TimestampToolView.vue'),
    meta: { title: '时间戳工具', icon: 'Clock' },
  },
  {
    // 迁移自旧工程 Views/Pages/Utility/ClipboardManagerPage
    path: '/utility/clipboard',
    name: 'utility-clipboard',
    component: () => import('@/views/ClipboardManagerView.vue'),
    meta: { title: '剪贴板历史', icon: 'CopyDocument' },
  },
  {
    // 迁移自旧工程 Views/Pages/Utility/AndroidKeytoolPage
    path: '/utility/android-keytool',
    name: 'utility-android-keytool',
    component: () => import('@/views/AndroidKeytoolView.vue'),
    meta: { title: 'Android 证书生成', icon: 'Lock' },
  },
  {
    // 迁移自旧工程 Views/Pages/Utility/AdbToolPage（业务编排全在宿主 AdbSession，见 README §6.58）
    path: '/utility/adb',
    name: 'utility-adb',
    component: () => import('@/views/AdbView.vue'),
    meta: { title: 'ADB 工具', icon: 'Cellphone' },
  },
  {
    // 迁移自旧工程 Views/Pages/Debugging/PingPage
    path: '/debugging/ping',
    name: 'debugging-ping',
    component: () => import('@/views/PingView.vue'),
    meta: { title: 'Ping 网络测试', icon: 'Connection' },
  },
  {
    // 迁移自旧工程 Views/Pages/Debugging/ApiClientPage，并按《实现功能清单》
    // 扩成 Postman / Bruno 级 API 客户端（多协议 + 变量 + 代码生成 + 历史）。
    // 数据仍落远程库 `RequestGroup_info` / `Request_info`（见 README §6.50）。
    path: '/debugging/api-client',
    name: 'debugging-api-client',
    component: () => import('@/views/ApiClientView.vue'),
    meta: { title: 'API 客户端', icon: 'Promotion' },
  },
  {
    // 迁移自旧工程 Views/Pages/Management/SystemToolPage
    path: '/management/system-tool',
    name: 'management-system-tool',
    component: () => import('@/views/SystemToolView.vue'),
    meta: { title: '系统工具', icon: 'Setting' },
  },
  {
    // 迁移自旧工程 Views/Pages/Management/ChatPage（AI 助手）
    // 数据落远程库 `ChatSession_Info` / `ChatMessage_Info`（见 README §6.53）。
    path: '/management/chat',
    name: 'management-chat',
    component: () => import('@/views/ChatView.vue'),
    meta: { title: 'AI 助手', icon: 'ChatDotRound' },
  },
  {
    // 迁移自旧工程 Views/Pages/Management/WinStartupPage
    path: '/management/win-startup',
    name: 'management-win-startup',
    component: () => import('@/views/WinStartupView.vue'),
    meta: { title: '启动项管理', icon: 'CaretTop' },
  },
  {
    // 迁移自旧工程 Views/Pages/Management/RegistryScanPage
    path: '/management/registry-scan',
    name: 'management-registry-scan',
    component: () => import('@/views/RegistryScanView.vue'),
    meta: { title: '注册表扫描', icon: 'Search' },
  },
  {
    // 迁移自旧工程 Views/Pages/Management/ProcessPage
    path: '/management/process',
    name: 'management-process',
    component: () => import('@/views/ProcessView.vue'),
    meta: { title: '进程管理', icon: 'Cpu' },
  },
  {
    // 迁移自旧工程 Views/Pages/Management/MouseKeyPage
    // 录制/回放全在宿主（全局低层钩子 + SendInput），前端只管脚本的增删改查。
    path: '/management/mouse-key',
    name: 'management-mouse-key',
    component: () => import('@/views/MouseKeyView.vue'),
    meta: { title: '鼠标键盘录制', icon: 'Pointer' },
  },
  {
    // 应用设置（新增页；本工程的"配置读写"统一入口）
    path: '/settings',
    name: 'settings',
    component: () => import('@/views/SettingsView.vue'),
    meta: { title: '设置', icon: 'Setting' },
  },
  {
    // 迁移自旧工程 Views/Pages/Management/RemoteDesktopPage
    path: '/management/remote-desktop',
    name: 'management-remote-desktop',
    component: () => import('@/views/RemoteDesktopView.vue'),
    meta: { title: '远程桌面', icon: 'Monitor' },
  },
  {
    // 迁移自旧工程 Views/Pages/Debugging/ColorPage（常用颜色）
    path: '/debugging/color',
    name: 'debugging-color',
    component: () => import('@/views/ColorView.vue'),
    meta: { title: '常用颜色', icon: 'Brush' },
  },
  {
    // 迁移自旧工程 Views/Pages/Debugging/ColorPickerPage（取色工具）
    path: '/debugging/color-picker',
    name: 'debugging-color-picker',
    component: () => import('@/views/ColorPickerView.vue'),
    meta: { title: '取色工具', icon: 'Eyedropper' },
  },
  {
    // 迁移自旧工程 Views/Pages/Debugging/SocketPage + Controls/SocketClient
    path: '/debugging/socket',
    name: 'debugging-socket',
    component: () => import('@/views/SocketDebugView.vue'),
    meta: { title: 'Socket 调试', icon: 'PhoneFilled' },
  },
  {
    // 迁移自旧工程 Views/Pages/Debugging/MqttPage + Controls/MqttClient
    path: '/debugging/mqtt',
    name: 'debugging-mqtt',
    component: () => import('@/views/MqttDebugView.vue'),
    meta: { title: 'MQTT 测试', icon: 'Link' },
  },
  {
    // 迁移自旧工程 Views/Pages/Debugging/SerialPortPage
    path: '/debugging/serial',
    name: 'debugging-serial',
    component: () => import('@/views/SerialPortDebugView.vue'),
    meta: { title: '串口调试', icon: 'Connection' },
  },
  {
    // 迁移自旧工程 Views/Pages/Debugging/DatabaseSyncPage
    path: '/debugging/database-sync',
    name: 'debugging-database-sync',
    component: () => import('@/views/DatabaseSyncView.vue'),
    meta: { title: '数据库同步', icon: 'Coin' },
  },
  {
    // 迁移自旧工程 Views/Pages/Debugging/PortManagerPage
    path: '/debugging/port-manager',
    name: 'debugging-port-manager',
    component: () => import('@/views/PortManagerView.vue'),
    meta: { title: '端口管理', icon: 'Share' },
  },
  {
    // 迁移自旧工程 Views/Pages/Debugging/PortProxyPage
    path: '/debugging/port-proxy',
    name: 'debugging-port-proxy',
    component: () => import('@/views/PortProxyView.vue'),
    meta: { title: '端口转发', icon: 'Connection' },
  },
  {
    // 迁移自旧工程 Views/Pages/Debugging/FrontEnvDevPage
    // 建目录 / 装 pnpm / 配源 / 写机器级环境变量与系统 Path 全在宿主（Services/FrontEnvDev）；
    // 需管理员权限，页面在发起前弹确认（宿主不再弹 WPF 对话框）
    path: '/debugging/front-env',
    name: 'debugging-front-env',
    component: () => import('@/views/FrontEnvDevView.vue'),
    meta: { title: '前端环境部署', icon: 'SetUp' },
  },
  {
    // 迁移自旧工程 Views/Pages/Management/SoftManagePage
    path: '/management/soft-manage',
    name: 'management-soft-manage',
    component: () => import('@/views/SoftManageView.vue'),
    meta: { title: '软件管理', icon: 'Box' },
  },
  {
    // 迁移自旧工程 Views/Pages/Management/FileSearchPage
    path: '/management/file-search',
    name: 'management-file-search',
    component: () => import('@/views/FileSearchView.vue'),
    meta: { title: '文件搜索', icon: 'Search' },
  },
  {
    // 迁移自旧工程 Views/Pages/Management/BookmarkPage
    path: '/management/bookmark',
    name: 'management-bookmark',
    component: () => import('@/views/BookmarkView.vue'),
    meta: { title: '书签管理', icon: 'Collection' },
  },
  {
    // 迁移自旧工程 Views/Pages/Management/JunkCleanerPage
    path: '/management/junk-cleaner',
    name: 'management-junk-cleaner',
    component: () => import('@/views/JunkCleanerView.vue'),
    meta: { title: '垃圾清理', icon: 'Delete' },
  },
  {
    // 迁移自旧工程 Views/Pages/Management/WinsOptimizerPage
    path: '/management/wins-optimizer',
    name: 'management-wins-optimizer',
    component: () => import('@/views/WinsOptimizerView.vue'),
    meta: { title: '系统优化', icon: 'MagicStick' },
  },
  {
    // 迁移自旧工程 Views/Pages/DataFormat/SqlFormatPage
    path: '/dataformat/sql',
    name: 'dataformat-sql',
    component: () => import('@/views/SqlFormatView.vue'),
    meta: { title: 'SQL 格式化', icon: 'Files' },
  },
  {
    // 迁移自旧工程 Views/Pages/DataFormat/CssFormatPage
    path: '/dataformat/css',
    name: 'dataformat-css',
    component: () => import('@/views/CssFormatView.vue'),
    meta: { title: 'CSS 格式化', icon: 'Brush' },
  },
  {
    // Markdown 编辑器（新增，非迁移页）：Vditor 三种模式 + 完整工具栏，
    // 图片走 file 桥落本地目录，纯前端能力（不触系统边界）
    path: '/dataformat/markdown',
    name: 'dataformat-markdown',
    component: () => import('@/views/MarkdownEditorView.vue'),
    meta: { title: 'Markdown 编辑器', icon: 'Document' },
  },
  {
    // 迁移自旧工程 Views/Pages/Mediaing/GifGatherPage（§6.55）
    // 屏幕捕获 / 选区覆盖层 / GIF LZW 编码全在宿主（Services/Gif），前端只做配置与成品预览
    path: '/mediaing/gif',
    name: 'mediaing-gif',
    component: () => import('@/views/GifRecorderView.vue'),
    meta: { title: 'GIF 录制', icon: 'VideoPlay' },
  },
  {
    // 迁移自旧工程 Views/Pages/Mediaing/MusicPage + MusicWindow（§6.56）
    // 播放引擎（NAudio）/队列/小窗口/桌面歌词全在宿主（Services/Music），页面只是视图之一
    path: '/mediaing/music',
    name: 'mediaing-music',
    component: () => import('@/views/MusicView.vue'),
    meta: { title: '音乐播放器', icon: 'Headset' },
  },
  {
    // 迁移自旧工程 Views/Pages/Mediaing/ScreenCutPage + ScreenCutWindow（§6.61）
    // 全屏覆盖层 / 冻结快照 / 按选区抓屏 / 剪贴板全在宿主（Services/ScreenCut）；
    // OCR（PaddleOCRSharp）整段裁掉（用户明确授权），故没有「OCR 识别」按钮
    path: '/mediaing/screencut',
    name: 'mediaing-screencut',
    component: () => import('@/views/ScreenCutView.vue'),
    meta: { title: '截图工具', icon: 'Camera' },
  },
  {
    // 迁移自旧工程 Views/Pages/Mediaing/RecorderPage + RecorderWindow（§6.65）
    // 多屏选区覆盖层 / 录制引擎（ScreenRecorderLib → Media Foundation）全在宿主
    // （Services/Recorder）；前端只做 25 项配置 + 发起 + 收结果
    path: '/mediaing/recorder',
    name: 'mediaing-recorder',
    component: () => import('@/views/RecorderView.vue'),
    meta: { title: '录屏', icon: 'VideoCamera' },
  },
  {
    path: '/:pathMatch(.*)*',
    name: 'not-found',
    component: () => import('@/views/NotFoundView.vue'),
    meta: { title: '页面不存在' },
  },
]

export const router = createRouter({
  history: createWebHashHistory(),
  routes,
})

/**
 * 可由路由表生成的菜单项 —— 阶段 3 的预留扩展点。
 *
 * 侧边导航的"唯一权威"是原生壳（见 README §4.2），故阶段 0 前端不消费此常量；
 * 等阶段 3 改为"前端路由表驱动原生导航"后，宿主启动时通过桥接拉取本表即可，
 * 避免原生 `NavItems` 与前端路由两处维护。保留至此以免丢扩展点。
 */
export const menuRoutes = routes.filter((r) => r.meta?.title && r.name !== 'not-found')

export default router
