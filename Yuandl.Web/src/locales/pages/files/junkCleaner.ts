/**
 * junkCleaner 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 类别分组标签（浏览器 / 开发工具 …）是**界面文案**，在本文件；
 * - 宿主下发的命令名、明细路径、扫描日志是**数据**，不翻译；
 * - `status.*` 是状态栏文案，用 key + params 结构存，切换语言时自动重算。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  tabFile: "文件清理",
  tabRegistry: "注册表清理",
  hintFile: "选择清理类别后一键扫描，再确认清理——全部本机执行",
  hintRegistry: "注册表清理默认扫描全部类别，勾选扫描结果后执行清理",

  groups: {
    browser: "浏览器",
    dev: "开发工具",
    app: "应用缓存",
    report: "日志与报告",
    cache: "系统缓存",
    misc: "系统清理",
    registry: "注册表",
  },

  commands: {
    // —— 文件清理：系统标准可再生成缓存 ——
    userTemp: { name: "用户临时文件", desc: "清理当前用户临时目录" },
    systemTemp: { name: "系统临时文件", desc: "清理系统临时目录" },
    windowsUpdateCache: {
      name: "Windows 更新缓存",
      desc: "清理 Windows 更新下载缓存",
    },
    deliveryOptimizationCache: {
      name: "交付优化缓存",
      desc: "清理 Windows 交付优化缓存",
    },
    directxShaderCache: {
      name: "DirectX 着色器缓存",
      desc: "清理 DirectX 着色器缓存",
    },
    nvidiaShaderCache: {
      name: "NVIDIA 着色器缓存",
      desc: "清理 NVIDIA DX 着色器缓存",
    },
    nvidiaGlShaderCache: {
      name: "NVIDIA GL 着色器缓存",
      desc: "清理 NVIDIA GL 着色器缓存",
    },
    systemLogs: { name: "系统日志", desc: "清理 Windows 日志文件" },
    errorReports: { name: "错误报告", desc: "清理 Windows 错误报告" },
    bsodMinidump: { name: "蓝屏小转储", desc: "清理蓝屏转储文件" },
    appCrashDumps: { name: "应用崩溃转储", desc: "清理应用崩溃转储文件" },
    defenderScanHistory: {
      name: "Defender 扫描历史",
      desc: "清理 Windows Defender 扫描历史",
    },
    memoryDump: { name: "内存转储", desc: "清理内存转储文件" },
    thumbnailCache: {
      name: "缩略图缓存",
      desc: "清理 Windows 缩略图缓存文件",
    },
    iconCache: {
      name: "图标缓存",
      desc: "清理图标缓存文件（删除后需重启资源管理器生效）",
    },
    fontCache: {
      name: "字体缓存",
      desc: "清理字体缓存（需停 FontCache 服务）",
    },

    // —— 文件清理：浏览器 ——
    chromeCache: { name: "Chrome 缓存", desc: "清理 Chrome 缓存" },
    edgeCache: { name: "Edge 缓存", desc: "清理 Edge 缓存" },
    firefoxCache: { name: "Firefox 缓存", desc: "清理 Firefox 缓存" },
    operaCache: { name: "Opera 缓存", desc: "清理 Opera 缓存" },
    braveCache: { name: "Brave 缓存", desc: "清理 Brave 缓存" },
    vivaldiCache: { name: "Vivaldi 缓存", desc: "清理 Vivaldi 缓存" },
    legacyIeCache: { name: "旧 IE 缓存", desc: "清理 IE/Edge 旧缓存" },

    // —— 文件清理：应用缓存 ——
    feishuCache: { name: "飞书缓存", desc: "清理飞书浏览器内核缓存" },
    discordCache: { name: "Discord 缓存", desc: "清理 Discord 缓存" },
    slackCache: { name: "Slack 缓存", desc: "清理 Slack 缓存" },
    obsidianCache: { name: "Obsidian 缓存", desc: "清理 Obsidian 缓存" },
    rdpCache: { name: "远程桌面缓存", desc: "清理远程桌面缓存" },
    storeAppCache: {
      name: "应用商店缓存",
      desc: "清理 Windows 应用商店应用缓存",
    },

    // —— 文件清理：开发工具 ——
    nugetCache: { name: "NuGet 包缓存", desc: "清理 NuGet 包缓存" },
    gradleCache: { name: "Gradle 构建缓存", desc: "清理 Gradle 构建缓存" },
    npmCache: { name: "npm 包缓存", desc: "清理 npm 缓存" },
    yarnCache: { name: "yarn 缓存", desc: "清理 yarn 缓存" },
    pipCache: { name: "pip 缓存", desc: "清理 pip 缓存" },
    pnpmCache: { name: "pnpm 包缓存", desc: "清理 pnpm 包缓存" },
    appShellCache: { name: "app_shell 缓存", desc: "清理 app_shell 缓存" },
    azureFunctionsTools: {
      name: "Azure Functions 工具",
      desc: "清理 Azure Functions 工具缓存",
    },
    jetbrainsCache: {
      name: "JetBrains 缓存",
      desc: "清理 JetBrains 各产品的索引与缓存",
    },
    traeCnCache: { name: "Trae CN 缓存", desc: "清理 Trae CN 缓存" },
    traeCache: { name: "Trae 缓存", desc: "清理 Trae 缓存" },
    vscodeCache: { name: "VS Code 缓存", desc: "清理 VS Code 缓存" },
    goModuleCache: { name: "Go 模块缓存", desc: "清理 Go 模块缓存" },
    cargoCache: { name: "Cargo 缓存", desc: "清理 Rust Cargo 缓存" },
    condaCache: { name: "Conda 包缓存", desc: "清理 Conda 包缓存" },
    aspnetTempFiles: {
      name: "ASP.NET 临时文件",
      desc: "清理 .NET Framework 的 ASP.NET 临时文件",
    },
    mavenCache: {
      name: "Maven 依赖缓存",
      desc: "清理 Maven 本地依赖仓库（删除后需重新下载）",
    },

    // —— 文件清理：日志与报告 ——
    systemLogFiles: { name: "系统日志", desc: "清理系统日志文件" },
    werQueue: { name: "WER 报告队列", desc: "清理错误报告队列" },
    windowsRootLogs: {
      name: "Windows 根目录日志",
      desc: "清理 Windows 根目录日志文件",
    },
    windowsDebugLogs: {
      name: "Windows 调试日志",
      desc: "清理 Windows 调试日志",
    },
    liveKernelReports: { name: "内核实时报告", desc: "清理内核实时报告" },
    cbsLogs: { name: "CBS 组件日志", desc: "清理组件服务日志" },
    updateDataLogs: {
      name: "更新数据日志",
      desc: "清理 Windows 更新数据日志",
    },
    deviceSetupLogs: { name: "设备安装日志", desc: "清理设备安装日志" },
    eventLogs: {
      name: "事件日志",
      desc: "清理 Windows 事件日志（系统占用，可能部分失败）",
    },
    chkdskFragments: {
      name: "Chkdsk 文件碎片",
      desc: "清理磁盘检查产生的文件碎片",
    },

    // —— 文件清理：系统缓存 ——
    certificateCache: { name: "证书缓存", desc: "清理证书吊销列表缓存" },
    prefetchFiles: {
      name: "预取文件",
      desc: "清理 Windows 预取文件（清理后首次启动略慢）",
    },
    patchCache: {
      name: "补丁缓存",
      desc: "清理 Windows Installer 补丁缓存（可能影响卸载修复）",
    },
    wechatCache: {
      name: "微信缓存",
      desc: "清理微信缓存（不含聊天记录）",
    },
    qqCache: { name: "QQ 缓存", desc: "清理 QQ 缓存" },
    otherCache: { name: "其他缓存", desc: "清理 AppData 下未归类的缓存" },

    // —— 文件清理：系统清理（含需确认项） ——
    systemAccountTemp: {
      name: "系统账户临时文件",
      desc: "清理系统账户临时目录",
    },
    recentDocuments: {
      name: "最近打开文档",
      desc: "清理最近使用的文档记录",
    },
    clipboardData: { name: "剪贴板数据", desc: "清理剪贴板历史数据" },
    recycleBin: { name: "回收站", desc: "清空回收站（不可恢复）" },
    restorePoints: {
      name: "系统还原点",
      desc: "删除全部系统还原点（不可恢复）",
    },
    windowsOld: {
      name: "Windows.old",
      desc: "清理旧的 Windows 安装文件（不可恢复）",
    },
    hibernation: {
      name: "休眠文件",
      desc: "关闭休眠并删除 hiberfil.sys",
    },

    // —— 注册表清理 ——
    invalidUninstallEntries: {
      name: "无效的软件卸载条目",
      desc: "扫描无效的软件卸载条目",
    },
    invalidFileAssociations: {
      name: "无效的文件关联",
      desc: "扫描无效的文件关联",
    },
    invalidComEntries: { name: "无效的COM组件", desc: "扫描无效的COM组件" },
    invalidStartupEntries: {
      name: "无效的启动项",
      desc: "扫描无效的启动项",
    },
    invalidClassEntries: { name: "无效的类注册", desc: "扫描无效的类注册" },
    invalidSharedDlls: {
      name: "共享DLL残留",
      desc: "扫描无效的共享DLL残留",
    },
    invalidAppPaths: {
      name: "无效的应用程序路径",
      desc: "扫描无效的应用程序路径",
    },
    invalidMuiCache: { name: "无效的MUI缓存", desc: "扫描无效的MUI缓存" },
    invalidHelpFiles: {
      name: "无效的帮助文件",
      desc: "扫描无效的帮助文件",
    },
    invalidFonts: { name: "无效的字体注册", desc: "扫描无效的字体注册" },
  },

  log: {
    scanStart: "开始扫描：{name}",
    scanDone: "完成扫描：{name}（{count} 项）",
    scanDoneSize: "完成扫描：{name}（{count} 项，共 {size}）",
    cleanStart: "开始清理：{name}",
    cleanDone: "完成清理：{name}",
    cleanDoneSize: "完成清理：{name}（释放 {size}）",
    cleanNoSelection: "无选中项可清理：{name}",
    cleanFailed: "清理失败：{name} - {detail}",
    cleanPartial: "部分完成：{name}（成功 {deleted} 项，失败 {failed} 项）",
    restorePointsFailed: "删除系统还原点失败：{detail}",
    hibernateFailed: "关闭休眠失败：{detail}",
    windowsOldFailed: "删除 Windows.old 失败：{detail}",
    recycleBinFailed: "清空回收站失败：{detail}",
    scanError: "扫描错误：{detail}",
    cleanError: "清理错误：{detail}",
  },

  categoriesTitle: "清理类别（{selected}/{total}）",
  /** 任务注册名：关闭标签页前的确认框里展示 */
  taskRunning: "垃圾扫描 / 清理进行中",
  toggleAll: "全选/反选",
  searchPlaceholder: "搜索清理类别…",
  btnOneClickScan: "一键扫描",
  btnOpenBackup: "打开备份目录",
  statSelected: "已选类别",
  statAll: "全部类别",
  statCoverage: "覆盖范围",
  heroTip:
    "扫描不会删除任何文件；扫描完成后可逐项勾选确认，清理前还会再次确认。",
  viewLastScan: "查看上次扫描结果（{count} 类 / {size}）",

  status: {
    ready: "准备就绪",
    scanning: "正在扫描...",
    cleaning: "正在清理...",
    stopping: "正在停止...",
    scanStopped: "扫描已停止",
    scanDone: "扫描完成，共发现可清理垃圾 {size}",
    cleanStopped: "清理已停止",
    cleanDone: "清理完成：成功 {success} 项，失败 {failed} 项",
  },

  msg: {
    loadFailed: "加载清理类别失败：{msg}",
    waitTaskEnd: "请先等待当前任务结束",
    bridgeUnavailable: "宿主桥接不可用",
    selectScanOptions: "请先选择要扫描的清理选项",
    scanFailed: "扫描失败：{msg}",
    selectCleanOptions: "请先选择要执行的清理选项",
    cleanFailed: "清理失败：{msg}",
    locateFailed: "定位失败：{msg}",
    operationFailed: "操作失败：{msg}",
  },

  cleanConfirmBody:
    "即将清理 {categories} 个类别、共 {items} 项（约 {size}），清理后不可恢复。是否继续？",
  cleanConfirmTitle: "确认清理",
  btnStartClean: "开始清理",
  btnCancel: "取消",

  runCleaning: "正在清理",
  runScanning: "正在扫描",
  btnStop: "停止",
  cardCleanLog: "清理动态",
  cardScanLog: "扫描动态",
  foundSummary: "已发现 {count} 类 / {size}",
  logWaiting: "等待宿主输出…",
  itemCount: "{count} 项",

  scanResultTitle: "扫描结果（{count} 类 / {items} 项）",
  btnRescan: "重新扫描",
  groupMeta: "{size} · {count} 类",
  barTitle: "{label}：{size}",
  totalLabel: "可清理总量 · {items} 项",
  sensitiveAlert: "{name}（{size}）含个人信息或近期数据，请确认后再清理",
  detailMore: "仅显示前 {shown} 条（共 {total} 条，全选/勾选仍作用于全部）",

  doneTitle: "清理完成",
  doneSub: "已清理 {size} · 成功 {success} 项",
  doneSubFailed: " · 失败 {failed} 项",
  btnScanAgain: "再扫一次",
  btnViewKept: "查看保留项（{count} 类）",
  btnExportReport: "导出报告",
  remainingTitle: "未清理项（{count} 类，通常为被占用或新产生）",
  emptyAllClean: "全部清理干净，没有残留项",

  btnScanJunk: "扫描垃圾",
  btnBack: "返回",
  btnStartCleanWith: "开始清理（已选 {size} / {items} 项）",

  report: {
    title: "垃圾清理报告  {date}",
    tab: "页签：{tab}",
    cleanedSize: "清理量：{size}",
    summary: "成功：{success} 项    失败：{failed} 项",
    detailsTitle: "—— 各类别明细 ——",
    categoryLine: "  {name}：保留 {count} 项 / {size}",
    fileName: "清理报告_{timestamp}.txt",
  },
  errors: {
    unknownTab: "未知的清理页签：{tab}",
  },
} as const;

