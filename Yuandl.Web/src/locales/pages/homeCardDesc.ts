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

  // AI（7）
  aiCodeReview: "用大模型逐段审查代码，指出潜在缺陷、可读性问题与改进建议",
  aiRegex: "用自然语言描述需求，直接生成可运行的正则表达式并附解释",
  aiDiagnose: "粘贴报错信息，分析成因并给出排查步骤与修复方案",
  aiSqlOptimize: "分析 SQL 语句与执行计划，给出索引建议与改写方案",
  aiExplain: "逐行讲解代码含义，帮助快速理解陌生实现",
  aiPrompts: "常用提示词模板的收藏与复用，支持分类检索与一键填充",
  aiTranslate: "多引擎文本翻译，支持自动识别语言与自定义接口",

  // Encoding（补充 10）
  encodingBaseFamily: "Base16 / 32 / 58 / 62 / 64 / 85 / 91 等编码族的编解码对照",
  encodingHtmlSanitize: "清除富文本中的危险标签、内联脚本与多余样式，保留安全内容",
  encodingJwtIssue: "按算法与声明签发 JWT，支持自定义密钥与过期时间",
  encodingCharCode: "查看字符的 ASCII / Unicode 码位、UTF-8 字节与转义写法",
  encodingFix: "识别乱码来源并尝试修复，恢复成可读的原始编码文本",
  encodingDetect: "批量探测文本片段的真实编码，给出置信度与分段结果",
  encodingSignature: "对文本做 HMAC / RSA / SM2 签名与验签，核对结果是否一致",
  encodingQrBatch: "按清单批量生成二维码并导出图片，可自定义尺寸与容错级别",
  utilityCryptoToolbox: "对称 / 非对称加解密与摘要计算的一站式面板",
  managementHashList: "批量计算文件的 MD5 / SHA1 / SHA256 校验值并导出清单",

  // String（补充 8）
  stringRegexCodegen: "把正则表达式生成 C# / Java / JS / Python 等语言的匹配代码",
  stringRegexViz: "把正则拆成结构图，直观展示分组、量词与分支关系",
  stringFancyText: "把普通文本转成圈号、花体、全角等装饰样式",
  stringPinyin: "汉字转拼音（含首字母）与简繁体互转",
  stringTextDiff: "逐行对比两段文本的增删改，高亮差异位置",
  stringPatch: "生成标准 unified diff 补丁，并可对目标文本应用补丁",
  stringTextStats: "统计字符数、词数、行数与中英文占比，便于控制篇幅",
  utilityTextSort: "按行排序、去重、反转，支持忽略大小写与自然排序",

  // DataFormat（补充 19）
  dataformatGraphql: "格式化 GraphQL 查询与 Schema，统一缩进便于阅读",
  dataformatJsonPath: "用 JSONPath 表达式从 JSON 中提取目标节点",
  dataformatHtml: "格式化 / 压缩 HTML，保留标签结构便于排查嵌套问题",
  dataformatOpenapi: "解析 OpenAPI 文档，查看接口分组、参数与响应结构",
  dataformatSqlDialect: "在 MySQL / PostgreSQL / SQL Server / Oracle 方言间转换 SQL",
  dataformatCssGradient: "可视化调节线性 / 径向 / 锥形渐变并复制 CSS",
  dataformatCssAnim: "配置关键帧与缓动曲线，生成可直接使用的动画 CSS",
  dataformatEasing: "拖动控制点编辑 cubic-bezier 缓动曲线并预览效果",
  dataformatMdToc: "为 Markdown 文档生成带锚点的目录树",
  dataformatMediaQuery: "按断点生成媒体查询片段，覆盖常见设备宽度",
  dataformatCssLayout: "可视化搭建 Grid / Flex 布局并导出 CSS",
  dataformatBoxShadow: "调节多层阴影与圆角边框参数并复制 CSS",
  dataformatHtmlToMd: "把网页 HTML 转成 Markdown，保留标题、列表与链接结构",
  dataformatMdToDocx: "把 Markdown 直接导出为 Word 文档，支持标题与表格样式",
  dataformatToml: "TOML / INI 与 JSON 之间互转，校验键值合法性",
  dataformatJs: "格式化 / 压缩 JavaScript，可调整缩进与引号风格",
  dataformatMarkdown: "内置编辑器的 Markdown 编写与实时预览，支持导出",
  dataformatMdTable: "把表格数据快速转成 Markdown 表格或从表格还原数据",
  dataformatPdfToolbox: "PDF 合并、拆分、提取页面与文本，本地处理不上传",

  // Converters（补充 12）
  convertersJsonSchema: "从 JSON 生成 JSON Schema，或按 Schema 校验数据是否合规",
  convertersYamlFormat: "格式化 / 压缩 YAML，定位缩进与类型错误",
  convertersXmlJson: "XML 与 JSON 双向转换，可配置属性与数组的处理方式",
  convertersCsvJson: "CSV 与 JSON 双向转换，支持分隔符与表头自定义",
  dataformatJsonDiff: "并排对比两份 JSON，只看真正变化的值而不是整行",
  convertersFloat754: "查看浮点数的 IEEE754 位模式、符号位与精度误差",
  convertersUnitConvert: "长度、重量、面积、温度、数据量与速度等常用单位换算",
  convertersTailwind: "Tailwind 类名与原生 CSS 属性双向对照转换",
  convertersCssUnits: "px / rem / em / vw 等单位换算，可设定基准字号与视口",
  convertersOpenapiClient: "把 OpenAPI 文档生成为可直接调用的 TypeScript 客户端代码",
  convertersSchemaForm: "按 JSON Schema 生成表单配置，供快速录入结构化数据",
  convertersExcel: "Excel 与 JSON / CSV 互转，支持多工作表与表头选择",

  // Utility（补充 28）
  utilityBase64Image: "图片与 Base64 字符串互转，可直接预览与复制",
  mediaingImageConvert: "在 PNG / JPG / WebP / AVIF 等格式间批量转换图片",
  utilityDateCalc: "计算两个日期的间隔，或按天数推算目标日期与工作日",
  utilityWorldClock: "并排查看多个时区的当前时间与 UTC 偏移",
  utilityPomodoro: "番茄工作法计时，支持专注 / 休息循环与提醒",
  utilityCalendar: "查看公历、农历、周数与节气等日历信息",
  utilityPermissionCalc: "八进制与符号权限互转，计算 chmod 权限值",
  utilityShortcuts: "常用开发工具与系统的快捷键速查表",
  utilityUrlParser: "拆解 URL 的协议、主机、路径与查询参数，或反向拼装",
  utilityCheatSheet: "按语言整理的常用语法与 API 速查卡片",
  utilityScaffold: "按模板生成项目骨架文件并打包下载",
  utilityGitCheat: "高频 Git 命令与场景用法速查",
  utilityGitCommand: "按场景勾选参数，拼出正确的 Git 命令",
  utilityLintConfig: "生成 Prettier / ESLint 配置，可预览最终 JSON",
  utilityViteScaffold: "按选项生成 Vite 项目初始化命令与目录结构",
  utilityViteConfig: "生成 vite.config 配置片段，含代理、别名与构建选项",
  utilityEnvConfig: "生成 .env 系列环境变量文件与类型声明",
  utilityDevConfigGen: "生成 .gitignore / .editorconfig 等工程约定文件",
  utilityDockerCompose: "按服务组合生成 docker-compose.yml 片段",
  utilitySmartPaste: "自动识别剪贴板内容类型，并跳到对应工具处理",
  utilityGhActions: "生成 GitHub Actions 流水线配置，覆盖构建、测试与发布",
  utilityK8sYaml: "生成 Deployment / Service / Ingress 等 Kubernetes 清单",
  utilityWebServerConfig: "生成 Nginx / Caddy 反向代理与静态站点配置",
  utilityLinuxCheat: "常用 Linux 命令与参数组合速查",
  utilityPostalCode: "按行政区查询邮政编码与归属地区",
  utilityWeather: "查任意城市的实况天气、未来 24 小时与 7 天预报，含空气质量",
  utilityFontZoom: "预览字体渲染效果，并放大查看字形细节",
  utilityConnString: "解析数据库连接串各字段，或按模板拼装",
  utilityVault: "本地加密保存 API 密钥与令牌，按条目分组管理",

  // Debugging（补充 20）
  debuggingWhois: "查询域名的注册信息、到期时间与 DNS 服务器",
  dataformatHttpHeaders: "检查站点响应头，提示缺失的安全策略与缓存设置",
  debuggingStressTest: "对目标地址发起并发请求，统计吞吐与响应时间分布",
  debuggingCurlConvert: "cURL 命令与多语言 HTTP 请求代码互转",
  debuggingPortScan: "扫描主机的开放端口并识别常见服务",
  debuggingHttpMessage: "解析原始 HTTP 请求 / 响应报文的结构与字段",
  debuggingDnsQuery: "按记录类型查询 DNS 解析结果，支持指定解析服务器",
  debuggingIpLookup: "查询 IP 的归属地、运营商与 ASN 信息",
  debuggingWakeOnLan: "发送魔术包远程唤醒局域网内的设备",
  debuggingIpCalc: "按掩码计算网段、可用地址范围与广播地址",
  debuggingWsDebug: "连接 WebSocket 服务，收发消息并查看帧结构",
  debuggingHostsEditor: "编辑 hosts 文件并立即生效，支持方案切换与备份",
  debuggingMockServer: "本地起一个可配置的 HTTP Mock 服务，自定义路由与响应",
  debuggingSsh: "内置 SSH / SFTP 客户端，可执行命令与传输文件",
  debuggingSshConfig: "生成 ~/.ssh/config 主机配置，含跳板机与密钥指定",
  debuggingDbBrowse: "浏览数据库的表结构与数据，执行 SQL 并查看结果",
  debuggingSqlIn: "把一组值快速拼成 SQL IN 列表或批量插入语句",
  debuggingSqlEr: "从建表语句解析出表关系并生成 ER 图",
  debuggingRedis: "连接 Redis 查看键值，执行常用命令并查看返回",
  debuggingA11yColor: "检查文字与背景的对比度是否达到 WCAG 无障碍标准",

  // Management（补充 23）
  managementBatchRename: "按规则批量重命名文件，支持正则替换与预览确认",
  managementHexViewer: "以十六进制查看任意文件内容，定位字节偏移",
  managementBundleAnalyzer: "分析打包产物中各模块的体积占比，定位体积来源",
  managementLicenses: "汇总项目依赖的许可证类型，识别不兼容授权",
  managementFileLock: "查找占用文件的进程，并可结束该进程释放句柄",
  managementDirectoryDiff: "递归对比两个目录的文件差异（新增 / 删除 / 修改）",
  managementDiskUsage: "扫描磁盘目录占用，用树形与占比找出空间大户",
  managementDuplicateFiles: "按内容哈希查找重复文件，批量清理冗余副本",
  managementFileTime: "批量修改文件的创建 / 修改 / 访问时间",
  managementGitHealth: "检查仓库的分支、未提交改动与大文件等健康指标",
  managementFileWatcher: "实时监控目录的新增、修改与删除事件并汇总展示",
  managementGitReview: "本地审查 Git 改动，按文件查看差异并生成评审意见",
  managementEventLog: "查询 Windows 事件日志，按级别与来源筛选并导出",
  managementTaskScheduler: "查看与管理计划任务，支持启用、禁用与立即运行",
  managementWinServices: "枚举系统服务与计划任务，可启动、停止与修改启动类型",
  managementEnvVars: "查看与编辑用户 / 系统环境变量，支持批量导入导出",
  managementRuntimes: "查看本机已安装的 .NET / Node / Java 等运行时版本",
  managementWindowSpy: "拾取窗口查看句柄、类名、样式与所属进程",
  managementScreenAdjust: "调节整屏亮度、对比度、色温与饱和度，并可保存场景",
  managementHandles: "查看进程占用的句柄与文件，定位被谁锁住",
  managementDepTree: "解析项目依赖树，检查版本冲突与冗余引用",
  managementSecretScan: "扫描代码与配置中的密钥、令牌等敏感信息",
  managementLogTimeline: "把多份日志按时间轴合并，还原事件发生顺序",

  // Mediaing（补充 15）
  mediaingGifFrames: "把 GIF 拆成逐帧图片，或把多张图片合成 GIF",
  mediaingImageCompress: "在尽量保住画质的前提下压缩图片体积",
  mediaingCodeShot: "把代码片段渲染成带语法高亮的图片，便于分享",
  mediaingHtmlVideo: "把 HTML 动画逐帧录制成视频，支持分辨率、帧率与编码参数配置",
  mediaingSubtitleTts: "把 SRT 字幕合成为配音音频，逐句对齐时间轴，可混入视频",
  mediaingVideoLink: "解析视频页面的真实直链地址，便于下载或播放",
  mediaingSvgTool: "预览与编辑 SVG，查看路径与节点结构",
  mediaingSvgOptimize: "压缩 SVG 体积，移除冗余属性与编辑器元数据",
  mediaingSvgSprite: "把多个图标合成为 SVG 雪碧图并生成引用代码",
  mediaingIdPhoto: "按证件照尺寸裁切并替换背景色，导出合规照片",
  mediaingImageMask: "给图片的敏感区域打码、模糊或涂抹",
  mediaingNineSlice: "按九宫格切分图片，生成可拉伸的圆角素材",
  mediaingExif: "查看或清除图片的 EXIF 元数据（含拍摄位置信息）",
  mediaingImageSplice: "横向或纵向拼接多张图片，可统一尺寸与间距",
  mediaingSrcset: "按断点生成响应式图片 srcset 与 sizes 属性",
  mediaingFavicon: "生成各尺寸 favicon 与 PWA 图标并打包下载",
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

  // AI
  aiCodeReview:
    "Let a large model review the code section by section and report defects, readability issues and concrete fixes",
  aiRegex:
    "Describe what you need in plain language and get a working regular expression plus an explanation",
  aiDiagnose:
    "Paste an error message to get the likely cause, a step-by-step investigation path and a fix",
  aiSqlOptimize:
    "Analyse a SQL statement and its plan, then suggest indexes and rewrites",
  aiExplain:
    "Explain code line by line so unfamiliar implementations become easy to follow",
  aiPrompts:
    "Save and reuse prompt templates with categories, search and one-click fill",
  aiTranslate:
    "Multi-engine text translation with automatic language detection and custom endpoints",

  // Encoding
  encodingBaseFamily:
    "Encode and decode the Base16 / 32 / 58 / 62 / 64 / 85 / 91 families side by side",
  encodingHtmlSanitize:
    "Strip dangerous tags, inline scripts and stray styling from rich text while keeping safe content",
  encodingJwtIssue:
    "Issue a JWT from a chosen algorithm and claim set, with custom secrets and expiry",
  encodingCharCode:
    "Inspect a character's ASCII / Unicode code point, UTF-8 bytes and escape forms",
  encodingFix:
    "Detect where mojibake came from and restore readable text in the original encoding",
  encodingDetect:
    "Probe the real encoding of text fragments in batches with confidence and per-segment results",
  encodingSignature:
    "Sign and verify text with HMAC / RSA / SM2 and compare the results",
  encodingQrBatch:
    "Generate QR codes in bulk from a list and export images with custom size and error correction",
  utilityCryptoToolbox:
    "One panel for symmetric / asymmetric encryption, decryption and digest calculation",
  managementHashList:
    "Compute MD5 / SHA1 / SHA256 for a batch of files and export the manifest",

  // String
  stringRegexCodegen:
    "Turn a regular expression into matching code for C#, Java, JavaScript, Python and more",
  stringRegexViz:
    "Render a regex as a structure diagram showing groups, quantifiers and alternation",
  stringFancyText:
    "Convert plain text into circled, script, full-width and other decorative styles",
  stringPinyin:
    "Convert Chinese characters to pinyin (with initials) and between simplified and traditional",
  stringTextDiff:
    "Compare two texts line by line and highlight insertions, deletions and edits",
  stringPatch:
    "Produce a standard unified diff patch and apply it to the target text",
  stringTextStats:
    "Count characters, words, lines and the CJK ratio to keep content within a length budget",
  utilityTextSort:
    "Sort, deduplicate and reverse lines, with case-insensitive and natural ordering",

  // DataFormat
  dataformatGraphql:
    "Format GraphQL queries and schemas with consistent indentation",
  dataformatJsonPath:
    "Extract target nodes from JSON with JSONPath expressions",
  dataformatHtml:
    "Format or minify HTML while keeping the tag structure readable for nesting issues",
  dataformatOpenapi:
    "Parse an OpenAPI document and browse endpoints, parameters and response shapes",
  dataformatSqlDialect:
    "Convert SQL between the MySQL / PostgreSQL / SQL Server / Oracle dialects",
  dataformatCssGradient:
    "Tune linear, radial and conic gradients visually and copy the CSS",
  dataformatCssAnim:
    "Set keyframes and easing to generate ready-to-use animation CSS",
  dataformatEasing:
    "Drag control points to edit a cubic-bezier easing curve and preview the motion",
  dataformatMdToc:
    "Generate an anchor-linked table of contents for a Markdown document",
  dataformatMediaQuery:
    "Generate media query blocks for common device breakpoints",
  dataformatCssLayout:
    "Build Grid / Flex layouts visually and export the CSS",
  dataformatBoxShadow:
    "Tune multi-layer shadows and rounded borders and copy the CSS",
  dataformatHtmlToMd:
    "Convert web HTML to Markdown while keeping headings, lists and links",
  dataformatMdToDocx:
    "Export Markdown directly to a Word document with heading and table styling",
  dataformatToml:
    "Convert between TOML / INI and JSON and validate the key-value syntax",
  dataformatJs:
    "Format or minify JavaScript with configurable indentation and quote style",
  dataformatMarkdown:
    "Write and preview Markdown in a built-in editor with export support",
  dataformatMdTable:
    "Turn tabular data into a Markdown table, or parse one back into data",
  dataformatPdfToolbox:
    "Merge, split and extract pages or text from PDFs locally, without uploading",

  // Converters
  convertersJsonSchema:
    "Generate a JSON Schema from JSON, or validate data against an existing schema",
  convertersYamlFormat:
    "Format or minify YAML and locate indentation and type errors",
  convertersXmlJson:
    "Convert between XML and JSON with configurable attribute and array handling",
  convertersCsvJson:
    "Convert between CSV and JSON with custom delimiters and header handling",
  dataformatJsonDiff:
    "Compare two JSON documents side by side and show only the values that really changed",
  convertersFloat754:
    "Inspect a float's IEEE754 bit pattern, sign bit and rounding error",
  convertersUnitConvert:
    "Convert common units of length, weight, area, temperature, data size and speed",
  convertersTailwind:
    "Convert Tailwind class names to native CSS properties and back",
  convertersCssUnits:
    "Convert between px / rem / em / vw and more with a configurable base size and viewport",
  convertersOpenapiClient:
    "Generate a ready-to-call TypeScript client from an OpenAPI document",
  convertersSchemaForm:
    "Generate form configuration from a JSON Schema for quick structured data entry",
  convertersExcel:
    "Convert Excel to JSON / CSV and back with worksheet and header selection",

  // Utility
  utilityBase64Image:
    "Convert images to Base64 strings and back, with inline preview and copy",
  mediaingImageConvert:
    "Batch convert images between PNG / JPG / WebP / AVIF and other formats",
  utilityDateCalc:
    "Measure the gap between two dates, or work out a target date and working days",
  utilityWorldClock:
    "Compare the current time and UTC offset of several time zones side by side",
  utilityPomodoro:
    "Pomodoro timer with focus / break cycles and reminders",
  utilityCalendar:
    "Calendar facts including Gregorian and lunar dates, week numbers and solar terms",
  utilityPermissionCalc:
    "Convert between octal and symbolic permissions and compute chmod values",
  utilityShortcuts:
    "Quick reference for shortcuts in common developer tools and the system",
  utilityUrlParser:
    "Break a URL into scheme, host, path and query parameters, or assemble one",
  utilityCheatSheet:
    "Language-specific cheat cards for common syntax and APIs",
  utilityScaffold:
    "Generate a project skeleton from a template and download it as a package",
  utilityGitCheat:
    "Quick reference for high-frequency Git commands and scenarios",
  utilityGitCommand:
    "Pick options by scenario and get a correct Git command",
  utilityLintConfig:
    "Generate Prettier / ESLint configuration with a JSON preview",
  utilityViteScaffold:
    "Produce the Vite project init command and directory layout from your choices",
  utilityViteConfig:
    "Generate vite.config snippets including proxy, aliases and build options",
  utilityEnvConfig:
    "Generate .env files and matching type declarations",
  utilityDevConfigGen:
    "Generate .gitignore / .editorconfig and other project convention files",
  utilityDockerCompose:
    "Compose a docker-compose.yml snippet from selected services",
  utilitySmartPaste:
    "Detect the clipboard content type automatically and hand it to the right tool",
  utilityGhActions:
    "Generate GitHub Actions pipelines covering build, test and release",
  utilityK8sYaml:
    "Generate Kubernetes manifests such as Deployment / Service / Ingress",
  utilityWebServerConfig:
    "Generate Nginx / Caddy reverse-proxy and static-site configuration",
  utilityLinuxCheat:
    "Quick reference for common Linux commands and argument combinations",
  utilityPostalCode:
    "Look up postal codes and their administrative region",
  utilityWeather:
    "Live weather for any city, plus the next 24 hours, a 7-day forecast and air quality",
  utilityFontZoom:
    "Preview font rendering and magnify glyph details",
  utilityConnString:
    "Parse the fields of a database connection string, or assemble one from a template",
  utilityVault:
    "Store API keys and tokens encrypted on this machine, grouped by entry",

  // Debugging
  debuggingWhois:
    "Look up a domain's registration details, expiry date and name servers",
  dataformatHttpHeaders:
    "Inspect response headers and flag missing security policies and cache settings",
  debuggingStressTest:
    "Fire concurrent requests at a target and report throughput and latency distribution",
  debuggingCurlConvert:
    "Convert between cURL commands and HTTP request code in many languages",
  debuggingPortScan:
    "Scan a host for open ports and identify the common services behind them",
  debuggingHttpMessage:
    "Parse the structure and fields of a raw HTTP request or response message",
  debuggingDnsQuery:
    "Query DNS records by type, optionally against a specific resolver",
  debuggingIpLookup:
    "Look up an IP's location, carrier and ASN information",
  debuggingWakeOnLan:
    "Send a magic packet to wake devices on the local network",
  debuggingIpCalc:
    "Compute the subnet, usable address range and broadcast address from a mask",
  debuggingWsDebug:
    "Connect to a WebSocket service, exchange messages and inspect frames",
  debuggingHostsEditor:
    "Edit the hosts file and apply it immediately, with profile switching and backups",
  debuggingMockServer:
    "Run a configurable local HTTP mock server with custom routes and responses",
  debuggingSsh:
    "Built-in SSH / SFTP client for running commands and transferring files",
  debuggingSshConfig:
    "Generate ~/.ssh/config host entries including jump hosts and key selection",
  debuggingDbBrowse:
    "Browse table structures and data, run SQL and inspect the results",
  debuggingSqlIn:
    "Turn a list of values into a SQL IN clause or a bulk insert statement",
  debuggingSqlEr:
    "Derive table relationships from DDL and render an ER diagram",
  debuggingRedis:
    "Connect to Redis, inspect keys, run common commands and view replies",
  debuggingA11yColor:
    "Check whether text and background contrast meets the WCAG accessibility standard",

  // Management
  managementBatchRename:
    "Rename files in bulk by rule with regex replacement and a preview step",
  managementHexViewer:
    "View any file as hex bytes and locate byte offsets",
  managementBundleAnalyzer:
    "Break down bundle output by module size to find what makes it big",
  managementLicenses:
    "Summarise the licences of project dependencies and flag incompatible ones",
  managementFileLock:
    "Find the process locking a file and end it to release the handle",
  managementDirectoryDiff:
    "Recursively compare two directories for added, removed and modified files",
  managementDiskUsage:
    "Scan directory sizes and use a tree plus share bars to find the space hogs",
  managementDuplicateFiles:
    "Find duplicate files by content hash and clean up redundant copies in bulk",
  managementFileTime:
    "Batch-adjust file creation, modification and access timestamps",
  managementGitHealth:
    "Check repository health: branches, uncommitted changes and oversized files",
  managementFileWatcher:
    "Watch a directory in real time and summarise created, changed and deleted entries",
  managementGitReview:
    "Review local Git changes file by file and capture review notes",
  managementEventLog:
    "Query Windows event logs, filter by level and source, and export results",
  managementTaskScheduler:
    "Inspect and manage scheduled tasks: enable, disable or run immediately",
  managementWinServices:
    "Enumerate Windows services and scheduled tasks, start, stop and change startup type",
  managementEnvVars:
    "View and edit user / system environment variables with bulk import and export",
  managementRuntimes:
    "List installed .NET / Node / Java and other runtimes on this machine",
  managementWindowSpy:
    "Pick a window to inspect its handle, class, styles and owning process",
  managementScreenAdjust:
    "Adjust whole-screen brightness, contrast, colour temperature and saturation, with saved scenes",
  managementHandles:
    "Inspect the handles and files held by a process to see what locks them",
  managementDepTree:
    "Parse a project's dependency tree and spot version conflicts and redundant references",
  managementSecretScan:
    "Scan code and configuration for keys, tokens and other secrets",
  managementLogTimeline:
    "Merge several log files onto one timeline to reconstruct the order of events",

  // Mediaing
  mediaingGifFrames:
    "Split a GIF into frame images, or assemble images into a GIF",
  mediaingImageCompress:
    "Shrink image file size while keeping visual quality as high as possible",
  mediaingCodeShot:
    "Render code snippets as syntax-highlighted images for sharing",
  mediaingHtmlVideo:
    "Record an HTML animation into a video with configurable resolution, frame rate and encoding",
  mediaingSubtitleTts:
    "Synthesize voice-over audio from SRT subtitles, aligned per cue and mixable into video",
  mediaingVideoLink:
    "Resolve the real direct media URL behind a video page for download or playback",
  mediaingSvgTool:
    "Preview and edit SVG files and inspect paths and nodes",
  mediaingSvgOptimize:
    "Shrink SVG size by removing redundant attributes and editor metadata",
  mediaingSvgSprite:
    "Combine icons into an SVG sprite sheet and generate the referencing code",
  mediaingIdPhoto:
    "Crop to ID photo sizes, replace the background colour and export a compliant photo",
  mediaingImageMask:
    "Blur, mosaic or paint over sensitive areas of an image",
  mediaingNineSlice:
    "Slice an image into nine parts to produce scalable rounded assets",
  mediaingExif:
    "View or strip image EXIF metadata, including capture location",
  mediaingImageSplice:
    "Stitch images horizontally or vertically with unified sizing and gaps",
  mediaingSrcset:
    "Generate responsive srcset and sizes attributes for image breakpoints",
  mediaingFavicon:
    "Produce favicons and PWA icons in every size and download them as a package",
}

export default { zh, en }
