/**
 * settings 页的词条（中文 / English 成对）。
 * 两种语言在同一文件里对照，改的时候不可能漏改一边。
 * 
 *   `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 * 
 * 结构说明：
 * - 顶栏 / 卡片标题 / 分组文案在本文件；
 * - 宿主下发的**数据**（配置段名、供应商 label、探测结果 message、
 *  `appsettings.json` 的实际内容、连接串示例）**不翻译**；
 * - 文件对话框的 filter 拆成「描述」两条 —— 原生 filter 用 `|` 分隔，
 *  而 `|` 又是 vue-i18n 的复数分隔符，只能拆开存、页面再拼回去；
 * - 字面花括号（`{基地址}` / `{地址}`）必须写成 `\\{` `\\}` —— 否则
 *  vue-i18n 会把它当具名占位符解析，非 ASCII 标识符直接抛
 *  `SyntaxError: Invalid token in placeholder`；
 * -  每个词条值都写成**单行** —— `tools/check-i18n-special-chars.cjs`
 *  按行扫描换行符之间的内容，多行写法会漏检特殊字符。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  title: "应用设置",
  bar: {
    configFile: "配置文件：",
    notGenerated: "（尚未生成）",
  },
  card: {
    app: "通用",
    widget: "桌面日历挂件",
    appearance: "外观",
    features: "功能开关",
    tools: "工具路径",
    ai: "AI 模型配置",
    translate: "翻译服务",
    cloud: "云音乐",
    database: "数据库配置",
    versionInfo: "版本与运行环境",
    about: "关于",
  },
  app: {
    autoStart: "开机自启动",
    autoStartDesc: "登录 Windows 后自动启动阿波工具箱（写入当前用户启动项，无需管理员权限）。",
    restoreLastRoute: "启动时恢复上次页面",
    restoreLastRouteDesc: "打开应用时回到上次停留的页面，而不是概览页。",
    minimizeToTray: "关闭按钮最小化到托盘",
    minimizeToTrayDesc: "点右上角关闭时隐藏到通知区域，而不是退出程序。",
    enableDiagnostics: "记录诊断日志",
    enableDiagnosticsDesc:
      "写入启动状态与桥接消息日志，排障时用；关掉可减少磁盘写入。",
    dependencyWebsiteOnly: "缺依赖时只给官网链接",
    dependencyWebsiteOnlyDesc:
      "开启后，缺依赖引导弹窗不再提供「一键安装（winget）」，只保留官网下载页入口；适合企业/离线环境。",
  },
  widget: {
    visible: "在桌面显示挂件",
    visibleDesc:
      "把当天黄历钉在桌面：不置顶、默认鼠标穿透，按住 Ctrl 可拖动或打开右键菜单。",
    preset: "挂件尺寸",
    presetDesc:
      "紧凑只留日期与时间，标准加宜忌与三行小字，完整为 13 项明细；挂件未显示时也会记住档位。",
    presetCompact: "紧凑",
    presetStandard: "标准",
    presetFull: "完整",
    autoShow: "启动时自动显示",
    autoShowDesc:
      "勾选后，下次启动应用时自动把挂件钉回桌面（默认关，需显式开启）。",
    weather: "显示天气",
    weatherDesc:
      "在日期下方显示当前气温、天气与今日高低温；数据来自 Open-Meteo，免 Key，约每 20 分钟更新一次。",
    weatherCity: "天气城市",
    weatherCityDesc:
      "搜索并选择城市（选中即生效，坐标由前端下发，不再二次解析）；占位显示当前城市。",
    weatherCityPlaceholder: "搜索城市，如 上海 / Tokyo",
    weatherCitySaved: "天气城市已设为 {city}",
  },
  appearance: {
    fontSize: "字号 {size}px",
    fontScale: "全局字号",
    fontScaleDesc:
      "三档基准字号（小 13 / 中 14 / 大 16px），全站文字与 Element Plus 组件同步缩放，表格行高随之改变；选择后立即生效并记住。",
    scale: {
      sm: "小",
      md: "中",
      lg: "大",
    },
    density: {
      label: "表格密度",
      desc: "表格行高跟随全局字号，此处再按行内边距微调：紧凑 / 正常 / 宽松；选择后立即生效并记住。",
      compact: "紧凑",
      normal: "正常",
      loose: "宽松",
    },
  },
  features: {
    count: "{count} 项",
    empty: "还没有功能开关",
    placeholder: "新开关名称，如 enableExperimentalTools",
  },
  tools: {
    ffmpegPath: "FFmpeg 路径",
    ffmpegHint: "留空 = 自动探测（exe 同级 → 工作目录 → PATH）",
    ffmpegPlaceholder: "例如 D:\\tools\\ffmpeg.exe",
    adbPath: "ADB 路径",
    adbHint: "留空 = 按 ANDROID_HOME / 常见安装目录自动探测",
    adbPlaceholder: "例如 D:\\Android\\platform-tools\\adb.exe",
    scrcpyPath: "scrcpy 路径",
    ytdlpPath: "yt-dlp 路径",
    ytdlpHint: "视频直链解析用；留空 = 自动探测（PATH → 已知目录）",
    ytdlpPlaceholder: "例如 D:\\tools\\yt-dlp.exe",
    scrcpyHint: "留空 = 先找 ADB 同目录，再走 PATH；投屏时使用",
    scrcpyPlaceholder: "例如 D:\\Android\\scrcpy\\scrcpy.exe",
    /**路径检查：用户还没填就点了检查 */
    pathRequired: "请先填写路径",
    /**路径检查结果（宿主只回 code/词条键） */
    pathValid: "路径有效",
    pathWrongFile: "文件存在，但不是 {expected}（功能调用时可能失败）",
    pathMissing: "文件不存在，请确认路径",
    pathMissingExpected: "文件不存在（应为 {expected} 的完整路径）",
  },
  ai: {
    keyEchoTag: "Key 回显自 appsettings.json",
    providerCount: "{count} 个供应商",
    addProvider: "+ 添加供应商",
    alertTitle:
      "API Key 直接读写 appsettings.json：输入框里就是文件里的原值（默认密文显示，点右侧小眼睛可查看）",
    alertDescription:
      "改完点保存即写回；清空输入框再保存 = 删除该 Key。测试连接走模型列表接口（GET \\{基地址\\}models）。内置供应商的基地址是代码常量，自定义项可改。",
    builtInGroup: "内置供应商",
    customGroup: "自定义供应商",
    customGroupHint: "（基地址与模型名可改，可删除）",
    emptyCustom: "还没有自定义供应商，点右上角「+ 添加供应商」",
    keyPlaceholder: "留空并保存 = 删除该 Key",
    baseUrlFromCode: "（基地址由代码常量提供）",
    baseUrlLabel: "基地址",
    modelLabel: "模型名称",
    modelPlaceholder: "例如 glm-4-plus",
    /**连通性测试结果（宿主只回 messageKey，文案在这里） */
    connected: "已连接（{count} 个模型）",
    connectedNoModels: "已连接（未返回模型列表）",
    requestFailed: "请求失败",
    requestFailedDetail: "请求失败：{msg}",
    timeout: "连接超时（{seconds} 秒）",
  },
  translate: {
    alertTitle:
      "这里配「自定义 API」引擎；微软 / 百度 / 有道 / DeepL 的密钥仍在翻译页的「引擎配置」里填",
    alertDescription:
      "接口地址留空 = 未配置。保存后立即生效（写入 appsettings.json 的 Translator:Api 段）。",
    endpointLabel: "接口地址",
    endpointHint: "POST，接收 JSON 并返回 JSON（格式见下）",
    tokenLabel: "访问令牌",
    tokenHint: "填了才带 Authorization 头",
    tokenPlaceholder: "可留空（服务端不校验时）",
    requestLabel: "请求格式",
    requestHint: "源语言为 auto 时，由你的服务自行检测",
    responseLabel: "响应格式",
    responseHint: "宿主只取 data 字段，取不到即判为失败",
  },
  cloud: {
    apiLabel: "API 接口地址",
    apiHint: "音乐播放器「云音乐」用它搜索歌曲并换直链",
    okResult: "连通：耗时 {latency} ms，返回 {count} 首结果",
    hint: "填写云音乐服务的根地址（不含路径），例如 http://localhost:5050；播放器会请求 \\{地址\\}/api/search?keyword=关键字&page=1",
    err: {
      badUrl:
        "地址格式不对 —— 请填 http:// 或 https:// 开头的地址，如 http://localhost:5050",
      emptyUrl: "请先填写合法地址，如 http://localhost:5050",
    },
  },
  db: {
    currentProvider: "当前生效：{provider}",
    alertTitle:
      "连接串直接读写 appsettings.json 的原值（含明文口令）：不用重新粘贴，改完点保存即写回",
    alertDescription:
      "测试连接用的就是上面这串。清空再保存 = 删掉连接串键（宿主视为未配置）。",
    providerLabel: "数据库类型",
    provider: {
      sqlite: "SQLite（本地文件）",
      mysql: "MySQL / TiDB",
      sqlServer: "SQL Server",
      postgreSql: "PostgreSQL",
    },
    connStringLabel: "连接串",
    problem: {
      notFound:
        "未找到数据库配置：请在 exe 同目录的 {file} 中填写 Database:ConnectionString，或设置环境变量 {env}。",
      readConfigFailed: "读取 {file} 失败：{reason}",
    },
    aiProvider: {
      DeepSeek: "深度求索 DeepSeek",
      GiteeAI: "Gitee AI",
      AliyunAI: "阿里云百炼（千问）",
      Siliconflow: "硅基流动 Siliconflow",
      ZhipuGLM: "智谱 GLM",
      MoonshotKimi: "月之暗面 Kimi",
      MiniMax: "MiniMax",
      VolcDoubao: "字节豆包 Seed",
      TencentTokenPlan: "腾讯云 Token Plan",
      OpenAI: "OpenAI",
      custom: "自定义（OpenAI 兼容）",
    },
    connStringPlaceholder:
      "SQLite：Data Source=D:\\data\\yuandl.db　\\|　MySQL：server=…;Port=…;Database=…;Uid=…;Pwd=…",
    /**连通性测试结果（宿主只回 messageKey） */
    testSucceeded: "连接成功",
  },
  about: {
    author: "作者",
    authorName: "阿波（阿波技术栈）",
    authorDesc:
      "微信公众号「阿波技术栈」后台私信可联系我；问题反馈与功能建议都欢迎。",
    officialAccount: "微信公众号",
    officialAccountAlt: "微信公众号：阿波技术栈",
    version: "应用版本",
    runtime: "运行时",
    os: "操作系统",
    site: "官网",
    siteLink: "yuandl.cn（阿波技术栈）",
    sponsor: "如果这个工具箱对你有帮助，欢迎赞助支持开发：",
    sponsorWechatAlt: "微信赞助",
    sponsorAlipayAlt: "支付宝赞助",
    /**WebView2 运行时版本取不到时显示 */
    unknown: "未知",
    /**浏览器直开时的版本行（无桌面版本号可显示） */
    webBuild: "在线版（浏览器）",
    /**数据边界：浏览器端只有本机 IndexedDB，不跨设备漫游 */
    dataScope: "数据范围",
    dataScopeWeb: "仅本机浏览器，不跨设备同步",
    /**UA 认不出浏览器时显示 */
    browserUnknown: "其他浏览器",
    /**手动检查更新 */
    checkUpdate: "检查更新",
    checkUpdateChecking: "正在检查…",
    checkUpdateFailed: "检查失败：{msg}",
    checkUpdateNoUpdate: "已是最新版本（v{version}）",
    checkUpdateFound: "发现新版本 v{version}（当前 v{current}）",
    checkUpdateGo: "前往下载",
    updateInstall: "一键升级",
    updateDownloading: "正在下载 {percent}%",
    updatePreparing: "正在解压校验…",
    updateInstallDone: "升级完成，应用即将重启…",
    updateInstallFailed: "升级失败：{msg}",
  },
  footer: {
    mergeHint: "保存会按键合并写入现有文件",
    createHint: "文件尚不存在，保存后会新建",
  },
  dialog: {
    addProviderTitle: "添加供应商",
    templateLabel: "预置模板",
    templatePlaceholder: "选一个快速填充（也可直接手填）",
    templateExists: "{name}（已存在，将覆盖）",
    providerNameLabel: "供应商名称",
    providerNamePlaceholder: "如 ZhipuGLM（同时作为配置文件里的键）",
    baseUrlLabel: "基地址",
    baseUrlPlaceholder:
      "OpenAI 兼容端点，如 https://open.bigmodel.cn/api/paas/v4/",
    modelLabel: "模型名称",
    modelPlaceholder: "如 glm-4-plus",
    apiKeyPlaceholder: "可留空，之后再填",
    pickFfmpeg: "选择 ffmpeg.exe",
    pickYtdlp: "选择 yt-dlp.exe",
    pickAdb: "选择 adb.exe",
    pickScrcpy: "选择 scrcpy.exe",
  },
  status: {
    configured: "已配置",
    notConfigured: "未配置",
    connected: "连通",
    failed: "失败",
  },
  btn: {
    expandAll: "全部展开",
    collapseAll: "全部收起",
    copyPath: "复制路径",
    openFolder: "打开所在目录",
    refresh: "刷新",
    remove: "移除",
    add: "添加",
    browse: "浏览",
    testConnect: "测试连接",
    delete: "删除",
    discard: "放弃更改",
    save: "保存",
    cancel: "取消",
  },
  msg: {
    saveCollapseFailed: "保存卡片折叠状态失败：{msg}",
    loadFailed: "读取设置失败：{msg}",
    saveFailed: "保存设置失败：{msg}",
    hostUnavailable: "宿主桥接不可用，设置需要桌面宿主",
    fileDialogUnavailable: "文件对话框需要桌面宿主",
    noWritableSection: "没有可写入的配置段",
    saved: "设置已保存（{sections}）",
    pickFailed: "选择失败：{msg}",
    checkFailed: "校验失败：{msg}",
    cloudBaseUrlRequired: "请先填写接口地址",
    providerNameRequired: "请填写供应商名称（同时作为配置文件里的键）",
    providerBaseUrlRequired:
      "请填写基地址（OpenAI 兼容端点，如 https://open.bigmodel.cn/api/paas/v4/）",
    providerSaved: "供应商「{name}」已保存",
    providerSaveFailed: "保存失败：{msg}",
    removeProviderConfirm:
      "删除供应商「{label}」会同时清除它的 API Key，确定继续？",
    removeProviderTitle: "删除供应商",
    providerRemoved: "已删除「{name}」",
    removeFailed: "删除失败：{msg}",
    connStringRequired:
      "请先填写连接串（已保存的连接串出于安全不回读，测试需要完整串）",
    flagNameRequired: "请输入开关名称",
    flagExists: "该开关已存在",
    openFailed: "打开失败：{msg}",
    pathCopied: "路径已复制",
    copyFailed: "复制失败",
  },
  /**宿主失败回推的模板文案（宿主只回 messageKey + 参数） */
  errors: {
    contentEmpty: "配置内容不能为空",
    patchNotObject: "配置补丁必须是 JSON 对象",
    openFailed: "打开失败：{detail}",
    providerNameRequired: "供应商名称不能为空",
    baseAddressRequired: "基地址不能为空",
    connectionStringRequired: "连接字符串不能为空",
    unknownProvider: "未知的供应商：{provider}",
    noBaseAddress: "供应商 {provider} 尚未配置基地址",
    noApiKeyForProvider: "供应商 {provider} 尚未配置 API Key",
    unsupportedDb: "不支持的数据库类型：{provider}",
    aboutFailed: "读取关于信息失败：{detail}",
    unknownTool: "未知的工具类型：{kind}",
  },
  filter: {
    progDesc: "{kind} 程序",
    allDesc: "所有文件",
  },
} as const;

