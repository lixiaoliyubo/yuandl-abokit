/**
 * 宿主错误的通用词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 * 命名空间：`pages.host.*`
 *
 * 结构说明：
 * - `errors.<Code>` —— **按宿主错误码**兜底的一句话，键名必须与 C# 的 `BridgeResult.Code` 完全一致；
 * - `unknown` —— 码不在词表里时的最后兜底（带上码，便于定位）。
 *
 * 🔴 为什么按“码”而不是按“句子”：宿主只负责报事实（码 + 参数），
 *    说法归前端。这样英文模式下永远不会把宿主的中文原样打出去。
 *    🔴 新增码时同时补 zh / en —— `PageMessages<typeof zh>` 会在编译期校验。
 */

import type { PageMessages } from "../catalog-types/types";

const zh = {
  /** 码不在词表里时的兜底：{code} */
  unknown: "操作失败（{code}）",

  errors: {
    /** 参数不合法（宿主的通用入参校验码） */
    InvalidParams: "参数无效",
    /** 生成根证书失败 */
    CertCreateFailed: "生成根证书失败，请确认系统加密服务可用",
    /** 签发服务器证书失败 */
    CertIssueFailed: "签发证书失败，请检查参数后重试",
    /** 签发者即将过期，无法覆盖申请的年限 */
    CertIssuerExpiring: "根证书「{ca}」即将到期，无法签发更长有效期的证书",
    /** 证书不带私钥 */
    CertNoPrivateKey: "证书「{name}」不含私钥，无法签发或导出 PFX",
    /** 证书不存在 */
    CertNotFound: "未找到该证书（指纹 {thumbprint}），可能已被删除",
    /** 目标证书不是 CA */
    CertNotAuthority: "证书「{name}」不是 CA 证书，不能用于签发",
    /** 证书名称为空 */
    CertNameRequired: "请填写证书名称",
    /** 证书名称过长 */
    CertNameTooLong: "证书名称不能超过 {max} 个字符",
    /** 证书名称含非法字符 */
    CertNameInvalidChars: "证书名称不能包含逗号、等号、加号、分号或换行",
    /** 有效期越界 */
    CertYearsOutOfRange: "有效期需在 {min} 到 {max} 年之间",
    /** 密钥长度不受支持 */
    CertKeySizeUnsupported: "不支持 {value} 位的密钥，请选择 2048 / 3072 / 4096",
    /** 域名格式非法 */
    CertSanInvalid: "「{value}」不是合法的域名或 IP 地址",
    /** 没有填域名 */
    CertSanRequired: "请至少填写一个域名或 IP",
    /** 域名过多 */
    CertSanTooMany: "一次最多签发 {max} 个域名",
    /** 指纹为空 */
    CertThumbprintRequired: "缺少证书指纹",
    /** 导出格式不支持 */
    CertFormatUnsupported: "不支持的导出格式：{format}",
    /** 单独导出私钥不受支持（Windows CNG 限制） */
    CertKeyExportUnsupported: "「{name}」无法单独导出私钥（Windows 系统限制），请改导 PFX（内含私钥）",
    /** 程序集路径为空 */
    AsmPathEmpty: "请先选择要查看的 dll / exe 文件",
    /** 程序集文件不存在 */
    AsmNotFound: "文件不存在：{path}",
    /** 不是托管程序集 */
    AsmNotManaged: "「{name}」不是 .NET 托管程序集（或不是 PE 文件），无法解析类型与引用",
    /** 程序集读取失败 */
    AsmReadFailed: "解析「{name}」失败：{reason}",
    /** 防火墙策略 COM 不可用 */
    FirewallUnavailable: "本系统没有防火墙策略 COM（HNetCfg.FwPolicy2），无法管理防火墙",
    /** 防火墙需要管理员 */
    FirewallAdminRequired: "防火墙写操作需要管理员权限，请以管理员身份运行本应用",
    /** 防火墙读策略失败 */
    FirewallPolicyOpenFailed: "打开防火墙策略失败：{detail}",
    /** 防火墙规则已不存在 */
    FirewallRuleGone: "这条规则已被删除或已变更，请刷新列表",
    /** 规则名为空 */
    FirewallRuleNameRequired: "请填写规则名称",
    /** 规则名已存在 */
    FirewallRuleNameExists: "已存在同名规则「{name}」，请换一个名字",
    /** 协议不支持 */
    FirewallProtocolUnsupported: "不支持的协议：{protocol}（仅支持 tcp / udp）",
    /** 端口为空 */
    FirewallPortRequired: "请填写本地端口（支持逗号分隔与范围，如 8000-8100）",
    /** 方向不支持 */
    FirewallDirectionUnsupported: "不支持的方向：{direction}（仅支持 in / out）",
    /** 动作不支持 */
    FirewallActionUnsupported: "不支持的动作：{action}（仅支持 allow / block）",
    /** IIS 未安装 */
    IisNotInstalled: "本机未安装 IIS，无法管理站点与应用池",
    /** IIS 需要管理员 */
    IisAdminRequired: "IIS 管理需要管理员权限，请以管理员身份运行本应用",
    /** IIS 打开失败 */
    IisOpenFailed: "打开 IIS 配置失败：{detail}",
    /** 站点不存在 */
    IisSiteNotFound: "站点不存在或已被删除：{name}",
    /** 应用池不存在 */
    IisPoolNotFound: "应用池不存在或已被删除：{name}",
    /** 应用池操作不支持 */
    IisPoolActionUnsupported: "不支持的应用池操作：{action}（仅支持 start / stop / recycle）",
    /** 目标不存在 */
    NotFound: "未找到目标",
    /** 有任务正在进行 */
    Busy: "操作正在进行中，请稍候",
    /** 路径不合法 */
    InvalidPath: "路径不合法",
    /** 没选中任何可处理项 */
    NothingSelected: "请先选择要处理的内容",
    /** 尚未扫描就执行清理 */
    NotScanned: "请先扫描后再执行",
    /** 打开 / 定位位置失败 */
    OpenFailed: "打开位置失败",
    /** 权限不足 */
    Denied: "没有权限执行该操作",
    /** 未选择设备 */
    NoDeviceSelected: "请先选择设备",
    /** 选项不合法 */
    InvalidOptions: "选项不合法",
    /** 内容为空 */
    EmptyContent: "内容为空",
    /** 无法识别的格式 */
    UnknownFormat: "无法识别的格式",
    /** 主机地址不合法 / 为空 */
    InvalidHost: "请输入主机地址",
    /** 文件名不能为空 */
    InvalidFile: "文件名不能为空",
    /** 文件不存在或路径无效 */
    FileNotFound: "文件不存在或路径无效",
    /** 没有可定位的注册表路径 */
    NoRegistryPath: "没有可定位的注册表路径",
    /** 未输入搜索关键字 */
    InvalidKeyword: "请输入要搜索的关键字",
    /** 未选中任何根键 */
    NoRoot: "至少选中一个根键",
    /** 进程 ID 无效 */
    InvalidPid: "进程 ID 无效",
    /** 未输入搜索关键字 */
    InvalidPattern: "请输入搜索关键字",
    /** 未选择搜索位置 */
    NoPath: "请选择至少一个搜索位置",
    /** 缺少必要信息 */
    MissingFields: "请填写必要信息",
    /** 服务尚未就绪 */
    Unavailable: "窗口管理器尚未就绪",
    /** 地址不是合法的 URL */
    InvalidUrl: "地址不是合法的 URL",
    /** 仅支持 http/https 协议 */
    UnsupportedScheme: "仅支持 http/https 协议",
    /** 启动项文件不存在 */
    StartupFileNotFound: "启动项文件不存在",
    /** 地址无法解析 */
    InvalidAddress: "地址无法解析",
    /** 通用宿主操作失败 */
    ShellFailed: "操作失败",
    /** 凭据保存失败 */
    CredentialFailed: "凭据保存失败",
    /** 无法识别的时区 */
    InvalidTimeZone: "无法识别的时区",
    /** 剪贴板操作失败 */
    ClipboardFailed: "剪贴板操作失败",
    /** 未知的操作 */
    UnknownAction: "未知的操作",
    /** 读取失败 */
    ReadFailed: "读取失败",
    /** 操作撤销失败 */
    UndoFailed: "操作撤销失败",
    /** 应用设置失败（无细分 messageKey 时的兜底） */
    ApplyFailed: "应用设置失败",
    /** 重启失败 */
    RestartFailed: "重启失败",
    /** 共享操作失败 */
    ShareFailed: "共享操作失败",
    /** 网络操作失败 */
    NetworkFailed: "网络操作失败",
    /** 视频直链解析失败（{message} 为宿主原文，如「抖音分享页没有返回作品数据…」） */
    VideoParseFailed: "视频直链解析失败：{message}",
    /** 尚未配置 API Key */
    NoApiKey: "尚未配置 API Key",
    /** 内置供应商不可修改 */
    BuiltInProvider: "内置供应商不可修改",
    /** 配置写入被拒绝 */
    SettingsWriteRejected: "配置写入被拒绝",
    /** 未找到该供应商 */
    ProviderNotFound: "未找到该供应商",
    /** Base64 内容无法解析 */
    InvalidBase64: "Base64 内容无法解析",
    /** 未知的特殊目录 */
    UnknownFolder: "未知的特殊目录",
    /** 文件数量超过上限 */
    TooManyFiles: "文件数量超过上限，请缩小范围或关闭递归",
    /** 枚举目录失败 */
    ScanFailed: "枚举目录失败",
    /** 枚举列表失败 */
    ListFailed: "枚举列表失败",
    /** 获取状态失败 */
    StatFailed: "获取状态失败",
    /** 用户名不能为空 */
    EmptyUserName: "用户名不可为空",
    /** 密码不能为空 */
    EmptyPassword: "密码不可为空",
    /** 客户端尚未启动 */
    NotStarted: "请先启动客户端",
    /** 订阅/退订主题不能为空 */
    EmptyTopic: "主题不能为空",
    /** 发送信息不能为空 */
    EmptyMessage: "发送信息不可为空",
    /** 尚未指定主题 */
    NoTopic: "请先指定主题",
    /** 颜色值无法解析 */
    InvalidColor: "颜色值无法解析",
    /** 图片数据为空 */
    EmptyImage: "图片数据不能为空",
    /** 无法读取图片（损坏或格式不对） */
    ImageLoadFailed: "无法读取该图片",
    /** 条码处理出现意外错误 */
    BarcodeError: "条码处理失败",
    /** 卡片 ID 不合法 */
    InvalidId: "卡片 ID 不合法",
    /** 键鼠录制中，全局钩子按键不参与快捷键设置 */
    GlobalHookActive: "键鼠录制进行中，全局钩子捕获的按键不参与快捷键设置",
    /** 快捷键被系统保留占用 */
    SystemReservedShortcut: "该快捷键被系统占用",
    /** 🔴 键数不足下限（两个键的组合，如 Ctrl+F）—— 用户明确要求拦截 */
    HotkeyTooFewKeys:
      "全局快捷键至少需要三个键（如 Ctrl+Shift+F）：两个键的组合容易与系统或软件快捷键冲突",
    /** 快捷键组合无效 */
    InvalidShortcut:
      "快捷键无效，请使用 Ctrl / Alt / Shift / Win 中的至少两个修饰键加主键",
    /** 快捷键与已有设置重复 */
    HotkeyDuplicate: "快捷键设置重复",
    /** 快捷键已被其他程序占用 */
    HotkeyOccupied: "该快捷键已被其他程序占用",
    /** 系统页面不支持收藏 */
    SystemPage: "系统页面不支持收藏",
    /** 尚未选择保存路径 */
    NoSavePath: "请先选择保存文件路径",
    /** 帧率超出合法范围 */
    InvalidFramerate: "帧率需在 1–240 之间",
    /** 比特率超出合法范围 */
    InvalidBitrate: "比特率需在 100–200000 kbps 之间",
    /** 没有进行中的录制会话 */
    NoSession: "当前没有进行中的录制会话",
    /** 新增数据入库失败 */
    InsertFailed: "新增失败",
    /** 数据库未配置 */
    DbNotConfigured: "数据库尚未配置，请先在配置文件中填写连接信息",
    /** 数据库连接配置不合法 */
    InvalidConfig: "数据库配置不合法",
    /** 源数据库不可达 */
    SourceUnreachable: "源数据库连接失败",
    /** 目标数据库不可达 */
    TargetUnreachable: "目标数据库连接失败",
    /** 云音乐接口未配置 */
    CloudNotConfigured: "尚未配置云音乐接口地址，请先到设置中填写",
    /** 语音角色不存在 / 未选择 */
    VoiceNotFound: "请先选择语言、人物",
    /** 还没有可保存的合成结果 */
    NothingToDownload: "请先试听，或选择保存地址后直接播放以保存",
    /** 端口号不合法 */
    InvalidPort: "端口号不合法",
    /** 服务当前不可停止 */
    NotStoppable: "该服务当前不可停止",
    /** 载荷格式不符 */
    InvalidPayload: "数据格式不符合预期",
    /** 数据表未登记 */
    UnknownTable: "数据表未登记",
    /** 无法安装全局键鼠钩子 */
    MouseKeyHookUnavailable: "无法安装全局键鼠钩子，录制不可用",
    /** 没有可执行的脚本 */
    EmptyScript: "没有可执行的脚本",
    /** 全局热键服务未就绪 */
    HotkeysUnavailable: "全局热键服务未初始化，录制快捷键未注册",
    /** 前端部署根目录为空 */
    FrontEnvDevInvalid: "根目录不能为空",
    /** 未勾选任何部署步骤 */
    FrontEnvDevNoSteps: "请至少勾选一个部署步骤",
    /** 已有部署任务在进行 */
    FrontEnvDevBusy: "已有正在进行的部署任务",
    /** 提权进程启动 / UAC 复制失败 */
    ElevationFailed: "管理员权限操作失败，可能未授予授权",
    /** 服务/监听已在运行 */
    AlreadyRunning: "服务已在运行中",
    /** 尚未开启监听 */
    NotRunning: "请先开启监听",
    /** 无法确定 Whois 服务器 */
    NoServer: "无法确定该域名的 Whois 服务器",
    /** Whois 查询失败 */
    WhoisFailed: "Whois 查询失败，可能被网络或防火墙拦截",
    /** 截图失败 */
    CaptureFailed: "截图失败",
    /** 未知的 AI 平台 */
    ChatUnknownPlatform: "未知的 AI 平台",
    /** AI 请求解析失败 */
    ChatInvalidPayload: "请求参数解析失败",
    /** 未检测到 ffmpeg */
    FFConverterNoFfmpeg: "未检测到 ffmpeg.exe",
    /** 转换任务进行中 */
    FFConverterBusy: "已有正在进行的转换任务",
    /** 无法获取光标位置 */
    CursorUnavailable: "无法获取光标位置",
    /** 无法创建屏幕采样面 */
    ScreenUnavailable: "无法创建屏幕采样面",
    /** 端口被占用 */
    PortInUse: "端口绑定失败，可能已被占用",
    /** MAC 地址不合法 */
    InvalidMac: "MAC 地址不合法",
    /** 发送魔术包失败 */
    WakeFailed: "唤醒失败，发送魔术包出错",
    /** 无法安装取色钩子 */
    ColorPickerUnavailable: "无法安装全局鼠标钩子，屏幕取色不可用",
    /** 扫描被取消 */
    ScanCancelled: "扫描已取消",
    /** 没有可处理的内容 */
    NothingToDo: "没有可处理的内容",
  },
  /** 带参数的细分失败文案（宿主只回 messageKey + 参数，参数里只放数据） */
  detail: {
    /** 通用失败原因：异常原文/服务输出等数据 */
    failed: "操作失败：{detail}",
    urlNotAbsolute: "地址不是合法的绝对 URL：{url}",
    schemeNotSupported: "仅支持 http/https 协议，收到：{scheme}",
    integerRequired: "参数必须是整数",
    pathEmpty: "路径不能为空",
    pathFailed: "路径处理失败：{detail}",
    pathNotExist: "路径不存在：{path}",
    fileNotExist: "文件不存在：{path}",
    directoryNotExist: "目录不存在：{path}",
    startupFileNotExist: "启动项文件不存在：{path}",
    registryFailed: "注册表操作失败：{detail}",
    registryAddress: "注册表地址无法解析：{address}",
    launchFailed: "启动失败：{detail}",
    shellFailed: "通过 COM 打开属性失败：{com}；回退也失败：{detail}",
    fileDetailsFailed: "获取文件详情失败：{detail}",
    listFailed: "枚举列表失败：{detail}",
    processNotFound: "未找到进程：{pid}",
    killFailed: "结束进程失败：{detail}",
    credentialFailed: "凭据保存失败：{detail}",
    credentialListFailed: "读取凭据列表失败：{detail}",
    credentialDeleteFailed: "清除凭据失败：{detail}",
    notFound: "目标不存在或已被删除",
    connectFailed: "连接失败：{detail}",
    timeZoneUnknown: "无法识别的时区：{zone}",
    taskNotFound: "任务不存在或已结束",
    clipboardFailed: "剪贴板操作失败：{detail}",
    clipboardReadFailed: "读取系统剪贴板失败：{detail}",
    clipboardImageFailed: "读取剪贴板图片失败：{detail}；占用者：{holder}",
    clipboardWriteFailed: "写入系统剪贴板失败，占用者：{holder}",
    clipboardImageWriteFailed: "写入剪贴板图片失败，占用者：{holder}",
    generateFailed: "生成失败：{detail}",
    unknownWindowAction: "未知的窗口操作：{action}",
    readFailed: "读取失败：{detail}",
    writeFailed: "写入失败：{detail}",
    statFailed: "获取状态失败：{detail}",
    unknownFolder: "未知的特殊目录：{name}",
    taskIdMissing: "任务 ID 缺失",
    paramParseFailed: "参数解析失败：{detail}",
    paramEmpty: "参数不能为空",
    paramInvalid: "参数无法解析",
    nameCommandRequired: "名称和命令不能为空",
    nameRequired: "名称不能为空",
    programPathRequired: "程序路径不能为空",
    registryKeyRequired: "注册表地址和值名不能为空",
    uninstallCommandRequired: "卸载命令不能为空",
    hashAlgorithmRequired: "请至少选择一种哈希算法",
    scanFailed: "枚举目录失败：{detail}",
  },
} as const;