const en: PageMessages<typeof zh> = {
  tabFile: "File cleanup",
  tabRegistry: "Registry cleanup",
  hintFile:
    "Pick the cleanup categories, scan with one click, then confirm the cleanup — everything runs on this machine",
  hintRegistry:
    "Registry cleanup scans every category by default; tick the scan results before running the cleanup",

  groups: {
    browser: "Browsers",
    dev: "Developer tools",
    app: "App caches",
    report: "Logs and reports",
    cache: "System cache",
    misc: "System cleanup",
    registry: "Registry",
  },

  commands: {
    // —— File cleanup: standard regenerable system cache ——
    userTemp: {
      name: "User temp files",
      desc: "Clean the current user temp folder",
    },
    systemTemp: {
      name: "System temp files",
      desc: "Clean the system temp folder",
    },
    windowsUpdateCache: {
      name: "Windows Update cache",
      desc: "Clean the Windows Update download cache",
    },
    deliveryOptimizationCache: {
      name: "Delivery Optimization cache",
      desc: "Clean the Delivery Optimization cache",
    },
    directxShaderCache: {
      name: "DirectX shader cache",
      desc: "Clean the DirectX shader cache",
    },
    nvidiaShaderCache: {
      name: "NVIDIA shader cache",
      desc: "Clean the NVIDIA DX shader cache",
    },
    nvidiaGlShaderCache: {
      name: "NVIDIA GL shader cache",
      desc: "Clean the NVIDIA GL shader cache",
    },
    systemLogs: {
      name: "System logs (Windows\\Logs)",
      desc: "Clean the Windows log files",
    },
    errorReports: {
      name: "Error reports",
      desc: "Clean the Windows error reports",
    },
    bsodMinidump: {
      name: "Blue screen minidumps",
      desc: "Clean the blue screen dump files",
    },
    appCrashDumps: {
      name: "Application crash dumps",
      desc: "Clean the application crash dump files",
    },
    defenderScanHistory: {
      name: "Defender scan history",
      desc: "Clean the Windows Defender scan history",
    },
    memoryDump: { name: "Memory dump", desc: "Clean the memory dump files" },
    thumbnailCache: {
      name: "Thumbnail cache",
      desc: "Clean the Windows thumbnail cache files",
    },
    iconCache: {
      name: "Icon cache",
      desc: "Clean the icon cache files (restart Explorer for the change to take effect)",
    },
    fontCache: {
      name: "Font cache",
      desc: "Clean the font caches (requires stopping the FontCache service)",
    },

    // —— File cleanup: browsers ——
    chromeCache: { name: "Chrome cache", desc: "Clean the Chrome cache" },
    edgeCache: { name: "Edge cache", desc: "Clean the Edge cache" },
    firefoxCache: { name: "Firefox cache", desc: "Clean the Firefox cache" },
    operaCache: { name: "Opera cache", desc: "Clean the Opera cache" },
    braveCache: { name: "Brave cache", desc: "Clean the Brave cache" },
    vivaldiCache: { name: "Vivaldi cache", desc: "Clean the Vivaldi cache" },
    legacyIeCache: {
      name: "Legacy IE cache",
      desc: "Clean the legacy IE/Edge cache",
    },

    // —— File cleanup: app caches ——
    feishuCache: {
      name: "Feishu cache",
      desc: "Clean the Feishu browser engine cache",
    },
    discordCache: { name: "Discord cache", desc: "Clean the Discord cache" },
    slackCache: { name: "Slack cache", desc: "Clean the Slack cache" },
    obsidianCache: { name: "Obsidian cache", desc: "Clean the Obsidian cache" },
    rdpCache: {
      name: "Remote Desktop cache",
      desc: "Clean the Remote Desktop cache",
    },
    storeAppCache: {
      name: "Store app cache",
      desc: "Clean the caches of Microsoft Store apps",
    },

    // —— File cleanup: developer tools ——
    nugetCache: {
      name: "NuGet package cache",
      desc: "Clean the NuGet package cache",
    },
    gradleCache: {
      name: "Gradle build cache",
      desc: "Clean the Gradle build cache",
    },
    npmCache: { name: "npm package cache", desc: "Clean the npm cache" },
    yarnCache: { name: "Yarn cache", desc: "Clean the Yarn cache" },
    pipCache: { name: "pip cache", desc: "Clean the pip cache" },
    pnpmCache: {
      name: "pnpm package cache",
      desc: "Clean the pnpm package cache",
    },
    appShellCache: {
      name: "app_shell cache",
      desc: "Clean the app_shell cache",
    },
    azureFunctionsTools: {
      name: "Azure Functions tools",
      desc: "Clean the Azure Functions tools cache",
    },
    jetbrainsCache: {
      name: "JetBrains cache",
      desc: "Clean the indexes and caches of every JetBrains product",
    },
    traeCnCache: { name: "Trae CN cache", desc: "Clean the Trae CN cache" },
    traeCache: { name: "Trae cache", desc: "Clean the Trae cache" },
    vscodeCache: { name: "VS Code cache", desc: "Clean the VS Code cache" },
    goModuleCache: {
      name: "Go module cache",
      desc: "Clean the Go module cache",
    },
    cargoCache: { name: "Cargo cache", desc: "Clean the Rust Cargo cache" },
    condaCache: {
      name: "Conda package cache",
      desc: "Clean the Conda package cache",
    },
    aspnetTempFiles: {
      name: "ASP.NET temp files",
      desc: "Clean the ASP.NET temp files of .NET Framework",
    },
    mavenCache: {
      name: "Maven dependency cache",
      desc: "Clean the local Maven repository (dependencies must be re-downloaded)",
    },

    // —— File cleanup: logs and reports ——
    systemLogFiles: {
      name: "System logs (System32\\LogFiles)",
      desc: "Clean the system log files",
    },
    werQueue: {
      name: "WER report queue",
      desc: "Clean the queued error reports",
    },
    windowsRootLogs: {
      name: "Windows root logs",
      desc: "Clean the log files in the Windows root folder",
    },
    windowsDebugLogs: {
      name: "Windows debug logs",
      desc: "Clean the Windows debug logs",
    },
    liveKernelReports: {
      name: "Live kernel reports",
      desc: "Clean the live kernel reports",
    },
    cbsLogs: {
      name: "CBS component logs",
      desc: "Clean the component servicing logs",
    },
    updateDataLogs: {
      name: "Update data logs",
      desc: "Clean the Windows Update data logs",
    },
    deviceSetupLogs: {
      name: "Device setup logs",
      desc: "Clean the device setup logs",
    },
    eventLogs: {
      name: "Event logs",
      desc: "Clean the Windows event logs (in use by the system, some may fail)",
    },
    chkdskFragments: {
      name: "Chkdsk fragments",
      desc: "Clean the fragments left by disk checks",
    },

    // —— File cleanup: system caches ——
    certificateCache: {
      name: "Certificate cache",
      desc: "Clean the certificate revocation list cache",
    },
    prefetchFiles: {
      name: "Prefetch files",
      desc: "Clean the Windows prefetch files (the first boot afterwards is slightly slower)",
    },
    patchCache: {
      name: "Patch cache",
      desc: "Clean the Windows Installer patch cache (may affect uninstall or repair)",
    },
    wechatCache: {
      name: "WeChat cache",
      desc: "Clean the WeChat cache (chat history is untouched)",
    },
    qqCache: { name: "QQ cache", desc: "Clean the QQ cache" },
    otherCache: {
      name: "Other caches",
      desc: "Clean the unclassified caches under AppData",
    },

    // —— File cleanup: system cleanup (including items needing confirmation) ——
    systemAccountTemp: {
      name: "System account temp files",
      desc: "Clean the temp folders of system accounts",
    },
    recentDocuments: {
      name: "Recent documents",
      desc: "Clean the list of recently used documents",
    },
    clipboardData: {
      name: "Clipboard data",
      desc: "Clean the clipboard history",
    },
    recycleBin: {
      name: "Recycle Bin",
      desc: "Empty the Recycle Bin (cannot be undone)",
    },
    restorePoints: {
      name: "System restore points",
      desc: "Delete all system restore points (cannot be undone)",
    },
    windowsOld: {
      name: "Windows.old",
      desc: "Remove the old Windows installation files (cannot be undone)",
    },
    hibernation: {
      name: "Hibernation file",
      desc: "Disable hibernation and delete hiberfil.sys",
    },

    // —— Registry cleanup ——
    invalidUninstallEntries: {
      name: "Invalid uninstall entries",
      desc: "Scan for invalid software uninstall entries",
    },
    invalidFileAssociations: {
      name: "Invalid file associations",
      desc: "Scan for invalid file associations",
    },
    invalidComEntries: {
      name: "Invalid COM components",
      desc: "Scan for invalid COM components",
    },
    invalidStartupEntries: {
      name: "Invalid startup entries",
      desc: "Scan for invalid startup entries",
    },
    invalidClassEntries: {
      name: "Invalid class registrations",
      desc: "Scan for invalid class registrations",
    },
    invalidSharedDlls: {
      name: "Shared DLL leftovers",
      desc: "Scan for invalid shared DLL leftovers",
    },
    invalidAppPaths: {
      name: "Invalid application paths",
      desc: "Scan for invalid application paths",
    },
    invalidMuiCache: {
      name: "Invalid MUI cache",
      desc: "Scan for invalid MUI cache entries",
    },
    invalidHelpFiles: {
      name: "Invalid help files",
      desc: "Scan for invalid help files",
    },
    invalidFonts: {
      name: "Invalid font registrations",
      desc: "Scan for invalid font registrations",
    },
  },

  log: {
    scanStart: "Scanning: {name}",
    scanDone: "Scan finished: {name} ({count} items)",
    scanDoneSize: "Scan finished: {name} ({count} items, {size})",
    cleanStart: "Cleaning: {name}",
    cleanDone: "Cleanup finished: {name}",
    cleanDoneSize: "Cleanup finished: {name} ({size} freed)",
    cleanNoSelection: "Nothing selected to clean: {name}",
    cleanFailed: "Cleanup failed: {name} - {detail}",
    cleanPartial:
      "Partially completed: {name} ({deleted} succeeded, {failed} failed)",
    restorePointsFailed: "Failed to delete system restore points: {detail}",
    hibernateFailed: "Failed to disable hibernation: {detail}",
    windowsOldFailed: "Failed to delete Windows.old: {detail}",
    recycleBinFailed: "Failed to empty the recycle bin: {detail}",
    scanError: "Scan error: {detail}",
    cleanError: "Cleanup error: {detail}",
  },

  categoriesTitle: "Cleanup categories ({selected}/{total})",
  /** Task label shown in the close-confirmation dialog */
  taskRunning: "Junk scan / cleanup in progress",
  toggleAll: "Select all / invert",
  searchPlaceholder: "Search cleanup categories…",
  btnOneClickScan: "One-click scan",
  btnOpenBackup: "Open backup folder",
  statSelected: "Selected categories",
  statAll: "All categories",
  statCoverage: "Coverage",
  heroTip:
    "Scanning never deletes anything; after the scan you can tick the items one by one, and the cleanup asks for a final confirmation.",
  viewLastScan: "View the previous scan result ({count} categories / {size})",

  status: {
    ready: "Ready",
    scanning: "Scanning...",
    cleaning: "Cleaning...",
    stopping: "Stopping...",
    scanStopped: "The scan has been stopped",
    scanDone: "Scan finished, {size} of cleanable junk found",
    cleanStopped: "The cleanup has been stopped",
    cleanDone: "Cleanup finished: {success} succeeded, {failed} failed",
  },

  msg: {
    loadFailed: "Failed to load the cleanup categories: {msg}",
    waitTaskEnd: "Please wait for the current task to finish",
    bridgeUnavailable: "The host bridge is not available",
    selectScanOptions: "Please pick the cleanup options to scan first",
    scanFailed: "The scan failed: {msg}",
    selectCleanOptions: "Please pick the cleanup options to run first",
    cleanFailed: "The cleanup failed: {msg}",
    locateFailed: "Failed to locate the item: {msg}",
    operationFailed: "The operation failed: {msg}",
  },

  cleanConfirmBody:
    "About to clean {categories} categories and {items} items (roughly {size}). This cannot be undone. Continue?",
  cleanConfirmTitle: "Confirm the cleanup",
  btnStartClean: "Start cleaning",
  btnCancel: "Cancel",

  runCleaning: "Cleaning",
  runScanning: "Scanning",
  btnStop: "Stop",
  cardCleanLog: "Cleanup activity",
  cardScanLog: "Scan activity",
  foundSummary: "{count} categories found / {size}",
  logWaiting: "Waiting for the host output…",
  itemCount: "{count} items",

  scanResultTitle: "Scan results ({count} categories / {items} items)",
  btnRescan: "Scan again",
  groupMeta: "{size} · {count} categories",
  barTitle: "{label}: {size}",
  totalLabel: "Total cleanable · {items} items",
  sensitiveAlert:
    "{name} ({size}) holds personal information or recent data — please confirm before cleaning it",
  detailMore:
    "Only the first {shown} entries are shown ({total} in total); select all / tick still applies to every entry",

  doneTitle: "Cleanup finished",
  doneSub: "Cleaned {size} · {success} succeeded",
  doneSubFailed: " · {failed} failed",
  btnScanAgain: "Scan again",
  btnViewKept: "View the remaining items ({count} categories)",
  btnExportReport: "Export the report",
  remainingTitle:
    "Items not cleaned ({count} categories, usually in use or newly created)",
  emptyAllClean: "Everything has been cleaned, nothing is left",

  btnScanJunk: "Scan for junk",
  btnBack: "Back",
  btnStartCleanWith: "Start cleaning (selected {size} / {items} items)",

  report: {
    title: "Junk cleanup report  {date}",
    tab: "Tab: {tab}",
    cleanedSize: "Cleaned: {size}",
    summary: "Succeeded: {success}    Failed: {failed}",
    detailsTitle: "—— Per-category details ——",
    categoryLine: "  {name}: {count} items kept / {size}",
    fileName: "cleanup-report_{timestamp}.txt",
  },
  errors: {
    unknownTab: "Unknown cleanup tab: {tab}",
  },
};

export default { zh, en };