const en: PageMessages<typeof zh> = {
  title: "Application settings",
  bar: {
    configFile: "Config file: ",
    notGenerated: "(not generated yet)",
  },
  card: {
    app: "General",
    widget: "Desktop calendar widget",
    appearance: "Appearance",
    features: "Feature flags",
    tools: "Tool paths",
    ai: "AI model configuration",
    translate: "Translation service",
      cloud: "Cloud music",
      database: "Database configuration",
      versionInfo: "Version & environment",
      about: "About",
    },
  app: {
    autoStart: "Launch at Windows startup",
    autoStartDesc:
      "Start AboKit automatically after signing in to Windows (adds a per-user startup entry, no admin rights required).",
    restoreLastRoute: "Restore the last page on startup",
    restoreLastRouteDesc:
      "Reopen the page you left off on instead of the overview page.",
    minimizeToTray: "Minimize to the tray when closing",
    minimizeToTrayDesc:
      "Closing from the top-right corner hides the app to the notification area instead of quitting.",
    enableDiagnostics: "Record diagnostic logs",
    enableDiagnosticsDesc:
      "Writes startup state and bridge message logs — useful when troubleshooting; turning it off reduces disk writes.",
    dependencyWebsiteOnly: "Official website links only for missing dependencies",
    dependencyWebsiteOnlyDesc:
      "When enabled, the missing-dependency dialog hides \"Install via winget\" and keeps only the official download page link; suitable for corporate/offline machines.",
  },
  widget: {
    visible: "Show the widget on the desktop",
    visibleDesc:
      "Pins today's almanac card to the desktop: never on top and click-through by default; hold Ctrl to drag it or open its context menu.",
    preset: "Widget size",
    presetDesc:
      "Compact shows only the date and time, Standard adds suitability and three info lines, Full shows all 13 fields; the choice is remembered even while the widget is hidden.",
    presetCompact: "Compact",
    presetStandard: "Standard",
    presetFull: "Full",
    autoShow: "Show automatically on startup",
    autoShowDesc:
      "When enabled, the widget is pinned back to the desktop automatically the next time the app starts (off by default).",
    weather: "Show weather",
    weatherDesc:
      "Shows the current temperature, condition and today's high/low under the date; data comes from Open-Meteo (no API key) and refreshes about every 20 minutes.",
    weatherCity: "Weather city",
    weatherCityDesc:
      "Search and pick a city (applied on selection with coordinates sent from here — no re-geocoding); the placeholder shows the current city.",
    weatherCityPlaceholder: "Search a city, e.g. Shanghai / Tokyo",
    weatherCitySaved: "Weather city set to {city}",
  },
  appearance: {
    fontSize: "Font size {size}px",
    fontScale: "Global font size",
    fontScaleDesc:
      "Three base sizes (Small 13 / Medium 14 / Large 16px); all text and Element Plus components scale together, table row heights follow. The choice applies immediately and is remembered.",
    scale: {
      sm: "Small",
      md: "Medium",
      lg: "Large",
    },
    density: {
      label: "Table density",
      desc: "Table row heights follow the global font size; fine-tune cell padding here: Compact / Normal / Loose. Applies immediately and is remembered.",
      compact: "Compact",
      normal: "Normal",
      loose: "Loose",
    },
  },
  features: {
    count: "{count} items",
    empty: "No feature flags yet",
    placeholder: "New flag name, e.g. enableExperimentalTools",
  },
  tools: {
    ffmpegPath: "FFmpeg path",
    ffmpegHint:
      "Leave empty to auto-detect (next to the exe → working directory → PATH)",
    ffmpegPlaceholder: "e.g. D:\\tools\\ffmpeg.exe",
    adbPath: "ADB path",
    adbHint:
      "Leave empty to auto-detect via ANDROID_HOME / common install folders",
    adbPlaceholder: "e.g. D:\\Android\\platform-tools\\adb.exe",
    scrcpyPath: "scrcpy path",
    ytdlpPath: "yt-dlp path",
    ytdlpHint: "Used by Video Link Parser; empty = auto-detect (PATH → known dirs)",
    ytdlpPlaceholder: "e.g. D:\\tools\\yt-dlp.exe",
    scrcpyHint:
      "Leave empty to look next to ADB first, then PATH; used when casting",
    scrcpyPlaceholder: "e.g. D:\\Android\\scrcpy\\scrcpy.exe",
    pathRequired: "Enter a path first",
    pathValid: "The path is valid",
    pathWrongFile: "The file exists, but it is not {expected} (calls may fail)",
    pathMissing: "The file does not exist, please check the path",
    pathMissingExpected:
      "The file does not exist (it should be the full path to {expected})",
  },
  ai: {
    keyEchoTag: "Keys are read back from appsettings.json",
    providerCount: "{count} providers",
    addProvider: "+ Add provider",
    alertTitle:
      "API keys are read from and written to appsettings.json directly: the input box holds the real value stored in the file (masked by default — click the eye icon on the right to reveal it)",
    alertDescription:
      "Save to write it back; clearing the box and saving again deletes the key. The connection test uses the model list endpoint (GET \\{baseUrl\\}models). Built-in providers take their base URL from a code constant; custom ones can be changed.",
    builtInGroup: "Built-in providers",
    customGroup: "Custom providers",
    customGroupHint:
      "(base URL and model name can be changed; the entry can be deleted)",
    emptyCustom:
      "No custom providers yet — use “+ Add provider” at the top right",
    keyPlaceholder: "Leave empty and save = delete this key",
    baseUrlFromCode: "(base URL comes from a code constant)",
    baseUrlLabel: "Base URL",
    modelLabel: "Model name",
    modelPlaceholder: "e.g. glm-4-plus",
    connected: "Connected ({count} models)",
    connectedNoModels: "Connected (no model list returned)",
    requestFailed: "The request failed",
    requestFailedDetail: "The request failed: {msg}",
    timeout: "Connection timed out ({seconds} seconds)",
  },
  translate: {
    alertTitle:
      "Configures the custom API engine; Microsoft / Baidu / Youdao / DeepL keys stay in the translate page's Engine Config",
    alertDescription:
      "An empty endpoint means not configured. Changes apply immediately (stored in Translator:Api of appsettings.json).",
    endpointLabel: "Endpoint",
    endpointHint: "POST, JSON in and JSON out (format below)",
    tokenLabel: "Access token",
    tokenHint: "Sent as an Authorization header when set",
    tokenPlaceholder: "Optional (when the service does not require it)",
    requestLabel: "Request format",
    requestHint: "With source language auto, your service detects it",
    responseLabel: "Response format",
    responseHint: "Only the data field is read; missing it counts as a failure",
  },
  cloud: {
    apiLabel: "API address",
    apiHint:
      "The music player uses it to search for songs and resolve direct links",
    okResult: "Connected: took {latency} ms, {count} results",
    hint: "Enter the root address of the cloud music service (no path), e.g. http://localhost:5050; the player requests \\{address\\}/api/search?keyword=keyword&page=1",
    err: {
      badUrl:
        "The address format is wrong — use an address starting with http:// or https://, e.g. http://localhost:5050",
      emptyUrl: "Enter a valid address first, e.g. http://localhost:5050",
    },
  },
  db: {
    currentProvider: "In effect: {provider}",
    alertTitle:
      "The connection string is read from and written to appsettings.json as-is (plain-text password included): no need to paste it again, save to write it back",
    alertDescription:
      "The connection test uses exactly the string above. Clearing it and saving again removes the connection string key (the host then treats the database as unconfigured).",
    providerLabel: "Database type",
    provider: {
      sqlite: "SQLite (local file)",
      mysql: "MySQL / TiDB",
      sqlServer: "SQL Server",
      postgreSql: "PostgreSQL",
    },
    connStringLabel: "Connection string",
    problem: {
      notFound:
        "No database configuration was found: fill in Database:ConnectionString in {file} next to the exe, or set the {env} environment variable.",
      readConfigFailed: "Failed to read {file}: {reason}",
    },
    aiProvider: {
      DeepSeek: "DeepSeek",
      GiteeAI: "Gitee AI",
      AliyunAI: "Aliyun Bailian (Qwen)",
      Siliconflow: "Siliconflow",
      ZhipuGLM: "Zhipu GLM",
      MoonshotKimi: "Moonshot Kimi",
      MiniMax: "MiniMax",
      VolcDoubao: "Volcengine Doubao Seed",
      TencentTokenPlan: "Tencent Cloud Token Plan",
      OpenAI: "OpenAI",
      custom: "Custom (OpenAI compatible)",
    },
    connStringPlaceholder:
      "SQLite: Data Source=D:\\data\\yuandl.db \\| MySQL: server=…;Port=…;Database=…;Uid=…;Pwd=…",
    /**连通性测试结果（宿主只回 messageKey） */
    testSucceeded: "Connected",
  },
  about: {
    author: "Author",
    authorName: "Abo (Abo Tech Stack)",
    authorDesc:
      "Reach me via the WeChat Official Account 「阿波技术栈」; bug reports and feature suggestions are welcome.",
    officialAccount: "WeChat Official Account",
    officialAccountAlt: "WeChat Official Account: 阿波技术栈",
    version: "Application version",
    runtime: "Runtime",
    os: "Operating system",
    site: "Website",
    siteLink: "yuandl.cn (Abo Tech Stack)",
    sponsor:
      "If this toolbox helps you, feel free to sponsor further development:",
    sponsorWechatAlt: "Sponsor via WeChat",
    sponsorAlipayAlt: "Sponsor via Alipay",
    unknown: "Unknown",
    /**Version row when opened directly in a browser (no desktop version to show) */
    webBuild: "Online build (browser)",
    /**Data boundary: the browser build only has local IndexedDB */
    dataScope: "Data scope",
    dataScopeWeb: "This browser only — no cross-device sync",
    /**Shown when the UA cannot be recognised */
    browserUnknown: "Other browser",
    /**Manual update check */
    checkUpdate: "Check for updates",
    checkUpdateChecking: "Checking…",
    checkUpdateFailed: "Check failed: {msg}",
    checkUpdateNoUpdate: "You are up to date (v{version})",
    checkUpdateFound: "New version v{version} available (current v{current})",
    checkUpdateGo: "Open release page",
    updateInstall: "Install update",
    updateDownloading: "Downloading {percent}%",
    updatePreparing: "Extracting and verifying…",
    updateInstallDone: "Update installed, restarting…",
    updateInstallFailed: "Update failed: {msg}",
  },
  footer: {
    mergeHint: "Saving merges the changed keys into the existing file",
    createHint: "The file does not exist yet — saving will create it",
  },
  dialog: {
    addProviderTitle: "Add provider",
    templateLabel: "Preset template",
    templatePlaceholder:
      "Pick one to fill the form quickly (or type everything by hand)",
    templateExists: "{name} (already exists, it will be overwritten)",
    providerNameLabel: "Provider name",
    providerNamePlaceholder:
      "e.g. ZhipuGLM (also used as the key in the config file)",
    baseUrlLabel: "Base URL",
    baseUrlPlaceholder:
      "OpenAI-compatible endpoint, e.g. https://open.bigmodel.cn/api/paas/v4/",
    modelLabel: "Model name",
    modelPlaceholder: "e.g. glm-4-plus",
    apiKeyPlaceholder: "May be left empty and filled in later",
    pickFfmpeg: "Choose ffmpeg.exe",
    pickYtdlp: "Choose yt-dlp.exe",
    pickAdb: "Choose adb.exe",
    pickScrcpy: "Choose scrcpy.exe",
  },
  status: {
    configured: "Configured",
    notConfigured: "Not configured",
    connected: "Connected",
    failed: "Failed",
  },
  btn: {
    expandAll: "Expand all",
    collapseAll: "Collapse all",
    copyPath: "Copy path",
    openFolder: "Open containing folder",
    refresh: "Refresh",
    remove: "Remove",
    add: "Add",
    browse: "Browse",
    testConnect: "Test connection",
    delete: "Delete",
    discard: "Discard changes",
    save: "Save",
    cancel: "Cancel",
  },
  msg: {
    saveCollapseFailed: "Failed to save the collapsed card state: {msg}",
    loadFailed: "Failed to load the settings: {msg}",
    saveFailed: "Failed to save the settings: {msg}",
    hostUnavailable:
      "The host bridge is unavailable — settings need the desktop host",
    fileDialogUnavailable: "The file dialog needs the desktop host",
    noWritableSection: "No writable configuration section",
    saved: "Settings saved ({sections})",
    pickFailed: "Selection failed: {msg}",
    checkFailed: "Validation failed: {msg}",
    cloudBaseUrlRequired: "Please fill in the API address first",
    providerNameRequired:
      "Please fill in the provider name (it is also used as the key in the config file)",
    providerBaseUrlRequired:
      "Please fill in the base URL (an OpenAI-compatible endpoint, e.g. https://open.bigmodel.cn/api/paas/v4/)",
    providerSaved: "Provider “{name}” saved",
    providerSaveFailed: "Failed to save: {msg}",
    removeProviderConfirm:
      "Deleting the provider “{label}” also clears its API key. Continue?",
    removeProviderTitle: "Delete provider",
    providerRemoved: "Deleted “{name}”",
    removeFailed: "Failed to delete: {msg}",
    connStringRequired:
      "Please fill in the connection string first (saved connection strings are not read back for security, testing needs the full string)",
    flagNameRequired: "Please enter a flag name",
    flagExists: "This flag already exists",
    openFailed: "Failed to open: {msg}",
    pathCopied: "Path copied",
    copyFailed: "Copy failed",
  },
  /**宿主失败回推的模板文案（宿主只回 messageKey + 参数） */
  errors: {
    contentEmpty: "The configuration content cannot be empty",
    patchNotObject: "The configuration patch must be a JSON object",
    openFailed: "Failed to open: {detail}",
    providerNameRequired: "The provider name cannot be empty",
    baseAddressRequired: "The base address cannot be empty",
    connectionStringRequired: "The connection string cannot be empty",
    unknownProvider: "Unknown provider: {provider}",
    noBaseAddress: "No base address is configured for provider {provider}",
    noApiKeyForProvider: "No API key is configured for provider {provider}",
    unsupportedDb: "Unsupported database type: {provider}",
    aboutFailed: "Failed to read the about information: {detail}",
    unknownTool: "Unknown tool type: {kind}",
  },
  filter: {
    progDesc: "{kind} program",
    allDesc: "All files",
  },
};

export default { zh, en };