const en: PageMessages<typeof zh> = {
  unknown: "The operation failed ({code})",

  errors: {
    InvalidParams: "Invalid parameters",
    CertCreateFailed: "Failed to create the root certificate; check that the crypto service is available",
    CertIssueFailed: "Failed to issue the certificate; verify the parameters and retry",
    CertIssuerExpiring:
      "The root certificate \"{ca}\" expires too soon to cover the requested period",
    CertNoPrivateKey:
      "The certificate \"{name}\" has no private key, so it cannot issue or export a PFX",
    CertNotFound: "Certificate not found (thumbprint {thumbprint}); it may have been deleted",
    CertNotAuthority: "The certificate \"{name}\" is not a CA and cannot issue certificates",
    CertNameRequired: "Please enter a certificate name",
    CertNameTooLong: "The certificate name cannot exceed {max} characters",
    CertNameInvalidChars: "The name cannot contain commas, equals signs, plus signs, semicolons or newlines",
    CertYearsOutOfRange: "Validity must be between {min} and {max} years",
    CertKeySizeUnsupported: "{value}-bit keys are not supported; choose 2048 / 3072 / 4096",
    CertSanInvalid: "\"{value}\" is not a valid domain or IP address",
    CertSanRequired: "Enter at least one domain or IP",
    CertSanTooMany: "At most {max} domains can be issued at once",
    CertThumbprintRequired: "The certificate thumbprint is missing",
    CertFormatUnsupported: "Unsupported export format: {format}",
    CertKeyExportUnsupported:
      "\"{name}\" cannot export its private key alone (a Windows limitation); export a PFX instead (it contains the key)",
    AsmPathEmpty: "Select a dll / exe file to inspect first",
    AsmNotFound: "File not found: {path}",
    AsmNotManaged:
      "\"{name}\" is not a .NET managed assembly (or not a PE file); its types and references cannot be parsed",
    AsmReadFailed: "Failed to inspect \"{name}\": {reason}",
    FirewallUnavailable:
      "No firewall policy COM (HNetCfg.FwPolicy2) exists on this system; the firewall cannot be managed",
    FirewallAdminRequired:
      "Firewall write operations require administrator rights; please run this app as administrator",
    FirewallPolicyOpenFailed: "Failed to open the firewall policy: {detail}",
    FirewallRuleGone: "This rule has been deleted or changed; please refresh the list",
    FirewallRuleNameRequired: "Please enter a rule name",
    FirewallRuleNameExists: "A rule named \"{name}\" already exists; please pick another name",
    FirewallProtocolUnsupported: "Unsupported protocol: {protocol} (tcp / udp only)",
    FirewallPortRequired:
      "Please enter local ports (comma-separated or a range such as 8000-8100)",
    FirewallDirectionUnsupported: "Unsupported direction: {direction} (in / out only)",
    FirewallActionUnsupported: "Unsupported action: {action} (allow / block only)",
    IisNotInstalled: "IIS is not installed on this machine; sites and app pools cannot be managed",
    IisAdminRequired:
      "IIS management requires administrator rights; please run this app as administrator",
    IisOpenFailed: "Failed to open the IIS configuration: {detail}",
    IisSiteNotFound: "The site does not exist or was deleted: {name}",
    IisPoolNotFound: "The application pool does not exist or was deleted: {name}",
    IisPoolActionUnsupported:
      "Unsupported app pool action: {action} (start / stop / recycle only)",
    NotFound: "The target was not found",
    Busy: "Another operation is in progress, please wait",
    InvalidPath: "The path is invalid",
    NothingSelected: "Please select what you want to process first",
    NotScanned: "Please scan before running the cleanup",
    OpenFailed: "Failed to open the location",
    Denied: "You do not have permission to perform this operation",
    NoDeviceSelected: "Please select a device first",
    InvalidOptions: "The options are invalid",
    EmptyContent: "The content is empty",
    UnknownFormat: "Unrecognized format",
    InvalidHost: "Please enter a host address",
    InvalidFile: "File name cannot be empty",
    FileNotFound: "File does not exist or the path is invalid",
    NoRegistryPath: "No registry path could be located",
    InvalidKeyword: "Please enter a keyword to search",
    NoRoot: "Select at least one root key",
    InvalidPid: "Invalid process ID",
    InvalidPattern: "Please enter a search pattern",
    NoPath: "Select at least one search location",
    MissingFields: "Please fill in the required information",
    Unavailable: "The window manager is not ready yet",
    InvalidUrl: "The address is not a valid URL",
    UnsupportedScheme: "Only http/https schemes are supported",
    StartupFileNotFound: "The startup file does not exist",
    InvalidAddress: "The address could not be parsed",
    ShellFailed: "The operation failed",
    CredentialFailed: "Failed to save the credential",
    InvalidTimeZone: "Unrecognized time zone",
    ClipboardFailed: "The clipboard operation failed",
    UnknownAction: "Unknown action",
    ReadFailed: "Failed to read",
    UndoFailed: "Failed to undo the operation",
    ApplyFailed: "Failed to apply the setting",
    RestartFailed: "Failed to restart",
    ShareFailed: "The sharing operation failed",
    NetworkFailed: "The network operation failed",
    VideoParseFailed: "Video link parsing failed: {message}",
    NoApiKey: "No API key is configured yet",
    BuiltInProvider: "Built-in providers cannot be modified",
    SettingsWriteRejected: "The configuration write was rejected",
    ProviderNotFound: "The provider was not found",
    InvalidBase64: "The base64 content could not be parsed",
    UnknownFolder: "Unknown special directory",
    TooManyFiles:
      "The file count exceeded the limit. Narrow the scope or disable recursion",
    ScanFailed: "Failed to enumerate the directory",
    ListFailed: "Failed to enumerate the list",
    StatFailed: "Failed to fetch the status",
    EmptyUserName: "The user name cannot be empty",
    EmptyPassword: "The password cannot be empty",
    NotStarted: "Please start the client first",
    EmptyTopic: "The topic cannot be empty",
    EmptyMessage: "The message to send cannot be empty",
    NoTopic: "Please specify a topic first",
    InvalidColor: "The color value could not be parsed",
    EmptyImage: "The image data cannot be empty",
    ImageLoadFailed: "Failed to read the image",
    BarcodeError: "The barcode operation failed",
    InvalidId: "Invalid card ID",
    GlobalHookActive:
      "Mouse/key recording is in progress; keys captured by the global hook are not used for shortcut settings",
    SystemReservedShortcut: "The shortcut is reserved by the system",
    HotkeyTooFewKeys:
      "Global shortcuts need at least three keys (e.g. Ctrl+Shift+F) — two-key combos easily clash with system or app shortcuts",
    InvalidShortcut:
      "Invalid shortcut. Use at least two modifiers (Ctrl / Alt / Shift / Win) with a main key",
    HotkeyDuplicate: "The shortcut is already in use",
    HotkeyOccupied: "The hotkey is already occupied by another program",
    SystemPage: "System pages cannot be favorited",
    NoSavePath: "Please choose a save file path first",
    InvalidFramerate: "The frame rate must be between 1 and 240",
    InvalidBitrate: "The bit rate must be between 100 and 200000 kbps",
    NoSession: "There is no recording session in progress",
    InsertFailed: "Failed to add the record",
    DbNotConfigured:
      "The database is not configured. Please fill in the connection info in the config file",
    InvalidConfig: "The database config is invalid",
    SourceUnreachable: "Failed to connect to the source database",
    TargetUnreachable: "Failed to connect to the target database",
    CloudNotConfigured:
      "The cloud music API is not configured yet. Please set it up in Settings first",
    VoiceNotFound: "Please select a language and voice first",
    NothingToDownload:
      "Please preview the audio first, or choose a save path and play to save it",
    InvalidPort: "The port number is invalid",
    NotStoppable: "This service cannot be stopped right now",
    InvalidPayload: "The payload format is invalid",
    UnknownTable: "The data table is not registered",
    MouseKeyHookUnavailable:
      "Unable to install the global mouse/key hook, recording is unavailable",
    EmptyScript: "There is no script to run",
    HotkeysUnavailable:
      "The global hotkey service is not initialized, record hotkeys are not registered",
    FrontEnvDevInvalid: "The root directory cannot be empty",
    FrontEnvDevNoSteps: "Select at least one deployment step",
    FrontEnvDevBusy: "A deployment task is already in progress",
    ElevationFailed:
      "The elevated operation failed; authorization may have been declined",
    AlreadyRunning: "The service is already running",
    NotRunning: "Start listening first",
    NoServer: "Unable to determine the Whois server for the domain",
    WhoisFailed:
      "Whois query failed; it may be blocked by the network or firewall",
    CaptureFailed: "Screenshot failed",
    ChatUnknownPlatform: "Unknown AI platform",
    ChatInvalidPayload: "Failed to parse the request payload",
    FFConverterNoFfmpeg: "ffmpeg.exe was not detected",
    FFConverterBusy: "A conversion task is already in progress",
    CursorUnavailable: "Unable to obtain the cursor position",
    ScreenUnavailable: "Unable to create the screen sampling surface",
    PortInUse: "Port binding failed; the port may be taken",
    InvalidMac: "The MAC address is invalid",
    WakeFailed: "WOL failed; an error occurred sending the magic packet",
    ColorPickerUnavailable:
      "Unable to install the global mouse hook; screen color picking is unavailable",
    ScanCancelled: "The scan was cancelled",
    NothingToDo: "There is nothing to process",
  },
  /** 带参数的细分失败文案（宿主只回 messageKey + 参数，参数里只放数据） */
  detail: {
    /** 通用失败原因：异常原文/服务输出等数据 */
    failed: "Operation failed: {detail}",
    urlNotAbsolute: "The address is not an absolute URL: {url}",
    schemeNotSupported: "Only http/https schemes are supported, got: {scheme}",
    integerRequired: "The parameter must be an integer",
    pathEmpty: "The path cannot be empty",
    pathFailed: "Failed to process the path: {detail}",
    pathNotExist: "The path does not exist: {path}",
    fileNotExist: "The file does not exist: {path}",
    directoryNotExist: "The directory does not exist: {path}",
    startupFileNotExist: "The startup file does not exist: {path}",
    registryFailed: "The registry operation failed: {detail}",
    registryAddress: "The registry address could not be parsed: {address}",
    launchFailed: "Failed to launch: {detail}",
    shellFailed:
      "Failed to open properties via COM: {com}; the fallback also failed: {detail}",
    fileDetailsFailed: "Failed to fetch the file details: {detail}",
    listFailed: "Failed to enumerate the list: {detail}",
    processNotFound: "No process found: {pid}",
    killFailed: "Failed to end the process: {detail}",
    credentialFailed: "Failed to save the credential: {detail}",
    credentialListFailed: "Failed to list credentials: {detail}",
    credentialDeleteFailed: "Failed to clear the credential: {detail}",
    notFound: "The target no longer exists",
    connectFailed: "Failed to connect: {detail}",
    timeZoneUnknown: "Unrecognized time zone: {zone}",
    taskNotFound: "The task does not exist or has ended",
    clipboardFailed: "The clipboard operation failed: {detail}",
    clipboardReadFailed: "Failed to read the system clipboard: {detail}",
    clipboardImageFailed:
      "Failed to read the clipboard image: {detail}; holder: {holder}",
    clipboardWriteFailed:
      "Failed to write to the system clipboard; holder: {holder}",
    clipboardImageWriteFailed:
      "Failed to write the clipboard image; holder: {holder}",
    generateFailed: "Failed to generate: {detail}",
    unknownWindowAction: "Unknown window action: {action}",
    readFailed: "Failed to read: {detail}",
    writeFailed: "Failed to write: {detail}",
    statFailed: "Failed to fetch the status: {detail}",
    unknownFolder: "Unknown special directory: {name}",
    taskIdMissing: "The task ID is missing",
    paramParseFailed: "Failed to parse the parameters: {detail}",
    paramEmpty: "The parameter cannot be empty",
    paramInvalid: "The parameter could not be parsed",
    nameCommandRequired: "The name and command cannot be empty",
    nameRequired: "The name cannot be empty",
    programPathRequired: "The program path cannot be empty",
    registryKeyRequired: "The registry address and value name cannot be empty",
    uninstallCommandRequired: "The uninstall command cannot be empty",
    hashAlgorithmRequired: "Select at least one hash algorithm",
    scanFailed: "Failed to enumerate the directory: {detail}",
  },
};

export default { zh, en };

