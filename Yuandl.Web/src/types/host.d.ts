/**
 * 宿主桥接契约（C# ←→ TS）
 * C# 侧实现见 `Yuandl.DevTools/Bridge/`（按域注册的宿主对象）：
 *   - `shell`  → ShellBridge.cs   宿主基础能力
 *   - `file`   → FileBridge.cs    本地文件 + 原生文件对话框
 *   - `native` → NativeBridge.cs  进程级 / 系统级能力
 *
 * 运行时语义（已核对 WebView2 官方文档，几个坑点记在这里）：
 *  1. 宿主对象以 `chrome.webview.hostObjects.<name>` 暴露，方法调用**返回 Promise**，必须 await。
 *  2. 属性若返回对象，得到的是**代理 Promise**，要层层 await 才能用，且无法遍历
 *     → 所以 C# 侧复杂数据统一序列化成 JSON 字符串返回。
 *  3. C# 侧返回类型必须是泛型 `Task<T>`；非泛型 `Task` 会因
 *     `VoidTaskResult cannot be marshalled to a Variant` 失败。
 *  4. 参数只支持字符串（复杂参数请自行传 JSON 字符串）。
 *  5. 不建议长期缓存代理对象，每次调用重新从 hostObjects 取。
 *
 * ⚠️ 本文件是前后端契约的唯一来源，修改时须与 C# 侧同步（方案 §5.2）。
 */

/** 宿主信息（对应 C# 的 `HostInfoDto`，JSON 字段名为 camelCase） */
export interface HostInfo {
  /** 应用名 */
  appName: string;
  /** 应用版本 */
  version: string;
  /** 机器名 */
  machineName: string;
  /** 操作系统版本 */
  osVersion: string;
  /** .NET 运行时版本 */
  dotnetVersion: string;
  /** WebView2 固定的 UserDataFolder */
  userDataFolder: string;
  /** WebView2 运行时版本 */
  webView2Version: string;
  /** 当前是否以管理员身份运行 */
  isElevated: boolean;
  /** 宿主启动时间（ISO 8601） */
  startedAt: string;
}

/**
 * 桥接方法统一返回信封（对应 C# `BridgeResult`）。
 *
 * **业务失败走 `ok: false`**，不是 Promise reject —— 因为宿主对象跨 COM 抛出时，
 * 前端只能拿到难辨认的 HRESULT（`E_INVALIDARG` 之类），无法区分"文件不存在"
 * 与"方法名写错"。只有"桥接本身不可用"才由 Promise reject 表达（见 `@/api/bridge`）。
 */
export interface BridgeResult<T = unknown> {
  ok: boolean;
  /** 成功时的数据 */
  data?: T;
  /** 失败时的机器可读错误码 */
  code?: string;
  /** 失败时的用户可读说明（仅中文兜底；新代码不再填，改用 messageKey） */
  message?: string;
  /** 失败时的消息词条键（如 `pages.host.errors.Busy`），优先于 message */
  messageKey?: string;
  /** 消息词条的命名参数（如 `{ path: 'C:\\Temp' }`） */
  messageParams?: Record<string, unknown>;
}

/**
 * 宿主 ↔ 前端 的统一消息信封（对应 C# `HostMessage`）。双向共用。
 *
 * 前端接收：`chrome.webview.addEventListener('message', …)`
 * 前端发送：`chrome.webview.postMessage(envelope)`（封装见 `@/api/bridge` 的 `postToHost`）
 */
export interface HostMessageEnvelope<P = unknown> {
  /** 消息名，形如 `route.changed` */
  name: string;
  payload?: P;
  /** UTC 毫秒时间戳 */
  timestamp?: number;
}

// shell 域

/** `shell.Ping` 的结果 */
export interface PingResult {
  /** 原样回显的入参 */
  echo: string;
  /** 形如 `pong: hello @ 16:20:31.123` */
  reply: string;
  /** 宿主侧时间（ISO 8601） */
  serverTime: string;
}

/**
 * `shell` 域宿主对象的**原始**契约 —— 与 C# `ShellBridge` 的公开方法一一对应。
 * 业务代码请使用 `@/api/host` 导出的 `hostApi`，不要直接依赖本接口。
 *
 * ⚠️⚠️ **方法名必须与 C# 完全一致（PascalCase），大小写敏感！**
 * 实测：`shell.Ping(...)` 成功，`shell.ping(...)` 抛 `E_INVALIDARG (0x80070057)`。
 * 宿主对象代理的名称解析走 IDispatch，**不**做大小写折叠，
 * 写错大小写不会得到"方法不存在"而是参数错误，极易误判。
 */
export interface RawShellApi {
  /** 对应 C# `Task<string> Ping(string message)` —— 返回 `BridgeResult<PingResult>` */
  Ping(message: string): Promise<string>;
  /** 对应 C# `Task<string> GetHostInfo()` —— 返回 `BridgeResult<HostInfo>` */
  GetHostInfo(): Promise<string>;
}

// file 域

/** 目录项 / 文件信息（对应 C# `FileEntryDto`） */
export interface FileEntry {
  name: string;
  fullPath: string;
  isDirectory: boolean;
  /** 字节数；目录恒为 0 */
  size: number;
  /** ISO 8601 */
  lastWriteTime: string;
  /** 含点号的扩展名；目录为空串 */
  extension: string;
}

/** `file.Exists` 的结果 */
export interface FileExistsResult {
  path: string;
  exists: boolean;
  isDirectory: boolean;
}

/** `file.ReadText` 的结果 */
export interface FileReadResult {
  path: string;
  text: string;
  length: number;
  /** 实际使用的编码名，如 `utf-8` */
  encoding: string;
}

/** `file.ReadBase64` 的结果 */
export interface FileReadBase64Result {
  path: string;
  /** 文件内容的 Base64（不含 `data:` 前缀） */
  base64: string;
  /** 文件字节数 */
  length: number;
  /** 按扩展名猜测的 MIME；猜不出为 `application/octet-stream` */
  mimeType: string;
}

/** `file.WriteText` 的结果 */
export interface FileWriteResult {
  path: string;
  length: number;
}

/** `file.List` 的结果 */
export interface FileListResult {
  path: string;
  count: number;
  entries: FileEntry[];
}

/** `file.PickOpen` 的结果 */
export interface FilePickResult {
  canceled: boolean;
  /** 用户选中的绝对路径；取消时为空数组 */
  paths: string[];
}

/** `file.PickFolder` / `file.PickSave` 的结果 */
export interface SinglePathPickResult {
  canceled: boolean;
  /** 取消时为 `null` */
  path: string | null;
}

/** `file.GetSpecialFolder` 的结果 */
export interface SpecialFolderResult {
  name: string;
  path: string;
}

/** 文件对话框选项（`file.Pick*` 的入参，序列化为 JSON 字符串后传入） */
export interface FileDialogOptions {
  title?: string;
  /** Win32 过滤器语法，如 `文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*` */
  filter?: string;
  multiselect?: boolean;
  initialDirectory?: string;
  /** 仅 `PickSave` 使用 */
  fileName?: string;
}

/** 系统编码项（`file.GetEncodings` 返回的元素） */
export interface EncodingInfo {
  name: string;
  displayName: string;
  codePage: number;
}

/** 文本批量查找/替换参数（`file.TextReplace` 的入参） */
export interface TextReplaceParams {
  folderPath: string;
  childCheck?: boolean;
  fileTypes?: string;
  beforeText?: string;
  afterText?: string;
  regularCheck?: boolean;
  ignoreCase?: boolean;
  singleline?: boolean;
  multiline?: boolean;
  compiled?: boolean;
  explicitCapture?: boolean;
  /** 目标编码名；空串 = 自动检测（保留原编码） */
  coding?: string;
  beforeBackup?: boolean;
  mode?: "search" | "replace" | "restore";
}

/** `file.TextReplace` 的结果 */
export interface TextReplaceResult {
  /** 匹配到的文件绝对路径列表 */
  files: string[];
  count: number;
  elapsedMs: number;
}

/** `file.DecodeCertificate` / `file.ParseCertificateFile` 的结果 */
export interface CertificateResult {
  ok: boolean;
  /** 解码后的证书详情；失败或提示态为空串 */
  decoded: string;
  /** 提示词条键（不支持 CSR / 密码错误）；有它时按当前语言渲染 */
  messageKey?: string | null;
  /** 仅 ParseCertificateFile：证书原始字符串（PEM 原样 / 否则 Base64） */
  raw?: string;
}

/** 本机证书存储里的一条记录（`native.CertificateScanStores` 的元素，清单 ⑧.71） */
export interface CertificateStoreEntryDto {
  /** 存储位置稳定标识：`CurrentUser` / `LocalMachine`（文案前端 t()） */
  location: string;
  /** 存储名稳定标识：`My`（个人）/ `Root`（受信任的根） */
  store: string;
  subject: string;
  issuer: string;
  /** 主体简单名（通常 CN），列表主列 */
  subjectCn: string;
  thumbprint: string;
  serialNumber: string;
  /** 生效时间（ISO 字符串） */
  notBefore: string;
  /** 到期时间（ISO 字符串） */
  notAfter: string;
  /** 距今天数：> 0 未到期，0 今天到期，< 0 已过期 */
  daysLeft: number;
  hasPrivateKey: boolean;
  /** 备用名称里的 DNS 名（逗号分隔，可能为空串） */
  san: string;
}

/** `native.CertificateScanStores` 结果 */
export interface CertificateScanResult {
  items: CertificateStoreEntryDto[];
  /** 不在白名单、被宿主跳过的范围字符串（正常应为空） */
  skippedScopes: string[];
  scannedAtMs: number;
}

/** 开发证书摘要（`native.DevCert*` 的返回元素） */
export interface DevCertInfoDto {
  /** SHA-1 指纹（大写无分隔符）—— 全页按它定位证书 */
  thumbprint: string;
  subject: string;
  /** 主体简单名（通常 CN），列表主列 */
  subjectCn: string;
  issuer: string;
  /** 是否 CA 证书（BasicConstraints CA=true） */
  isAuthority: boolean;
  /** 是否带私钥（带私钥才能继续签发或导出 PFX） */
  hasPrivateKey: boolean;
  /** 是否已装进当前用户的「受信任的根」 */
  isTrusted: boolean;
  /** 生效时间（`yyyy-MM-dd HH:mm`） */
  notBefore: string;
  /** 到期时间（`yyyy-MM-dd HH:mm`） */
  notAfter: string;
  /** 距今天数：> 0 未到期，0 今天到期，< 0 已过期 */
  daysLeft: number;
  serialNumber: string;
  /** 主题备用名称（DNS 与 IP 混排） */
  san: string[];
  /** 签名算法友好名（如 `sha256RSA`） */
  signatureAlgorithm: string;
  /** RSA 公钥位数，非 RSA 为 0 */
  keySize: number;
}

/** `native.DevCertListAuthorities` / `DevCertListIssued` 结果 */
export interface DevCertListResult {
  items: DevCertInfoDto[];
}

/**
 * 导出证书的格式。
 *
 * 🔴 **没有 `key`**：Windows 上把私钥单独导成 PKCS#8 走不通 ——
 * `RSA.Create` 生成的 CNG 密钥导出策略为 None，经 `CopyWithPrivateKey`
 * 组合后也不支持参数级导出（`ExportPkcs8PrivateKeyPem()` 一律抛
 * 「不支持请求的操作」，宿主自检 `cert/export` 已实测）。私钥一律走 PFX。
 */
export type DevCertExportFormat = 'pfx' | 'cer' | 'pem';

/** 一条程序集引用（AssemblyRef 表） */
export interface AsmRefDto {
  name: string;
  version: string;
}

/** 一个类型的摘要（树形展示用） */
export interface AsmTypeDto {
  namespace: string;
  name: string;
  /** `class` / `static-class` / `interface` / `struct` / `enum` / `delegate` */
  kind: string;
  /** `public` / `internal` / `nested-public` / `nested-internal` */
  visibility: string;
  /** 基类型完整名（无基类型为空串） */
  baseType: string;
  methods: number;
  fields: number;
  properties: number;
  events: number;
  nested: AsmTypeDto[];
}

/** `native.AssemblyInspect` 结果 —— .NET 程序集只读解析 */
export interface AsmInspectResultDto {
  fileName: string;
  fileSizeBytes: number;
  /** `x64` / `x86` / `AnyCPU` / `AnyCPU-32bit-preferred` / `arm64` … */
  machine: string;
  isManaged: boolean;
  isLibrary: boolean;
  metadataVersion: string;
  assemblyName: string;
  assemblyVersion: string;
  culture: string;
  publicKeyToken: string;
  fileVersion: string;
  productVersion: string;
  company: string;
  product: string;
  fileDescription: string;
  targetFramework: string;
  references: AsmRefDto[];
  types: AsmTypeDto[];
  attributes: string[];
  typeCount: number;
  namespaceCount: number;
  typesTruncated: boolean;
  elapsedMs: number;
}

/** 单个防火墙配置文件状态（`native.FwGetStatus`） */
export interface FwProfileStatusDto {
  enabled: boolean;
  /** `allow` / `block` */
  defaultInboundAction: string;
  defaultOutboundAction: string;
  blockAllInboundTraffic: boolean;
}

/** `native.FwGetStatus` 结果 */
export interface FwStatusDto {
  domain: FwProfileStatusDto;
  private: FwProfileStatusDto;
  public: FwProfileStatusDto;
  /** 当前活动配置文件位掩码（1 域 / 2 专用 / 4 公用） */
  activeProfiles: number;
  ruleCount: number;
}

/** 单条防火墙规则（`native.FwListRules`） */
export interface FwRuleDto {
  key: string;
  name: string;
  description: string;
  groupName: string;
  applicationName: string;
  serviceName: string;
  /** 6 TCP / 17 UDP / 1 ICMPv4 / 58 ICMPv6 / 256 任意 */
  protocol: number;
  protocolName: string;
  localPorts: string;
  remotePorts: string;
  localAddresses: string;
  remoteAddresses: string;
  /** `in` / `out` */
  direction: string;
  /** `allow` / `block` */
  action: string;
  enabled: boolean;
  /** 生效配置文件位掩码 */
  profiles: number;
  /** 集合中同名规则数（删除按名字进行，会一并删除） */
  sameNameCount: number;
}

/** `native.FwListRules` 结果 */
export interface FwRulesResultDto {
  items: FwRuleDto[];
  total: number;
  truncated: boolean;
}

/** 单条 IIS 站点（`native.IisGetOverview`） */
export interface IisSiteDto {
  id: number;
  name: string;
  /** `started` / `stopped` */
  state: string;
  appPoolName: string;
  physicalPath: string;
  /** `protocol://host:port` 列表 */
  bindings: string[];
}

/** 单条 IIS 应用池（`native.IisGetOverview`） */
export interface IisAppPoolDto {
  name: string;
  /** `started` / `stopped` */
  state: string;
  /** `v4.0` / `v2.0` / 空串 = 无托管代码 */
  runtimeVersion: string;
  /** `integrated` / `classic` */
  pipelineMode: string;
  /** `OnDemand` / `AlwaysRunning` */
  startMode: string;
  workerProcesses: number;
}

/** `native.IisGetOverview` 结果 */
export interface IisOverviewDto {
  version: string;
  sites: IisSiteDto[];
  appPools: IisAppPoolDto[];
}

/** 批量重命名规则链选项（`native.BatchRenamePreview/Execute` 入参） */
export interface BatchRenameOptions {
  folder: string;
  includeSubfolders: boolean;
  /** 通配模式，如 `*.jpg`；空串等价 `*` */
  searchPattern: string;
  find: string;
  useRegex: boolean;
  replace: string;
  /** 序号规则：`{n}` 占位（无占位符时追加尾部） */
  numberEnable: boolean;
  numberStart: number;
  numberStep: number;
  numberDigits: number;
  /** 日期规则：`{date:格式}` 占位 */
  dateEnable: boolean;
  datePattern: string;
  /** 日期优先取 EXIF 拍摄时间（仅 JPEG），退回文件修改时间 */
  exifEnable: boolean;
  /** `none` / `upper` / `lower` */
  caseMode: string;
  sanitizeIllegal: boolean;
}

/** 批量重命名单条判定 */
export interface BatchRenameEntry {
  original: string;
  newName: string;
  /** `ok` / `unchanged` / `error` */
  status: string;
  /** 稳定错误码：invalidChars / reservedName / pathTooLong / duplicateTarget / targetExists / regex */
  error: string;
}

/** `native.BatchRenamePreview` / `native.BatchRenameExecute` 结果 */
export interface BatchRenameOutcome {
  folder: string;
  total: number;
  changed: number;
  entries: BatchRenameEntry[];
  /** 撤销清单 JSON 路径；没有可执行条目时为空串 */
  undoFile: string;
}

/** `native.BatchRenameUndo` 结果 */
export interface BatchRenameUndoResult {
  restored: number;
  /** 恢复失败条目（`新名: 系统消息`） */
  errors: string[];
}

/** 事件日志单条条目（`native.EventLogQuery` 的元素） */
export interface EventLogEntryDto {
  /** 记录在日志中的原始索引 */
  index: number;
  /** 写入时间（ISO 字符串） */
  time: string;
  /** `Error` / `Warning` / `Information` / `SuccessAudit` / `FailureAudit` */
  level: string;
  source: string;
  instanceId: number;
  /** 消息全文（超长被宿主截断，见页面说明） */
  message: string;
}

/** `native.EventLogQuery` 结果 */
export interface EventLogQueryResult {
  logName: string;
  totalHits: number;
  page: number;
  totalPages: number;
  items: EventLogEntryDto[];
}

/** `native.HexFileOpen` 结果 */
export interface HexFileInfoDto {
  path: string;
  size: number;
}

/** `native.HexFileRead` 结果（字节以 Base64 表示） */
export interface HexChunkDto {
  offset: number;
  base64: string;
  length: number;
}

/** `native.HexFileSearch` 结果 */
export interface HexSearchResultDto {
  /** 命中偏移（升序，最多 500 条） */
  offsets: number[];
  /** true 表示达到上限还有更多（可从末尾续扫） */
  truncated: boolean;
  /** 本次扫描覆盖的字节数 */
  scanned: number;
}

/** Bundle 分析的单个文件条目（`native.BundleStatsScan` 的元素） */
export interface BundleFileEntryDto {
  /** 相对路径（正斜杠分隔） */
  path: string;
  /** 字节数 */
  size: number;
}

/** `native.BundleStatsScan` 结果 */
export interface BundleScanResultDto {
  folder: string;
  totalBytes: number;
  fileCount: number;
  /** 文件数达到上限被截断 */
  truncated: boolean;
  /** 被用户停止（files 是已收集的部分结果） */
  canceled?: boolean;
  files: BundleFileEntryDto[];
}

/** 许可证清单的单个依赖条目（`native.LicenseListScan` 的元素） */
export interface LicenseEntryDto {
  name: string;
  version: string;
  /** 许可证表达式 / URL / "LicenseFile" 占位；空 = 未声明 */
  license: string;
  /** 取值来源：manifest / licenseFile / nuspec / nuspecUrl / unknown */
  source: string;
  path: string;
}

/** `native.LicenseListScan` 结果 */
export interface LicenseScanResultDto {
  folder: string;
  totalCount: number;
  items: LicenseEntryDto[];
}

/** `native.SignatureGenerateKeyPair` 结果 */
export interface SignatureKeyPairDto {
  algo: string;
  privatePem: string;
  publicPem: string;
  privateJwk: string;
  publicJwk: string;
}

/** `native.RedisConnect` 结果 */
export interface RedisConnectResultDto {
  connectionId: string;
  host: string;
  port: number;
  database: number;
  version: string;
  latencyMs: number;
  keyCount: number;
}

/** `native.RedisScan` 结果 */
export interface RedisScanResultDto {
  /** 下一页游标；0 表示已扫完 */
  nextCursor: number;
  keys: string[];
  finished: boolean;
  count: number;
}

/** `native.RedisGet` 结果 */
export interface RedisKeyDetailDto {
  key: string;
  /** string / hash / list / set / sortedset … */
  type: string;
  /** 剩余秒数；-1 表示永久 */
  ttlSeconds: number;
  /** 渲染后的值文本 */
  text: string;
  shown: number;
  truncated: boolean;
}

/** `native.RedisSet` 结果 */
export interface RedisSetResultDto {
  created: boolean;
  key: string;
  ttlSeconds: number;
}

/** `native.RedisDelete` 结果 */
export interface RedisDeleteResultDto {
  deleted: number;
  requested: number;
}

/** `native.RedisTtl` 结果 */
export interface RedisTtlResultDto {
  applied: boolean;
  key: string;
  seconds: number;
}

/** `native.RedisCommand` 结果 */
export interface RedisCommandResultDto {
  command: string;
  text: string;
  elapsedMs: number;
  isError: boolean;
}

/** `native.GifFramesInspect` 结果 */
export interface GifInfoDto {
  totalFrames: number;
  width: number;
  height: number;
  /** 总时长（按帧延时累加，毫秒） */
  durationMs: number;
  sizeBytes: number;
}

/** 拆出的一帧 */
export interface GifFrameDto {
  /** 帧序号（1 起） */
  index: number;
  delayMs: number;
  path: string;
  width: number;
  height: number;
}

/** `native.GifFramesSplit` 结果 */
export interface GifSplitResultDto {
  totalFrames: number;
  fromFrame: number;
  toFrame: number;
  outputDirectory: string;
  frames: GifFrameDto[];
}

/** `native.GifFramesCompose` 结果 */
export interface GifComposeResultDto {
  frameCount: number;
  path: string;
  width: number;
  height: number;
  sizeBytes: number;
}

/** `native.RuntimesCollect` 里的可执行文件信息 */
export interface RuntimeExecutableDto {
  found: boolean;
  path: string;
  version: string;
}

/** 已装 .NET SDK */
export interface RuntimeSdkDto {
  version: string;
  basePath: string;
}

/** 已装 .NET 共享运行时 */
export interface RuntimeSharedDto {
  name: string;
  version: string;
  basePath: string;
}

/** PATH 中命中 dotnet.exe / node.exe 的目录 */
export interface RuntimePathHitDto {
  kind: string;
  directory: string;
  fullPath: string;
  /** 是否为该工具在 PATH 中的第一个命中项（实际生效） */
  active: boolean;
  order: number;
}

/** PATH 冲突 */
export interface RuntimeConflictDto {
  kind: string;
  reason: string;
  paths: string[];
  winner: string;
}

/** 相关环境变量 */
export interface RuntimeEnvVarDto {
  name: string;
  value: string;
}

/** `native.RuntimesCollect` 结果 */
export interface RuntimesCollectResultDto {
  dotnet: RuntimeExecutableDto;
  sdks: RuntimeSdkDto[];
  sharedRuntimes: RuntimeSharedDto[];
  node: RuntimeExecutableDto;
  npmVersion: string;
  pathHits: RuntimePathHitDto[];
  conflicts: RuntimeConflictDto[];
  envVars: RuntimeEnvVarDto[];
  nvmVersions: string[];
  dotnetInstallRoot: string;
  nodeInstallRoots: string[];
}

/** `native.JwtSign` 结果（JWT 非对称签发） */
export interface JwtSignResultDto {
  /** Base64URL 签名（JWS 第三段，无填充） */
  signature: string;
  /** 实际使用的算法（RS256 / PS384 / ES512 …） */
  algorithm: string;
  /** 密钥描述（如 RSA-2048 / ECDSA-P-256） */
  keyInfo: string;
}

/** `native.SignatureSign` 结果 */
export interface SignatureSignResultDto {
  signatureBase64: string;
  signatureHex: string;
  /** 密钥描述（如 RSA-2048） */
  keyInfo: string;
  /** 实际使用的填充 / 编码（pss / pkcs1 / asn1） */
  padding: string;
  hash: string;
}

/** `native.SignatureVerify` 结果 */
export interface SignatureVerifyResultDto {
  valid: boolean;
  /** 命中的方案（rsa-pss / rsa-pkcs1 / ecdsa-asn1 / ecdsa-raw） */
  matched: string;
  tried: string[];
}

/** 占用文件的进程（`native.FileLockFind` 的元素，Restart Manager） */
export interface FileLockProcessDto {
  pid: number;
  name: string;
  /** console / windows / service / explorer / other */
  type: string;
  restartable: boolean;
  appStatus: number;
}

/** `native.FileLockFind` 结果 */
export interface FileLockQueryResultDto {
  filePath: string;
  lockerCount: number;
  lockers: FileLockProcessDto[];
}

/** `native.FileLockKill` 结果 */
export interface FileLockKillResultDto {
  killed: number[];
  errors: string[];
  /** 结束后仍占用该文件的进程数 */
  remainingLockers: number;
}

/** `native.WebServerDetect` 结果 */
export interface WebServerDetectDto {
  /** nginx.exe 路径；null = 未安装 */
  nginxPath: string | null;
  caddyPath: string | null;
}

/** `native.WebServerValidate` 结果 */
export interface WebServerValidateResultDto {
  engine: string;
  /** 本机是否装了该引擎（false = 未做真校验，前端应走结构校验） */
  available: boolean;
  ok: boolean;
  /** 校验器输出原文 */
  output: string;
  exePath: string | null;
  exitCode: string | null;
}

/** 远程域名证书巡检的一条结果（`native.CertificateProbeHosts` 的元素） */
export interface CertificateProbeEntryDto {
  host: string;
  port: number;
  ok: boolean;
  /**
   * 失败原因的稳定码：`timeout` / `connect` / `handshake` / `noCertificate` / `failed`；
   * 成功时为 null。文案前端按词条渲染。
   */
  errorCode?: string | null;
  /** 失败原因的系统原文（仅作技术细节展示） */
  errorDetail?: string | null;
  subject: string;
  issuer: string;
  subjectCn: string;
  thumbprint: string;
  /** 到期时间（ISO 字符串）；失败时为空串 */
  notAfter: string;
  daysLeft: number;
  /** 协商出的 TLS 协议版本（如 `Tls13`） */
  protocol: string;
  san: string;
  /** 链校验问题：空串 = 通过 */
  policyErrors: string;
}

/** `native.CertificateProbeHosts` 结果 */
export interface CertificateProbeResult {
  items: CertificateProbeEntryDto[];
  elapsedMs: number;
  /** 输入条数超过上限被截断 */
  truncated: boolean;
}

/** 启动项信息（`native.ListStartupItems` 返回的元素） */
export interface StartupItem {
  name: string;
  command: string;
  /** 从命令行解析出的可执行文件路径（解析不出的条目不列出） */
  path: string;
  /** 该条目所在注册表路径（可能是 Policies\Explorer\Run 或 WOW6432Node 下的一条） */
  registryPath: string;
  allUsers: boolean;
  enabled: boolean;
}

/** 文件详细信息（`native.GetFileDetails` 返回；字段对照旧 `FileDetailInfo`） */
export interface FileDetails {
  /** 文件类型受控标识：exe / dll / lnk / bat / 扩展名 / unknown（文案由前端词条渲染） */
  fileType: string;
  fileVersion: string;
  productName: string;
  productVersion: string;
  legalCopyright: string;
  language: string;
  originalFilename: string;
  description: string;
  location: string;
  /** 已格式化的大小，如 `1.23 MB` */
  size: string;
  creationTime: string;
  lastWriteTime: string;
  lastAccessTime: string;
  isReadOnly: boolean;
}

/** 进程信息（`native.ListProcesses` 返回的元素） */
export interface ProcessInfo {
  id: number;
  name: string;
  path: string;
  /** 内存字节数 */
  memory: number;
  /** 命令行全文；读不到（权限不足的系统 / 他人进程）时为空串 */
  commandLine: string;
  /** 父进程 ID；读不到时为 0 */
  parentId: number;
  /** 父进程名称；父进程已退出或读不到时为空串 */
  parentName: string;
  /** 启动时间（Unix 毫秒）；读不到时为 0 */
  startTimeMs: number;
}

/** 时区信息（`native.ListTimeZones` 返回的元素） */
export interface TimeZoneItem {
  displayName: string;
  id: string;
}

/** `native.ListTimeZones` 的结果 */
export interface TimeZoneListResult {
  timezones: TimeZoneItem[];
  localDisplayName: string;
  utcDisplayName: string;
}

/** `native.ConvertTimestamp` 的结果（时间戳 → 日期时间全量状态） */
export interface TimestampConvertResult {
  timestamp: number;
  isInputInvalid: boolean;
  year: number;
  month: number;
  day: number;
  hour: number;
  minute: number;
  second: number;
  /** 夏令时状态受控标识：ambiguous / daylight / supported / none（文案由前端词条渲染） */
  dstState: string;
  dstOffsetValue: string;
  dstLocalDateTime: string;
  dstUtcDateTime: string;
  dstUtcTicks: string;
  minTimestamp: number;
  maxTimestamp: number;
}

/** 已安装软件信息（`native.ListInstalledApps` 返回的元素） */
export interface InstalledApp {
  id: string;
  displayName: string;
  displayVersion: string;
  publisher: string;
  installLocation: string;
  installDate: string;
  sizeBytes: number;
  size: string;
  isSystem: boolean;
  uninstallString: string;
  /**
   * 图标来源路径（注册表 `DisplayIcon`，MSI 包回退 `ProductIcon`），已由宿主
   * 去引号 / 去图标索引 / 展开环境变量。可能为空 —— 为空时前端用程序目录兜底。
   */
  iconPath: string;
}

/** `native.GetFileIcons` 返回的元素：一个「来源路径 → 图标 data URI」映射 */
export interface FileIconItem {
  /** 前端原样回传的来源路径（宿主不改写，供前端查表） */
  path: string;
  /** `data:image/png;base64,…`；提取失败时是宿主兜底图标，不会是空串 */
  dataUri: string;
}

/** `file` 域宿主对象契约（对应 C# `FileBridge`） */
export interface RawFileApi {
  /** 判断路径是否存在，并区分文件 / 目录 */
  Exists(path: string): Promise<string>;
  /** 读取文本文件（自动识别 BOM，无 BOM 按 UTF-8） */
  ReadText(path: string): Promise<string>;
  /** 读取文件并返回 Base64（供图片等二进制内容使用） */
  ReadBase64(path: string): Promise<string>;
  /** 写入文本文件（UTF-8 无 BOM，自动创建上级目录） */
  WriteText(path: string, content: string): Promise<string>;
  /** 列出目录内容 */
  List(path: string): Promise<string>;
  /** 取路径详细信息 */
  GetInfo(path: string): Promise<string>;
  /** 取系统特殊目录绝对路径：desktop / documents / downloads / pictures / appdata / localappdata / temp */
  GetSpecialFolder(name: string): Promise<string>;
  /** 弹出系统"打开文件"对话框 */
  PickOpen(optionsJson: string): Promise<string>;
  /** 弹出系统"选择文件夹"对话框 */
  PickFolder(optionsJson: string): Promise<string>;
  /** 弹出系统"另存为"对话框 */
  PickSave(optionsJson: string): Promise<string>;
  /** 返回系统可用编码列表 */
  GetEncodings(): Promise<string>;
  /** 批量文本查找/替换/还原备份（参数为 TextReplaceParams 的 JSON 字符串） */
  TextReplace(paramsJson: string): Promise<string>;
  /** 解码证书字符串（Base64/PEM/PFX），返回详情 */
  DecodeCertificate(data: string, password: string): Promise<string>;
  /** 读取证书文件并解码 */
  ParseCertificateFile(path: string): Promise<string>;
}

// native 域

/** `native.OpenExternal` 的结果 */
export interface OpenExternalResult {
  url: string;
}

/** `native.UpdateCheckNow` 的结果 */
export interface UpdateCheckResult {
  /** 是否有新版本 */
  hasUpdate: boolean;
  /** 当前程序集版本（三段） */
  currentVersion: string;
  /** 最新版本号（无更新时为空串） */
  latestVersion: string;
  /** Gitee Release 页地址（无更新时为空串） */
  releaseUrl: string;
  /** Release 描述节选（无更新时为空串） */
  notes: string;
  /** 附件 zip 直链（没有附件或无更新时为空串） */
  downloadUrl: string;
}

/** `native.CopyText` 的结果 */
export interface CopyTextResult {
  length: number;
}

/** `native.ReadClipboardText` 的结果 */
export interface ClipboardTextResult {
  text: string;
}

/** `native.ListInstalledFonts` 的结果 */
export interface InstalledFontDto {
  name: string;
}

export interface InstalledFontsResult {
  fonts: InstalledFontDto[];
}

/** `native.ReadScreenZoom` 的单个像素 */
export interface ZoomPixelDto {
  x: number;
  y: number;
  hex: string;
}

/** `native.ReadScreenZoom` 的结果 */
export interface ScreenZoomResult {
  ok: boolean;
  size: number;
  imageBase64: string;
  cursorX: number;
  cursorY: number;
  clamped: boolean;
  pixels: ZoomPixelDto[];
  error?: string;
}

/** `native.ReadClipboardImage` 的结果 */
export interface ClipboardImageResult {
  /** PNG 的 Base64；无图片时为空串 */
  base64: string;
}

/**
 * `native.StartColorPicker` / `native.CancelColorPicker` 的结果。
 *
 * `ended` 只在取消路径出现：表示"确实结束了一个进行中的会话"，
 * 无会话时取消也回 `ok:true`（`ended:false`），便于页面无脑调用。
 */
export interface ColorPickerStateResult {
  /** 取色会话是否进行中 */
  active: boolean;
  /** 本次调用是否真的结束了一个会话（仅取消路径有） */
  ended?: boolean;
}

/** `native.UpdatePickerOverlay` 的结果 */
export interface PickerOverlayResult {
  /** 文案是否被采纳（取色会话已结束时为 `false` —— 属正常情况，不是错误） */
  applied: boolean;
}

/** `native.FindKeytoolPath` 的结果 */
export interface KeytoolPathResult {
  path: string;
}

/** `native.GenerateKeystore` 的结果 */
export interface KeystoreGenerateResult {
  exitCode: number;
  output: string;
  error: string;
}

/** `native.GenerateKeystore` 的入参 */
export interface KeystoreGenerateInput {
  alias: string;
  keyPassword: string;
  storePassword: string;
  validityYears: string;
  commonName: string;
  organizationalUnit: string;
  organization: string;
  city: string;
  state: string;
  country: string;
  outputPath: string;
  keytoolPath: string;
}

/** `native.WindowAction` 的结果 */
export interface WindowActionResult {
  action: string;
  isMaximized: boolean;
}

/** 窗口动作取值（大小写不敏感） */
export type WindowAction =
  "minimize" | "toggleMaximize" | "hideToTray" | "close";

/** `native.StartMouseKeyRecord` 的结果 */
export interface MouseKeyRecordResult {
  /** 是否已进入录制态（钩子装好且窗口已按需隐藏） */
  recording: boolean;
}

/** `native.StopMouseKeyRecord` 的结果 */
export interface MouseKeyStopResult {
  recording: boolean;
  /** 本次录制累积的脚本文本（逐行，格式见 `MockScriptFormat`） */
  script: string;
  /** 停止前是否真的在录制（幂等调用时为 `false`） */
  wasRecording: boolean;
}

/** `native.PlayMouseKeyScript` 的结果 */
export interface MouseKeyPlayResult {
  /** 是否已开始回放（结果经消息回推） */
  playing: boolean;
}

/** `native.MouseKeyState` 的结果 —— 页面挂载时对齐界面用 */
export interface MouseKeyStateResult {
  recording: boolean;
  playing: boolean;
}

/** 数据库当前生效状态（脱敏）。 */
export interface DatabaseSnapshot {
  configured: boolean;
  provider: string;
  /** 脱敏后的目标描述（不含口令） */
  description: string;
  /** 配置来源（`环境变量` / `appsettings.json` 路径 / `未配置`） */
  source: string;
  /** 未配置时的原因词条键（宿主只回 key，文案由前端渲染） */
  problemKey?: string | null;
  /** 未配置词条的占位符参数 */
  problemParams?: Record<string, string> | null;
}

/** `native.GetAppSettings` 的结果。 */
export interface AppSettingsResult {
  /** 配置文件绝对路径 */
  path: string;
  /** 文件当前是否存在（不存在时保存会新建） */
  exists: boolean;
  /**
   * **设置页管理的全部段**的整树：
   * `App` / `Features` / `Ffmpeg` / `Adb` / `Music` / `Database` / `AiApiKeys`。
   *
   * 🔴 v3 起**含敏感段原值**（`Database:ConnectionString` 的明文口令、`AiApiKeys` 的密钥）。
   * 设置页是 `appsettings.json` 的**唯一视图**，值必须原样回显才能编辑 ——
   * 详见 `NativeBridge.Settings.cs` 的能力边界说明（v2 的 `sensitive` 脱敏快照已撤销）。
   */
  sections: Record<string, unknown>;
  /** 数据库状态 */
  database: DatabaseSnapshot;
}

/** `native.SaveAppSettings` 的结果。 */
export interface SaveAppSettingsResult {
  saved: boolean;
  /** 实际写入的段名（非白名单键会被宿主忽略） */
  applied: string[];
  path: string;
}

/** `native.TestAiConnect` 的结果。 */
export interface AiConnectTestResult {
  ok: boolean;
  latencyMs: number;
  /** 测通时返回的模型 ID（最多 12 个） */
  models?: string[];
  /**
   * 兜底文本：外部 API 的真实错误（属数据，不翻译）或英文短句。
   * 🔴 有 `messageKey` 时**优先按词条渲染**，不要直接显示本字段。
   */
  message: string;
  /** 结果文案的词条键（如 `pages.settings.ai.connected`） */
  messageKey?: string | null;
  /** 词条占位符参数 */
  messageParams?: Record<string, string | number>;
}

/** `native.TestDatabaseConnection` 的结果。 */
export interface DatabaseTestResult {
  ok: boolean;
  latencyMs: number;
  /** 兜底文本（异常原文属数据）；有 `messageKey` 时优先按词条渲染 */
  message: string;
  /** 结果文案的词条键 */
  messageKey?: string | null;
  /** 词条占位符参数 */
  messageParams?: Record<string, string | number>;
}

/** `native.GetAboutInfo` 的结果。 */
export interface AboutInfo {
  /** 应用版本（Major.Minor.Patch） */
  version: string;
  dotnet: string;
  os: string;
  /** WebView2 运行时版本；取不到时为空串，并给出 `webview2Key` */
  webview2: string;
  /** 非空时表示 `webview2` 应改按此词条渲染（如 `pages.settings.about.unknown`） */
  webview2Key?: string | null;
  site: string;
  license: string;
}

/** `native.CheckToolPath` 的结果。 */
export interface ToolPathCheckResult {
  exists: boolean;
  /** 路径虽存在但文件名不是预期 exe 时为 false */
  looksRight?: boolean;
  /** 兜底文本；有 `messageKey` 时优先按词条渲染 */
  message: string;
  /** 结果文案的词条键（如 `pages.settings.tools.pathRequired`） */
  messageKey?: string | null;
  /** 词条占位符参数（如 `{ expected }`） */
  messageParams?: Record<string, string | number> | null;
}

/** 一条 AI 供应商（内置或自定义）。 */
export interface AiProviderEntry {
  /** 供应商键（用户起名；同时是 `AiApiKeys` 里的键） */
  name: string;
  /** 显示名（内置项是中文名） */
  label: string;
  /** 内置供应商不可改基地址、不可删除 */
  builtIn: boolean;
  baseUrl: string;
  /** 内置项基地址来自代码常量（界面只读展示生效值） */
  editableBaseUrl: boolean;
  /** 自定义项的默认模型名 */
  model?: string;
  /** 是否已配置 API Key（只回布尔，不回明文） */
  configured: boolean;
}

/** `native.ListAiProviders` 的结果。 */
export interface AiProviderListResult {
  providers: AiProviderEntry[];
}

/** 供应商预置模板（一键填充基地址用）。 */
export interface AiProviderTemplate {
  /** 显示名对应的词条键（前端按当前语言渲染） */
  labelKey: string;
  /** 预置键（空串 = 让用户自己起名） */
  key: string;
  baseUrl: string;
  model: string;
  /** 该模板对应的键已在注册表里（避免重复添加） */
  builtIn: boolean;
}

/** `native.ListAiProviderTemplates` 的结果。 */
export interface AiProviderTemplateResult {
  templates: AiProviderTemplate[];
}

/** `native.SaveAiProvider` 的结果。 */
export interface SaveAiProviderResult {
  saved: boolean;
  applied: string[];
  name: string;
}

/** 一条已注册的全局热键（对应 C# 的 `GlobalHotkey`） */
export interface GlobalHotkeyInfo {
  /** 用途标识，如 `activate-window` */
  name: string;
  /** 展示文本，如 `Ctrl + Alt + Y` */
  display: string;
  /** 主键名，如 `Y` */
  key: string;
  /** 修饰键，如 `Control, Alt` */
  modifiers: string;
}

/** `native.GetHotkeys` 的结果 */
export interface HotkeyListResult {
  hotkeys: GlobalHotkeyInfo[];
}

/** `native.NewWindow` 的结果 */
export interface NewWindowResult {
  /** 新窗口的初始路由 */
  route: string;
  /** 打开后应用内的窗口总数 */
  windowCount: number;
}

/**
 * 桌面日历挂件的尺寸档位（对应宿主 `CalendarWidgetPresets`）。
 *
 * 🔴 三档是产品语义：`compact` 只留日期与干支，`standard` 加宜忌与三行小字，
 * `full` 是日历页「选中日详情」的全套字段。
 */
export type CalendarWidgetPreset = "compact" | "standard" | "full";

/**
 * 桌面日历挂件状态（`native.CalendarWidget*`，见宿主 `Widgets/CalendarWidgetManager.cs`）。
 *
 * 🔴 `available` 目前恒为 `true`：挂件是宿主内建能力，浏览器直开时调用本身就会
 *    抛 `HostUnavailableError`，不需要再用字段表达"宿主有没有这个功能"。
 * 🔴 2026-11-14 起挂件不置顶；档位与「启动时显示」既可在系统设置页设置，
 *    也可在挂件右键菜单设置，两处共用同一份持久化偏好。
 */
export interface CalendarWidgetState {
  /** 宿主是否提供挂件能力（保留字段，恒为 true） */
  available: boolean;
  /** 挂件窗口当前是否可见 */
  visible: boolean;
  /** 当前尺寸档位（宿主侧已归一化：compact / standard / full） */
  preset: CalendarWidgetPreset;
  /** 是否随宿主启动自动显示（默认 false，需用户显式开启） */
  autoShow: boolean;
  /** 挂件是否显示天气条（设置页与挂件右键菜单共用一份偏好） */
  weatherEnabled: boolean;
  /** 天气城市名（宿主侧已归一化；空串不会出现，未设置时为默认城市） */
  weatherCity: string;
}

/**
 * 灵动岛吸附位置（对应宿主 `IslandAnchor`）。
 *
 * 四档是"锚点边固定、向屏幕内侧生长"的产品语义：top/bottom 垂直生长，
 * left/right 水平生长；展开时收起与展开共用同一条锚点边。
 */
export type DynamicIslandAnchor = "top" | "bottom" | "left" | "right";

/**
 * 灵动岛状态（`native.DynamicIsland*`，见宿主 `DynamicIsland/DynamicIslandManager.cs`）。
 *
 * 岛本体是宿主侧纯 XAML 窗口：吸附胶囊 → 悬停展开，音乐播放器为默认场景。
 */
export interface DynamicIslandState {
  /** 宿主是否提供灵动岛能力（保留字段，恒为 true） */
  available: boolean;
  /** 是否已启用（关闭时窗口隐藏且不再自动恢复） */
  enabled: boolean;
  /** 岛窗口当前是否可见 */
  visible: boolean;
  /** 当前吸附位置（宿主侧已归一化） */
  anchor: DynamicIslandAnchor;
}

/** `native.DynamicIslandSetPomodoro` 的入参 —— 番茄页每秒推送一次 */
export interface DynamicIslandPomodoroInput {
  /** 是否有进行中的番茄（页面卸载/重置时推 false） */
  active: boolean;
  /** 是否计时中（false = 暂停） */
  running: boolean;
  /** 阶段文案（已翻译好，岛直接显示） */
  phaseLabel: string;
  /** 剩余时间 `mm:ss` */
  remainingText: string;
  /** 进度 0~1（画进度环） */
  progress: number;
  /** 第几个番茄的文案（已翻译） */
  countText: string;
  /** 阶段结束后的提示文案（已翻译） */
  nextLabel: string;
}

/** 灵动岛快速搜索的一条工具条目 */
export interface DynamicIslandToolEntry {
  /** 工具名（已翻译） */
  name: string;
  /** 分组名（已翻译） */
  group: string;
  /** 前端路由（回车打开时回传） */
  route: string;
}

/** 清理页签：`file` 文件清理 / `registry` 注册表清理 */
export type CleanupTab = "file" | "registry";

/** 一条清理类别（对应 C# `CleanupCommand`，仅暴露前端需要的字段） */
export interface CleanupCommandItem {
  /** 在完整列表中的下标（后续扫描/清理均按此下标回指） */
  index: number;
  /** 稳定标识（英文 camelCase，如 `userTemp`）——前端按它查词条 */
  key?: string;
  /** 分组标识（`browser`/`dev`/`app`/`report`/`cache`/`misc`/`registry`） */
  group?: string;
  /** 初始是否勾选（不可逆项如"回收站"默认不勾选） */
  selected: boolean;
}

/** `native.CleanupListCommands` 的结果 */
export interface CleanupCommandListResult {
  commands: CleanupCommandItem[];
}

/** `native.CleanupToggleSelectAll` 的结果 */
export interface CleanupSelectAllResult {
  /** 切换后的勾选下标 */
  selected: number[];
}

/** 扫描结果明细（对应 C# `ScanResultDetailItem`） */
export interface CleanupDetailItem {
  name: string;
  /** 名称词条键（特殊项如回收站/系统还原点；有它时前端优先渲染词条） */
  nameKey?: string | null;
  fullPath: string;
  size: number;
  /** `File` 或 `Registry` */
  itemType: string;
  /** `File` / `Folder` / `Registry` */
  fileType: string;
}

/** 清理类别及其勾选的明细下标（`native.CleanupCleanStart` 的入参元素） */
export interface CleanupSelection {
  index: number;
  details: number[];
}

/** `native.CleanupOpenLocation` 的结果 */
export interface CleanupOpenResult {
  opened: boolean;
}

/** `native` 域宿主对象契约（对应 C# `NativeBridge`） */
/** 优化设置分组：`switch` 开关设置 / `behavior` 行为设置 / `win11` WIN11 专有 */
export type OptimizeGroup = "switch" | "behavior" | "win11";

/** 优化设置的取值类型 */
export type OptimizeSettingKind = "bool" | "int";

/** 一条优化设置（对应 C# `SettingDefinition` + 当前值） */
export interface OptimizeSetting {
  /** 标识（与旧 VM 的 `Tag` 一致，写入时回传；文案取 `pages.winsOptimizer.setting.<tag>`） */
  tag: string;
  group: OptimizeGroup;
  kind: OptimizeSettingKind;
  /** 当前值：开关为 boolean，下拉为 number（读取失败为 false / -1） */
  value: boolean | number;
}

/** `native.OptimizeReadSettings` 的结果 */
export interface OptimizeSettingsResult {
  settings: OptimizeSetting[];
  /** 当前系统是否 Windows 11 或更新（决定 WIN11 分组是否可用） */
  isWin11: boolean;
  computerName: string;
  /** 是否存在可撤销的写入前快照 */
  hasSnapshot: boolean;
  /** 快照生成时间（无快照时为 null） */
  snapshotAt: string | null;
}

/** `native.OptimizeApplySetting` 的结果 */
export interface OptimizeApplyResult {
  success: boolean;
  /** 设置项标识（成功时回传，提示文案由前端按词条渲染） */
  tag: string;
  /** 是否已自动重启资源管理器使其生效（仅「隐藏快捷方式小箭头」） */
  restartedExplorer: boolean;
}

/** `native.OptimizeCleanSystemJunk` 的结果 */
export interface CleanJunkResult {
  /** 是否全部步骤成功 */
  success: boolean;
  /** 清理成功的步骤标识（文案取 `pages.winsOptimizer.junkStep.<key>`） */
  doneKeys: string[];
  /** 失败 / 跳过的步骤 */
  failedSteps: { key: string; exitCode: number }[];
}

/** `native.OptimizeUndoLast` 的结果 */
export interface OptimizeUndoResult {
  success: boolean;
  /** 成功还原的注册表条目数 */
  restored: number;
  /** 还原失败的条目数 */
  failed: number;
}

/** 处理器摘要（对应 C# `ProcessorInfoDto`；文案由前端词条拼装） */
export interface ProcessorInfo {
  /** 逻辑处理器数量（读取失败时为 0） */
  count: number;
  /** 架构标识（x86 / ARM / IA-64 / x64 / ARM64；未知时为空串） */
  architecture: string;
  /** 处理器型号（读不到时为空串） */
  name: string;
}

/** 单块硬盘信息（对应 C# `DiskInfoDto`） */
export interface DiskInfo {
  name: string;
  format: string;
  total: string;
  available: string;
}

/** 系统信息（对应 C# `SystemInfoDto`） */
export interface SystemInfo {
  processor: ProcessorInfo;
  memory: string;
  /** 显卡列表（为空表示未识别到） */
  graphicsCards: string[];
  operatingSystem: string;
  /** 硬盘列表（为空表示未识别到） */
  hardDisks: DiskInfo[];
  /** 网卡列表（为空表示未识别到） */
  networkAdapters: string[];
}

/** `native.OptimizeGetSystemInfo` 的结果 */
export interface SystemInfoResult {
  info: SystemInfo;
}

/** 网络适配器信息（对应 C# `AdapterDto`） */
export interface NetworkAdapter {
  name: string;
  description: string;
  id: string;
  macAddress: string;
  ipAddresses: string[];
  subnetMasks: string[];
  gatewayAddresses: string[];
  dnsServers: string[];
}

/** `native.OptimizeListNetworkAdapters` 的结果 */
export interface NetworkAdapterListResult {
  adapters: NetworkAdapter[];
}

/** `native.OptimizeApplyNetwork` 的结果 */
export interface NetworkApplyResult {
  success: boolean;
  message: string;
  /** 命令原始输出（net.exe / netsh.exe） */
  output: string;
}

/** 文件夹共享操作结果 */
export interface ShareResult {
  success: boolean;
  message: string;
  shareName: string;
}

/** 系统优化可打开的原生工具 */
export type OptimizeSystemTool = "devmgmt" | "services" | "control";

/** 网络配置模式：`static` 自定义 IP / `dhcp` 自动获取 */
export type NetworkMode = "static" | "dhcp";

// 网络调试（TCP Socket / MQTT）

/** Socket 服务端状态（`native.SocketServerStart` / `SocketServerState` 的结果） */
export interface SocketServerStateResult {
  running: boolean;
  /** 实际监听地址（未启动时为空串） */
  address?: string;
  /** 实际监听端口（未启动时为 0；传 0 时宿主回落为 902） */
  port?: number;
}

/** Socket 客户端状态（`native.SocketClientStart` / `SocketClientState` 的结果） */
export interface SocketClientStateResult {
  on: boolean;
  connected: boolean;
  connId?: string;
}

/** Socket 服务端的一个已连接客户端 */
export interface SocketConnectionItem {
  /** 连接标识（自增计数；仅作不透明标识） */
  connId: string;
  ip: string;
  port: number;
}

/** `native.SocketServerClients` 的结果 */
export interface SocketServerClientsResult {
  clients: SocketConnectionItem[];
}

/** MQTT broker 状态 */
export interface MqttServerStateResult {
  running: boolean;
  /** 实际监听端口（传 0 时宿主回落为 902） */
  port?: number;
}

/** MQTT 客户端状态 */
export interface MqttClientStateResult {
  running: boolean;
  /** 实际连接端口（传 0 时宿主回落为 902） */
  port?: number;
}

/** MQTT broker 的一个已连接客户端 */
export interface MqttConnectionItem {
  clientId: string;
  endpoint: string;
}

/** `native.MqttServerClients` 的结果 */
export interface MqttServerClientsResult {
  clients: MqttConnectionItem[];
}

/** `native.SerialGetState` / `serial.state` 回推的状态 */
export interface SerialStateResult {
  open: boolean;
  /** `{PortName},{BaudRate},{Parity},{DataBits},{StopBits}`；未打开时为空串 */
  portText: string;
  /** 可用串口名（宿主侧已按字典序排序） */
  ports: string[];
  rxCount: number;
  txCount: number;
  paused: boolean;
}

/** `native.SerialOptions` 的结果（下拉候选，由宿主给出以保证与解析分支同源） */
export interface SerialOptionsResult {
  ports: string[];
  baudRates: string[];
  parities: string[];
  dataBitsOptions: string[];
  stopBitsOptions: string[];
}

/** `native.SerialConvertText` 的结果 */
export interface SerialConvertTextResult {
  text: string;
}

// 数据库同步（§6.45）

/**
 * 数据库类型。
 *
 * 数值与 C# `Yuandl.Entity.Enums.DatabaseSync.DatabaseTypeEnum` 严格对应
 * （宿主用 `System.Text.Json` 默认策略把枚举写成数字），改动必须成对。
 */
export type DatabaseTypeValue = 0 | 1 | 2 | 3 | 4 | 5;

/** 同步模式（C# `SyncModeEnum`）：0 只执行一次 / 1 定时同步 */
export type SyncModeValue = 0 | 1;

/** 同步内容（C# `SyncContentTypeEnum`）：0 仅表结构 / 1 仅数据 / 2 表结构和数据 */
export type SyncContentValue = 0 | 1 | 2;

/** 同步状态（C# `SyncStatusEnum`）：0 等待 / 1 同步中 / 2 完成 / 3 失败 / 4 已取消 */
export type SyncStatusValue = 0 | 1 | 2 | 3 | 4;

/**
 * 数据库连接配置（C# `DatabaseConnectionConfig`）。
 *
 * ⚠️ 宿主序列化器开了 `IgnoreNullCondition`（`BridgeJson.Api`），
 * 因此可空字段在 JSON 里**可能整个缺失**，故这里一律标成可选。
 */
export interface DatabaseConnectionConfigDto {
  name: string;
  databaseType: DatabaseTypeValue;
  connectionString: string;
  server: string;
  port: number;
  database: string;
  username: string;
  password: string;
  /** 额外连接参数 */
  options: Record<string, string>;
  /** 宿主 `DateTime` → ISO 串 */
  createTime: string;
  modifyTime?: string | null;
  isEnabled: boolean;
  /** 是否集成安全（Windows 认证） */
  integratedSecurity?: boolean | null;
  originalConnectionString?: string | null;
  useSSL?: boolean | null;
  /** 连接超时（秒）；未配置时宿主测试连接兜底 15 秒 */
  connectionTimeout?: number | null;
  charset?: string | null;
}

/** 数据库同步任务配置（C# `DatabaseSyncConfig`） */
export interface DatabaseSyncConfigDto {
  /** 0 表示尚未落库（新建未保存） */
  id: number;
  name: string;
  description?: string | null;
  sourceDatabase: DatabaseConnectionConfigDto;
  targetDatabase: DatabaseConnectionConfigDto;
  syncMode: SyncModeValue;
  syncContent: SyncContentValue;
  /** 勾选后先删除目标表再重建 */
  forceRebuild: boolean;
  /** 定时同步间隔（分钟） */
  intervalMinutes: number;
  /** 计划开始时间，`TimeSpan` → `"HH:mm:ss"` */
  startTime?: string | null;
  /** 计划结束时间 */
  endTime?: string | null;
  tables: string[];
  excludeTables: string[];
  handlePrimaryKeyConflict: boolean;
  conflictResolutionStrategy: number;
  useTransaction: boolean;
  batchSize: number;
  isEnabled: boolean;
  createTime: string;
  modifyTime?: string | null;
  lastSyncTime?: string | null;
  nextSyncTime?: string | null;
  status: SyncStatusValue;
  /** 派生属性：`status === 1` */
  isSyncing: boolean;
}

/** 单个属性差异（C# `DifferenceField`） */
export interface DifferenceFieldDto {
  /** type / nullable / primaryKey / length / scale / defaultValue / description */
  key: string;
  /** 源库中的值（数据，不翻译） */
  source?: string | null;
  /** 目标库中的值（数据，不翻译） */
  target?: string | null;
}

/** 表差异（C# `TableDifference`） */
export interface TableDifferenceDto {
  tableName: string;
  /** added / removed / modified / same */
  status: string;
  /** 差异原因标识：targetMissing / sourceMissing / changed；空串表示无 */
  detailKind: string;
  detailFields: DifferenceFieldDto[];
  columnDifferences: ColumnDifferenceDto[];
}

/** 列差异（C# `ColumnDifference`） */
export interface ColumnDifferenceDto {
  tableName: string;
  columnName: string;
  sourceType: string;
  targetType: string;
  /** added / removed / modified / same */
  status: string;
  /** 差异原因标识：targetMissing / sourceMissing / changed；空串表示无 */
  detailKind: string;
  detailFields: DifferenceFieldDto[];
}

/** 差异统计（C# `DifferenceSummary`，只回计数，句子由前端拼） */
export interface DifferenceSummaryDto {
  addedTables: number;
  removedTables: number;
  modifiedTables: number;
  addedColumns: number;
  removedColumns: number;
  modifiedColumns: number;
}

/** 差异对比结果（C# `ComparisonResult`） */
export interface ComparisonResultDto {
  sourceDatabaseInfo: string;
  targetDatabaseInfo: string;
  differenceSummary: DifferenceSummaryDto;
  tableDifferences: TableDifferenceDto[];
}

/** `native.DbSyncListTasks` 的结果 */
export interface DbSyncTaskListResult {
  tasks: DatabaseSyncConfigDto[];
}

/** `native.DbSyncAddTask` 的结果 */
export interface DbSyncAddTaskResult {
  task: DatabaseSyncConfigDto;
  id: number;
}

/** `native.DbSyncSaveTask` 的结果 */
export interface DbSyncSaveTaskResult {
  id: number;
  /** 受影响行数 */
  affected: number;
}

/** `native.DbSyncDeleteTask` 的结果 */
export interface DbSyncDeleteTaskResult {
  removed: number;
}

/**
 * `native.DbSyncTestConnection` 的结果。
 *
 * 宿主只回**事实**（成功 / 超时 / 超时阈值），话术由页面拼。
 */
export interface DbSyncTestConnectionResult {
  ok: boolean;
  timedOut: boolean;
  timeoutSeconds: number;
}

/** `native.DbSyncParseConnectionString` 的结果 */
export interface DbSyncParseResult {
  /** 自动识别出的数据库类型 */
  databaseType: DatabaseTypeValue;
  config: DatabaseConnectionConfigDto;
}

/** `native.DbSyncBackup` 的结果 */
export interface DbSyncBackupResult {
  filePath: string;
}

/** `native.DbSyncRestore` 的结果 */
export interface DbSyncRestoreResult {
  ok: boolean;
}

/** `native.DbSyncStartSync` 的结果 */
export interface DbSyncStartSyncResult {
  taskId: number;
}

/** `native.DbSyncStopSync` 的结果 */
export interface DbSyncStopSyncResult {
  ok: boolean;
}

// 端口管理（PortManager 页）

/**
 * 一个活动端口（对应 C# `PortInfo` / 旧 `PortInfoItem`）。
 *
 * 注意宿主**不回** `memoryUsageFormatted` —— 那是纯展示格式，
 * 按项目判据（纯逻辑 Helper 归前端）由页面用同一套 `0.##` 规则算，
 * 宿主只回原始字节数 `memoryUsage`。
 */
export interface PortInfoDto {
  port: number;
  /** `0.0.0.0` / `127.0.0.1` / `::` 等（取自 `IPAddress.ToString()`） */
  address: string;
  /** 恒为 `TCP` */
  protocol: string;
  processId: number;
  processName: string;
  /** 权限不足时为空串 */
  processPath: string;
  /** 语义：可执行文件所在目录（非真实 CWD） */
  workingDirectory: string;
  /** 读不到时为空串 */
  commandLine: string;
  /** `yyyy-MM-dd HH:mm:ss`；取不到时为空串 */
  startTime: string;
  /** 字节 */
  memoryUsage: number;
  serviceType: string;
  isSystemProcess: boolean;
  description: string;
}

/** `native.PortManagerListPorts` 的结果 */
export interface PortManagerListResult {
  ports: PortInfoDto[];
}

/** 端口扫描命中的单个端口（对应 C# `PortScanService.PortScanHit`） */
export interface PortScanHitDto {
  port: number;
  /** 连接建立耗时（毫秒） */
  elapsedMs: number;
  /** 从 socket 读到的 banner，可能为空 */
  banner: string;
  /** 恒为 TCP（TCP Connect 探测） */
  protocol?: string;
  /** 连接成功即 LISTEN */
  state?: string;
  /** 占用进程 ID（仅本机目标；远程目标或查不到时为 0） */
  processId?: number;
  /** 占用进程名（权限不足或远程目标时为空） */
  processName?: string;
  /** 可执行文件完整路径（权限不足时为空） */
  processPath?: string;
  /** 进程启动命令行（读不到时为空） */
  commandLine?: string;
  /** 工作目录（语义：可执行文件所在目录） */
  workingDirectory?: string;
  /** `yyyy-MM-dd HH:mm:ss`；取不到时为空串 */
  startTime?: string;
  /** 工作集内存（字节；取不到为 0） */
  memoryUsage?: number;
  /** 服务类型（宿主 DetectServiceType 识别结果） */
  serviceType?: string;
  /** 系统关键进程（结束进程按钮禁用） */
  isSystemProcess?: boolean;
}

/** `native.PortScanStart` 的结果（对应 C# `PortScanOutcome`） */
export interface PortScanOutcome {
  host: string;
  resolvedAddress: string;
  startPort: number;
  endPort: number;
  totalPorts: number;
  openCount: number;
  closedCount: number;
  elapsedMs: number;
  /** 非空表示扫描失败（域名解析失败等） */
  error: string;
  openPorts: PortScanHitDto[];
}

/** `native.PortScanStatus` 的轮询快照（对应 C# `NativeBridge.PortScanStatus`） */
export interface PortScanProgress {
  /** false 表示没有正在进行的任务（taskId 对不上或已清理） */
  found: boolean;
  taskId?: string;
  /** running / done / canceled / failed / none */
  phase: string;
  host?: string;
  resolvedAddress?: string;
  startPort?: number;
  endPort?: number;
  /** 本次要扫的端口总数 */
  totalPorts?: number;
  /** 已完成的端口数 */
  donePorts?: number;
  /** 当前正在探测的端口号（取"已完成 + 起点"的估计值） */
  currentPort?: number;
  openCount?: number;
  /** 完成百分比 0–100 */
  percent?: number;
  elapsedMs?: number;
  /** 目标是否本机（true 时 openPorts 里带进程画像） */
  isLocalTarget?: boolean;
  /** 失败时的词条键（宿主只回 key，文案由前端渲染） */
  errorKey?: string;
  errorParams?: Record<string, string> | null;
  message?: string;
  /** 截至当前已发现的开放端口（全量增量，直接渲染） */
  openPorts?: PortScanHitDto[];
}

/** `native.PortManagerStopProcess` 的结果 */
export interface PortManagerStopResult {
  stopped: boolean;
}

/** `native.PortManagerRestartProcess` 的结果 */
export interface PortManagerRestartResult {
  restarted: boolean;
}

/** `native.PortManagerKillPort` 的结果 */
export interface PortManagerKillResult {
  killed: boolean;
}

// 端口转发（PortProxy 页）

/** 一条转发规则（对应 C# `PortProxyEntity` + 运行态） */
export interface PortProxyRuleDto {
  id: number;
  localPort: string;
  remoteHost: string;
  remotePort: string;
  /** 可空（宿主 `IgnoreNullCondition` 下可能整个字段缺失） */
  remark?: string | null;
  isEnabled: boolean;
  /** 宿主侧真实运行态（页面挂载时据此对齐按钮） */
  running: boolean;
}

/** `native.PortProxyList` 的结果 */
export interface PortProxyListResult {
  rules: PortProxyRuleDto[];
}

/** `native.PortProxyRunningIds` 的结果 */
export interface PortProxyRunningIdsResult {
  ids: number[];
}

/** `native.PortProxyAdd` 的结果 */
export interface PortProxyAddResult {
  id: number;
}

/** `native.PortProxySave` 的结果 */
export interface PortProxySaveResult {
  affected: number;
}

/** `native.PortProxyDelete` 的结果 */
export interface PortProxyDeleteResult {
  removed: number;
}

/** `native.PortProxyStart` 的结果 */
export interface PortProxyStartResult {
  started: boolean;
}

/** `native.PortProxyStop` 的结果 */
export interface PortProxyStopResult {
  stopped: boolean;
}

/**
 * 端口转发规则的校验失败码（宿主只回错误码，话术由页面拼）。
 *
 * | 错误码 | 页面提示 |
 * | --- | --- |
 * | `InvalidLocalPort` | 本地端口必须是1-65535之间的数字 |
 * | `InvalidRemotePort` | 远程端口必须是1-65535之间的数字 |
 * | `EmptyRemoteHost` | 远程主机不能为空 |
 * | `DuplicateLocalPort` | 本地端口 {x} 已被使用 |
 * | `LocalPortInUse` | 本地端口 {x} 已被其他程序占用 |
 */
export type PortProxyValidateCode =
  | "InvalidLocalPort"
  | "InvalidRemotePort"
  | "EmptyRemoteHost"
  | "DuplicateLocalPort"
  | "LocalPortInUse";

export interface RawNativeApi {
  /** 用系统默认浏览器打开外部链接（仅限 http/https） */
  OpenExternal(url: string): Promise<string>;
  /** 用系统默认程序打开本地文件或目录 */
  OpenPath(path: string): Promise<string>;
  /** 执行 ping 测试（输出经 ping.output / ping.done 回推），返回 taskId */
  Ping(
    host: string,
    packetSize: string,
    timeout: string,
    tryTimes: string,
  ): Promise<string>;
  /** 以 Shell 方式启动外部程序（系统工具快捷启动） */
  ShellRun(
    filename: string,
    arguments: string,
    workingDirectory: string,
  ): Promise<string>;
  /** 列出启动项（HKCU + HKLM Run 键） */
  ListStartupItems(): Promise<string>;
  /** 添加启动项 */
  AddStartupItem(
    name: string,
    command: string,
    allUsers: string,
  ): Promise<string>;
  /** 删除启动项 */
  DeleteStartupItem(name: string, allUsers: string): Promise<string>;
  /** 启用/禁用启动项 */
  SetStartupEnabled(
    name: string,
    allUsers: string,
    enabled: string,
  ): Promise<string>;
  /** 异步扫描注册表（结果经 registryscan.result/done 回推） */
  ScanRegistryStart(keyword: string, rootsJson: string): Promise<string>;
  /** 删除注册表值 */
  DeleteRegistryValue(address: string, valueName: string): Promise<string>;
  /** 列出系统进程 */
  ListProcesses(): Promise<string>;
  /** 结束进程 */
  KillProcess(pid: string): Promise<string>;
  /** 用 cmdkey 保存凭据 + mstsc 连接远程桌面（旧签名，内部改走凭据管理器） */
  ConnectRdp(host: string, username: string, password: string): Promise<string>;
  /** 用 Credential Manager 保存凭据 + mstsc 连接（参数为 RdpConnectPayload 的 JSON） */
  ConnectRdpEx(payloadJson: string): Promise<string>;
  /** 测试远程桌面端口可达性 */
  TestRdpPort(host: string, port: string): Promise<string>;
  /** 列出已保存的 RDP 凭据（不含密码） */
  ListRdpCredentials(): Promise<string>;
  /** 清除一条 RDP 凭据 */
  DeleteRdpCredential(target: string): Promise<string>;
  /** 删除分组并把其下连接的 GroupId 归零 */
  RdpDeleteGroupCascade(id: string): Promise<string>;
  /** 列出已安装软件（HKLM/HKCU Uninstall 键） */
  ListInstalledApps(): Promise<string>;
  /** 启动卸载程序（cmd /c 运行 UninstallString） */
  UninstallApp(uninstallString: string): Promise<string>;
  /** 批量取文件图标（入参为路径数组的 JSON），返回 [{ path, dataUri }] */
  GetFileIcons(pathsJson: string): Promise<string>;
  /** 列出系统时区（displayName + Windows ID） */
  ListTimeZones(): Promise<string>;
  /** 时间戳 ↔ 日期时间转换（参数为 { timestamp, timezoneId, changeField?, changeValue? } 的 JSON） */
  ConvertTimestamp(inputJson: string): Promise<string>;
  /** 列出可用驱动器 */
  ListDrives(): Promise<string>;
  /** 异步递归搜索文件/目录名（结果经 filesearch.result/done 回推） */
  SearchFilesStart(
    pattern: string,
    pathsJson: string,
    filterDirsJson: string,
    isExact: string,
  ): Promise<string>;
  /** 取消文件搜索 */
  SearchFilesCancel(taskId: string): Promise<string>;
  /** 写入系统剪贴板（空串表示清空） */
  CopyText(text: string): Promise<string>;
  /** 读取系统剪贴板文本 */
  ReadClipboardText(): Promise<string>;
  /** 读取系统剪贴板图片（Base64 PNG；无图片为空串） */
  ReadClipboardImage(): Promise<string>;
  /** 把 Base64 图片写入系统剪贴板 */
  WriteClipboardImage(base64: string): Promise<string>;
  /** 查找 keytool.exe 路径 */
  FindKeytoolPath(): Promise<string>;
  /** 用 keytool 生成 Android keystore（参数为 KeystoreGenerateInput 的 JSON） */
  GenerateKeystore(inputJson: string): Promise<string>;
  /** 控制宿主窗口 */
  WindowAction(action: string): Promise<string>;

  /** 读取宿主窗口当前状态（返回 { isMaximized }） */
  GetWindowState(): Promise<string>;

  /** 以「按住标题栏」的方式拖动窗口（前端标题栏 mousedown 时调用） */
  StartWindowDrag(): Promise<string>;
  /**
   * 取已注册的全局热键。
   *
   * 只读：热键由宿主启动时注册（前端不能注册 —— 系统级资源，随意注册会与其它程序冲突且难撤回）。
   */
  GetHotkeys(): Promise<string>;
  /**
   * 打开一个新窗口（多窗口），可指定初始路由。
   *
   * 窗口归宿主**应用级**管理 —— 网页的 `window.open` 只能开浏览器窗口，
   * 开不出"带同样桥接能力"的原生窗口。
   */
  NewWindow(optionsJson: string): Promise<string>;
  /** 取指定页签的清理类别清单（同时重置宿主侧会话） */
  CleanupListCommands(tab: string): Promise<string>;
  /** 全选/反选（返回切换后的勾选下标） */
  CleanupToggleSelectAll(tab: string, selectedJson: string): Promise<string>;
  /** 开始扫描垃圾（进度经 junkcleaner.progress/item/done 回推），返回 taskId */
  CleanupScanStart(tab: string, selectedJson: string): Promise<string>;
  /** 开始清理（入参为 `CleanupSelection[]` 的 JSON），返回 taskId */
  CleanupCleanStart(tab: string, selectionJson: string): Promise<string>;
  /** 取消扫描/清理任务 */
  CleanupCancel(taskId: string): Promise<string>;
  /** 打开扫描项位置（文件/文件夹 → 资源管理器，注册表 → regedit） */
  CleanupOpenLocation(itemType: string, path: string): Promise<string>;
  /** 读取全部系统优化设置项 + 环境信息（Win11 判定、计算机名） */
  OptimizeReadSettings(): Promise<string>;
  /** 写入一个设置项（布尔/整数均以字符串传递） */
  OptimizeApplySetting(
    tag: string,
    boolValue: string,
    intValue: string,
  ): Promise<string>;
  /** 重启 Windows 资源管理器 */
  OptimizeRestartExplorer(): Promise<string>;
  /** 立即重启计算机 */
  OptimizeRestartComputer(): Promise<string>;
  /** 打开设备管理器 / 服务 / 控制面板 */
  OptimizeOpenSystemTool(target: string): Promise<string>;
  /** 清理系统垃圾 */
  OptimizeCleanSystemJunk(): Promise<string>;
  /** 读取当前计算机名 */
  OptimizeGetComputerName(): Promise<string>;
  /** 修改计算机名（需重启生效） */
  OptimizeSetComputerName(name: string): Promise<string>;
  /** 读取系统信息 */
  OptimizeGetSystemInfo(): Promise<string>;
  /** 设置文件夹共享 */
  OptimizeSetFolderSharing(folderPath: string): Promise<string>;
  /** 取消文件夹共享 */
  OptimizeCancelFolderSharing(folderPath: string): Promise<string>;
  /** 枚举全部网络适配器 */
  OptimizeListNetworkAdapters(): Promise<string>;
  /** 应用网络配置（`mode` 为 `static` 或 `dhcp`） */
  OptimizeApplyNetwork(
    adapterName: string,
    mode: string,
    ip: string,
    mask: string,
    gateway: string,
    dns: string,
  ): Promise<string>;

  // TCP Socket 调试（日志经 socket.log 回推）

  /**
   * 开启 TCP 监听。
   *
   * @param echoAppendTerminator `'false'` = 回显不带 \r\n（兼容模式）；其余值 = 修正（默认）
   */
  SocketServerStart(
    ip: string,
    port: string,
    echoAppendTerminator: string,
  ): Promise<string>;
  /** 停止监听并断开全部连接 */
  SocketServerStop(): Promise<string>;
  /** 取监听状态（页面挂载时对齐用） */
  SocketServerState(): Promise<string>;
  /** 取已连接客户端列表 */
  SocketServerClients(): Promise<string>;
  /** 向全部客户端广播（固定追加 `\r\n`；空串报错） */
  SocketServerSend(message: string): Promise<string>;
  /**
   * 客户端开始连接（异步，不等待连接结果，结果经 socket.client.state 回推）。
   *
   * @param heartbeat 心跳内容（空 = 不发心跳）；心跳间隔固定 3s
   * @param legacyQuotedSend `'true'` = 发送内容加 JSON 引号（兼容模式）
   */
  SocketClientStart(
    ip: string,
    port: string,
    heartbeat: string,
    legacyQuotedSend: string,
  ): Promise<string>;
  /** 客户端断开（差异：主动断开不自动重连） */
  SocketClientStop(): Promise<string>;
  /** 取客户端状态 */
  SocketClientState(): Promise<string>;
  /** 客户端发送文本（固定追加 `\r\n`；`legacyQuoted` 为 `'true'` 时加 JSON 引号） */
  SocketClientSend(message: string, legacyQuoted: string): Promise<string>;
  /** 更新心跳内容（不重连） */
  SocketClientSetHeartbeat(heartbeat: string): Promise<string>;
  /** 释放 Socket 会话（页面卸载时调用） */
  SocketReset(): Promise<string>;

  // MQTT 调试（日志经 mqtt.log 回推）

  /** 启动内置 MQTT broker（`persistentSessions` 非 `'false'` 即为持久会话） */
  MqttServerStart(
    ip: string,
    port: string,
    persistentSessions: string,
  ): Promise<string>;
  /** 停止 broker */
  MqttServerStop(): Promise<string>;
  /** 取 broker 状态 */
  MqttServerState(): Promise<string>;
  /** 取 broker 已连接客户端 */
  MqttServerClients(): Promise<string>;
  /** 启动 MQTT 客户端（`isValidator` 为 `'true'` 时才校验用户名/密码） */
  MqttClientStart(
    ip: string,
    port: string,
    userName: string,
    password: string,
    isValidator: string,
  ): Promise<string>;
  /** 断开 MQTT 客户端 */
  MqttClientStop(): Promise<string>;
  /** 取 MQTT 客户端状态 */
  MqttClientState(): Promise<string>;
  /** 重连（结果只经 mqtt.log 反映） */
  MqttClientReconnect(): Promise<string>;
  /** 订阅主题（结果只经 mqtt.log 反映） */
  MqttClientSubscribe(topic: string): Promise<string>;
  /** 退订主题 */
  MqttClientUnsubscribe(topic: string): Promise<string>;
  /** 发布消息 */
  MqttClientPublish(
    topic: string,
    message: string,
    retained: string,
  ): Promise<string>;
  /** 释放 MQTT 会话（页面卸载时调用） */
  MqttReset(): Promise<string>;

  // 串口调试（§6.44）
  /** 取串口状态（页面挂载时对齐；首次调用会惰性创建服务实例） */
  SerialGetState(): Promise<string>;
  /** 取下拉候选（串口列表 + 波特率 / 校验位 / 数据位 / 停止位） */
  SerialOptions(): Promise<string>;
  /** 打开串口（参数不合法或占用时返回 ok:false） */
  SerialOpen(
    portName: string,
    baudRate: string,
    parity: string,
    dataBits: string,
    stopBits: string,
  ): Promise<string>;
  /** 关闭串口 */
  SerialClose(): Promise<string>;
  /** 发送发送区内容；`txHex` 为 `"true"` 时按十六进制解析 */
  SerialSend(text: string, txHex: string): Promise<string>;
  /** 发送文件内容（路径经 `file.PickOpen` 获得） */
  SerialSendFile(filePath: string): Promise<string>;
  /** 保存接收区内容（路径经 `file.PickSave` 获得） */
  SerialSaveRx(filePath: string): Promise<string>;
  /** 切换十六进制显示（会对已有显示文本就地重编码） */
  SerialSetRxHex(on: string): Promise<string>;
  /** 切换是否显示接收时间 */
  SerialSetRxShowTime(on: string): Promise<string>;
  /** 暂停 / 恢复显示 */
  SerialSetPaused(on: string): Promise<string>;
  /** 文本 ↔ 十六进制互转（发送框切换时使用） */
  SerialConvertText(text: string, toHex: string): Promise<string>;
  /** 清空接收区 */
  SerialClearRx(): Promise<string>;
  /** 清空收发计数 */
  SerialClearCounters(): Promise<string>;
  /** 释放串口会话（页面卸载时调用） */
  SerialReset(): Promise<string>;

  // 数据库同步（§6.45）
  /** 取全部同步任务（按创建时间升序，连接配置已解密） */
  DbSyncListTasks(): Promise<string>;
  /** 新建默认任务并落库（返回新建的配置与主键） */
  DbSyncAddTask(): Promise<string>;
  /** 保存任务（有主键则更新，否则插入）；入参为 `JSON.stringify(DatabaseSyncConfigDto)` */
  DbSyncSaveTask(configJson: string): Promise<string>;
  /** 按主键删除任务 */
  DbSyncDeleteTask(taskId: string): Promise<string>;
  /** 测试数据库连接（内部限时，超时不抛异常而是回 `timedOut:true`） */
  DbSyncTestConnection(configJson: string): Promise<string>;
  /** 解析连接字符串并自动识别数据库类型（文本由前端读剪贴板后传入） */
  DbSyncParseConnectionString(connectionString: string): Promise<string>;
  /** 备份数据库到指定目录（目录经 `file.PickFolder` 选定） */
  DbSyncBackup(configJson: string, targetDirectory: string): Promise<string>;
  /** 从备份文件还原数据库（文件经 `file.PickOpen` 选定） */
  DbSyncRestore(configJson: string, backupFilePath: string): Promise<string>;
  /** 对比源/目标库差异（失败码区分 `SourceUnreachable` / `TargetUnreachable`） */
  DbSyncCompare(sourceJson: string, targetJson: string): Promise<string>;
  /** 启动同步（进度经 `dbsync.progress`、结束经 `dbsync.completed` 回推） */
  DbSyncStartSync(configJson: string): Promise<string>;
  /** 停止指定任务的定时同步 */
  DbSyncStopSync(taskId: string): Promise<string>;
  /** 释放数据库同步会话（页面卸载时调用） */
  DbSyncReset(): Promise<string>;

  // 端口管理（§6.46）
  /** 枚举全部活动端口（含占用进程画像） */
  PortManagerListPorts(): Promise<string>;
  /** 停止指定进程（对应"停止"菜单项） */
  PortManagerStopProcess(pid: string): Promise<string>;
  /** 重启指定进程（杀掉后用原可执行文件路径重新拉起） */
  PortManagerRestartProcess(
    pid: string,
    commandLine: string,
    workingDirectory: string,
  ): Promise<string>;
  /** 强制释放端口（结束占用它的进程） */
  PortManagerKillPort(port: string): Promise<string>;
  /** 在资源管理器中选中并显示指定文件（对应"查看位置"菜单项） */
  PortManagerRevealInExplorer(path: string): Promise<string>;

  // 端口转发（§6.46）
  /** 取全部转发规则（含宿主侧真实运行态 `running`） */
  PortProxyList(): Promise<string>;
  /** 取正在转发的规则 ID */
  PortProxyRunningIds(): Promise<string>;
  /** 新增规则（校验由宿主做，失败码见 `PortProxyValidateCode`） */
  PortProxyAdd(
    localPort: string,
    remoteHost: string,
    remotePort: string,
    remark: string,
    isEnabled: string,
  ): Promise<string>;
  /** 保存（更新）规则（校验同新增） */
  PortProxySave(
    id: string,
    localPort: string,
    remoteHost: string,
    remotePort: string,
    remark: string,
    isEnabled: string,
  ): Promise<string>;
  /** 删除规则（若正在转发则先停掉） */
  PortProxyDelete(id: string): Promise<string>;
  /** 开始转发（规则参数由宿主从库里读） */
  PortProxyStart(id: string): Promise<string>;
  /** 停止转发 */
  PortProxyStop(id: string): Promise<string>;
  /** 回收规则库句柄（页面卸载时调用；**不停转发**） */
  PortProxyReset(): Promise<string>;
}

// 汇总

/**
 * 宿主对象总入口。
 *
 * 各域可独立缺失（宿主版本演进、或不在 WebView2 内），故全部可选；
 * 业务代码应通过 `@/api/host` 的 `hostApi` 访问，由它负责可用性检查与错误包装。
 */
export interface HostBridge {
  shell?: RawShellApi;
  file?: RawFileApi;
  native?: RawNativeApi;
}

/** WebView2 注入到页面的 `chrome.webview` 对象（仅存在于宿主内） */
export interface WebView2ChromeWebView {
  /** 宿主对象代理集合，键为 `AddHostObjectToScript` 的名称 */
  hostObjects: HostBridge & Record<string, unknown>;
  /** 向宿主发送消息（事件回推通道的前端 → 宿主方向） */
  postMessage(message: unknown): void;
  /**
   * 向宿主发送消息，并**附带 DOM 对象**（侧信道）。
   * 目前唯一支持的附加类型是 `File`，宿主侧对应 `CoreWebView2File`，
   * `Path` 即拖入文件的绝对路径 —— 这是 WebView2 中**唯一**能拿到拖拽文件
   * 真实路径的官方通道（`DataTransferItem.getAsFileSystemHandle()` /
   * `webkitGetAsEntry()` 在 WebView2 中均不可用）。
   *
   * 老版本 WebView2 运行时可能不存在该方法，故调用前须判 `typeof === 'function'`。
   *
   * 封装见 `@/api/drop` 的 `resolveDroppedFilePaths`。
   */
  postMessageWithAdditionalObjects?(
    message: unknown,
    additionalObjects: unknown[],
  ): void;
  addEventListener(
    type: "message",
    listener: (event: { data: unknown }) => void,
  ): void;
  removeEventListener(
    type: "message",
    listener: (event: { data: unknown }) => void,
  ): void;
}

declare global {
  interface Window {
    /**
     * 宿主引导脚本注入的调试别名（便于在 DevTools 里直接写 `host.shell.Ping('x')`）。
     *
     * ⚠️ 这是**兜底与调试**用途：`@/api/bridge` 优先走官方路径
     * `chrome.webview.hostObjects.*`，因为官方提示宿主对象代理不宜长期缓存。
     */
    host?: HostBridge;
    /** WebView2 注入；浏览器直开时不存在 */
    chrome?: {
      webview?: WebView2ChromeWebView;
    };
  }
}

// 通用表数据（D2 决策：5 个页面从 localStorage 回归远程库，README §6.47）
// 宿主侧 `native.DataList/Insert/InsertMany/Update/Delete/DeleteMany` 按**表名白名单**分发，
// 这里给出各表实体的 DTO。字段名与 C# 实体一致（camelCase）；可空字段在宿主
// `IgnoreNullCondition` 下**可能整个缺失**，故一律标可选。

/** `native.DataList` 的结果 */
export interface DataListResult<T> {
  rows: T[];
}

/** `native.DataInsert` 的结果 */
export interface DataInsertResult {
  id: number;
}

/** `native.DataInsertMany` 的结果 */
export interface DataInsertManyResult {
  inserted: number;
}

/** `native.DataUpdate` 的结果 */
export interface DataUpdateResult {
  affected: number;
}

/** `native.DataDelete` / `native.DataDeleteMany` 的结果 */
export interface DataDeleteResult {
  removed: number;
}

/** 审计列（`DateEntityTkey`；`BookmarkCategory_Info` 只有 `createTime`） */
export interface AuditDto {
  createBy?: string | null;
  createTime: string;
  modifyBy?: string | null;
  modifyTime?: string | null;
}

/** 表名常量（须与宿主 `AppTableRegistry` 白名单逐字一致） */
export type AppTableName =
  | "Bookmark_Info"
  | "BookmarkCategory_Info"
  | "ClipboardHistory_Info"
  | "Color_Info"
  | "CheckedItem"
  | "RdpConnection_Info"
  | "RdpConnectionGroup_Info"
  | "ChatSession_Info"
  | "ChatMessage_Info"
  | "RequestGroup_info"
  | "Request_info"
  | "BarCode_Info"
  | "HostsProfile_Info"
  | "AiPrompt_Info";

/** 书签（`Bookmark_Info`） */
export interface BookmarkDto extends AuditDto {
  id: number;
  name: string;
  url: string;
  categoryId: number;
  sort: number;
  remark?: string | null;
}

/** 书签分类（`BookmarkCategory_Info`，无 `CreateBy`/`ModifyBy`/`ModifyTime`） */
export interface BookmarkCategoryDto {
  id: number;
  name: string;
  sort: number;
  parentId: number;
  createTime: string;
}

/** 剪贴板历史（`ClipboardHistory_Info`） */
export interface ClipboardHistoryDto extends AuditDto {
  id: number;
  /** `Text` / `Image` */
  contentType: string;
  content?: string | null;
  imageData?: string | null;
}

/** 收藏的颜色（`Color_Info`） */
export interface ColorInfoDto extends AuditDto {
  id: number;
  colorCode: string;
}

/** 复选项（`CheckedItem`；文件搜索的过滤目录 `filterType === 1`） */
export interface CheckedItemDto extends AuditDto {
  id: number;
  content: string;
  isChecked: boolean;
  value: string;
  /** 0 = None，1 = FilterDir */
  filterType: number;
}

/** 远程桌面连接（`RdpConnection_Info`；`host`/`userName`/`passWord` 由宿主 DES 解密后回传） */
export interface RdpConnectionDto extends AuditDto {
  id: number;
  name: string;
  groupId: number;
  remark: string;
  host: string;
  port: number;
  domain: string;
  userName: string;
  passWord: string;
  /** 是否收藏（数据库列 `RdpConnection_Info.Favorite`，2026-11-16 起收藏入库） */
  favorite?: boolean;
}

/** 远程桌面分组（`RdpConnectionGroup_Info`） */
export interface RdpConnectionGroupDto extends AuditDto {
  id: number;
  name: string;
  rank: number;
}

/** 远程桌面连接参数（传给宿主 ConnectRdpEx 的 JSON） */
export interface RdpConnectPayload {
  host: string;
  port: number;
  domain: string;
  userName: string;
  password: string;
  saveCredential: boolean;
}

/** 端口连通性测试结果 */
export interface RdpTestResult {
  reachable: boolean;
  elapsedMs: number;
}

/** 已保存凭据的展示信息（不含密码） */
export interface RdpCredentialItem {
  target: string;
  userName: string;
}

/**
 * 聊天会话（`ChatSession_Info`）。
 *
 * 🔴 `provider` 会在每次发送后被写成**模型名** —— 本页不显示该列，故**等价保留**。
 *
 * ⚠️ `name` 在远程库是 `varchar(50)`：默认 `新会话 + 19 位时间戳`（23 字符）刚好，
 * 更长的命名会撞 1406。
 */
export interface ChatSessionDto extends AuditDto {
  id: number;
  name: string;
  /** 32 位无连字符 GUID，用于关联消息 */
  sessionId: string;
  provider: string;
  model: string;
  /** 会话摘要（本页写入的是「最后一次用户输入」，展示为列表第二行） */
  content: string;
}

/**
 * 聊天消息（`ChatMessage_Info`）。
 *
 * ⚠️ `role` 除 `user` / `assistant` 外还会出现 `system` —— 那不是系统提示词，
 * 而是**异常与取消的落点**。
 *
 * ⚠️ `sort` 在「一问一答」之间会取到同一个值（先建 AI 占位模型、再建用户消息，
 * 两次都读 `Messages.Count`）；读取端只按 `sort` 排序、靠自增主键兜底。
 */
export interface ChatMessageDto extends AuditDto {
  id: number;
  sessionId: string;
  /** `user` / `assistant` / `system` */
  role: string;
  content: string;
  sort: number;
}

// API 客户端（ApiClientView）—— 与 hostApi.apiClient 一一对应

/**
 * 键值参数行（`Request_info.Headers/Params/FormData/XFormData` 的 JSON 元素）。
 *
 * ⚠️ 这四个列在宿主侧由 SqlSugar 以 **Newtonsoft 默认规则**序列化，
 * 所以进库的 JSON 是 **PascalCase + 枚举整数**；而经桥接往返时统一走 camelCase。
 * 两端字段名不同是**有意的**，不要在任一侧「顺手对齐」——
 * 改了会让宿主读不出历史数据。
 */
export interface HeaderParamsDto {
  key: string;
  /** 该行是否参与本次请求 */
  isCheck: boolean;
  /** 值；`valueType === 2`（File）时是文件绝对路径 */
  value: string;
  /** 与 C# `ValueTypeEnum` 数值一致：0 None / 1 Text / 2 File */
  valueType: number;
  /** 备注，不参与请求组装 */
  description: string;
}

/**
 * 资源树节点（`RequestGroup_info`）。
 *
 * 三层树（工作区 / 集合 / 文件夹）共用这张表，外加一条 `nodeType === 3` 的全局配置行。
 */
export interface RequestGroupDto extends AuditDto {
  id: number;
  name: string;
  /**
   * 「子请求快照」列（`varchar(4000) NOT NULL`），只写不读。
   *
   * 本工程**不解释它** —— 原样取值、原样回传，
   * 这样既有快照既不会丢也不会因为模型不一致而反序列化失败。
   */
  children: string;
  /** 父节点 Id；0 为顶层 */
  parentId: number;
  /** 与 C# `ApiNodeTypeEnum` 数值一致：0 Folder / 1 Collection / 2 Workspace / 3 Global */
  nodeType: number;
  sort: number;
  /** 节点级变量 JSON */
  varsJson?: string | null;
  /** 节点级认证配置 JSON */
  authJson?: string | null;
  /** 节点级环境集合 JSON */
  envJson?: string | null;
  /** 集合级 Cookie 存储 JSON */
  cookieJson?: string | null;
  /** 集合级请求历史 JSON */
  historyJson?: string | null;
  /** 节点级 Markdown 文档 */
  doc?: string | null;
}

/** 请求（`Request_info`） */
export interface RequestInfoDto extends AuditDto {
  id: number;
  /** 所属节点 Id（可为任意层级的树节点） */
  groupId: number;
  name: string;
  /** 含 `{{变量}}` 占位符原文 */
  url: string;
  /** 与 C# `HttpMethodEnum` 数值一致（注意枚举里有占位成员 `HHEAD = 6`） */
  method: number;
  /** 与 C# `DataFormatEnum` 数值一致：0 None / 1 FormData / 2 XWwwFormUrlencoded / 3 Raw / 4 Binary */
  dataFormat: number;
  headers: HeaderParamsDto[];
  params: HeaderParamsDto[];
  formData: HeaderParamsDto[];
  xFormData: HeaderParamsDto[];
  raw: string;
  binaryFile: string;
  /** 与 C# `ApiProtocolEnum` 数值一致：0 Rest / 1 GraphQl / 2 Soap / 3 WebSocket / 4 Grpc */
  protocol: number;
  sort: number;
  authJson?: string | null;
  optionsJson?: string | null;
  varsJson?: string | null;
  doc?: string | null;
  mockJson?: string | null;
}

/** HTTP 头 / 响应头一行 */
export interface ApiHeaderPair {
  key: string;
  value: string;
  /** 是否为传输层自动添加（响应区灰显，用来解释「我没发这个头」） */
  auto?: boolean;
}

/** 响应 Cookie（属性已解析） */
export interface ApiCookieInfo {
  name: string;
  value: string;
  domain: string;
  path: string;
  /** UTC ISO8601；会话 Cookie 为空 */
  expires?: string | null;
  secure: boolean;
  httpOnly: boolean;
  sameSite?: string | null;
}

/** 引擎选项（清单 ①.8） */
export interface ApiEngineOptions {
  /** 总超时（毫秒），含建连与读体 */
  timeoutMs?: number;
  /** 是否跟随 3xx */
  followRedirects?: boolean;
  /** 最大跳数 */
  maxRedirects?: number;
  /** 支持 `http(s)://` 与 `socks4/5://` */
  proxyUrl?: string;
  proxyUserName?: string;
  proxyPassword?: string;
  /** 关闭证书校验 */
  ignoreSslErrors?: boolean;
  /** 自定义根 CA 文件（PEM / PFX） */
  caCertificatePath?: string;
  /** 客户端证书（PFX / PEM） */
  clientCertificatePath?: string;
  clientCertificatePassword?: string;
  /** 是否自动解压 */
  decompress?: boolean;
  /** 只取响应头 */
  headOnly?: boolean;
}

/** 请求体一行（`urlencoded` / `formdata`） */
export interface ApiFormRow {
  key: string;
  value: string;
  isFile?: boolean;
  enabled?: boolean;
}

/** 请求体 */
export interface ApiRequestBody {
  kind: "none" | "raw" | "urlencoded" | "formdata" | "binary";
  text?: string;
  contentType?: string;
  rows?: ApiFormRow[];
  filePath?: string;
  fileContentType?: string;
}

/** 一次请求的发送包 */
export interface ApiSendRequest {
  protocol?: "rest" | "graphql" | "soap";
  method?: string;
  url?: string;
  headers?: Array<{ key: string; value: string; enabled?: boolean }>;
  cookies?: ApiRequestCookie[];
  body?: ApiRequestBody;
  options?: ApiEngineOptions;
}

/** Cookie 管理器里的一项 */
export interface ApiRequestCookie {
  name: string;
  value: string;
  domain?: string;
  path?: string;
}

/**
 * 一次请求的完整结果。
 *
 * 🔴 `ok === false` 不代表桥接失败 —— 网络层失败（DNS 不通 / TLS 握手失败 / 超时 / 取消）
 * 也是「请求这件事做完了，结论是失败」，此时仍带耗时与已发生的重定向链，
 * 时间线面板据此把失败过程画出来。桥接本身不可用会走 Promise reject。
 */
export interface ApiHttpResponse {
  ok: boolean;
  /** `Timeout` / `TlsError` / `NetworkError` / `Canceled` / `InvalidUrl` / `FileMissing` / `BadOptions` / `EngineError` */
  errorCode?: string | null;
  /** 宿主兜底原文（通常为空；异常原文按约定不翻译） */
  errorMessage?: string | null;
  /** 失败原因词条键（如 `pages.apiClientResponse.err.timeout`） */
  errorMessageKey?: string | null;
  /** 失败原因词条参数 */
  errorMessageParams?: Record<string, string | number> | null;
  /** 未拿到响应时为 0 */
  statusCode: number;
  statusText?: string | null;
  httpVersion?: string | null;
  method?: string | null;
  finalUrl?: string | null;
  /** 从发起到收到响应头（ms） */
  ttfbMs: number;
  /** 从发起到读完正文（ms） */
  totalMs: number;
  /** 正文字节数（自动解压**后**） */
  sizeBytes: number;
  /** 响应头里的 Content-Length 原文（解压前） */
  contentLengthHeader?: string | null;
  contentType?: string | null;
  charset?: string | null;
  headers: ApiHeaderPair[];
  /** 实际发出的请求头（含传输层自动添加的） */
  requestHeaders: ApiHeaderPair[];
  cookies: ApiCookieInfo[];
  /** `Set-Cookie` 原始行 */
  setCookieRaw: string[];
  /** 重定向链 */
  redirects: string[];
  bodyText?: string | null;
  bodyBase64?: string | null;
  bodyIsBinary: boolean;
}

/** WebSocket 会话状态 */
export interface ApiWebSocketState {
  sessionId: string;
  connected: boolean;
  /** 状态文案词条键（宿主只回 key，文案归前端） */
  messageKey: string;
  /** 词条命名参数 */
  messageParams?: Record<string, unknown> | null;
  url: string;
  sent: number;
  received: number;
  subProtocol?: string | null;
}

// 二维码 / 条形码（QRCodeView）—— 与 hostApi.barcode 一一对应

/**
 * 条码/二维码记录（`BarCode_Info`）。
 *
 * 🔴 两处说明：
 * 1. `barcodeType` 是**属性** —— 若实体里声明成字段，SqlSugar 不映射，
 *    库里就不会有这一列，历史表格的「类型」列会恒显示 `CODE_128`。
 *    已补列并改为属性，故这里能真正读到格式名。
 * 2. `imgSource` 的语义是「本地图片仓库的相对路径」（形如 `BarCode\ab12….png`）——
 *    不能往 `varchar(255)` 里塞 Base64，会在 `STRICT_TRANS_TABLES` 下抛 1406。
 */
export interface BarcodeInfoDto extends AuditDto {
  id: number;
  /** 条码内容（列类型已放宽为 `text`，长文本/长 URL 不再撞 1406） */
  content: string;
  /** 「识别」页签选中的待识别图片的**绝对路径** */
  picUrl?: string | null;
  /** 与 C# `CodeTypeEnum` 数值一致：0 None（识别结果）/ 1 BarCode / 2 QrCode */
  codeType: number;
  width: number;
  height: number;
  margin: number;
  /** WPF `Color.ToString()` 的 `#AARRGGBB`（大写） */
  foreground: string;
  /** WPF `Color.ToString()` 的 `#AARRGGBB`（大写） */
  background: string;
  /** `L` / `M` / `Q` / `H`；识别得到的记录为 null */
  errorLevel?: string | null;
  /** 「上传Logo」选中的原图**绝对路径** */
  logoSource?: string | null;
  /** 本地图片仓库的**相对路径**；null / 空表示没有本地图，前端按参数重生成缩略图 */
  imgSource?: string | null;
  /** `BarcodeFormat` 的名称（`QR_CODE` / `CODE_128` / …） */
  barcodeType: string;
}

/**
 * `native.BarcodeFormats` 的结果。
 *
 * 🔴 由宿主而不是前端写死：清单的唯一来源是所引 ZXing 版本，写死会在升级时静默漂移。
 */
export interface BarcodeFormatCatalogDto {
  /** 可选条码格式名（已排除 `QR_CODE`，它由二维码页签独占） */
  formats: string[];
  /** 纠错级别名，顺序为 `M → L → H → Q`（不是自然序） */
  errorLevels: string[];
}

/** `native.BarcodeGenerate` 的入参 */
export interface BarcodeGenerateInput {
  content: string;
  format: string;
  /** `#AARRGGBB` */
  foreground: string;
  /** `#AARRGGBB` */
  background: string;
  width: number;
  height: number;
  margin: number;
  /** 空表示不写 ERROR_CORRECTION 提示（条形码**必须**传空，否则 AZTEC 会抛 InvalidCastException） */
  errorLevel?: string | null;
  logoPath?: string | null;
}

/** `native.BarcodeGenerate` 的结果（含**实际**像素尺寸 —— ZXing 某些格式会无视请求宽度） */
export interface BarcodeImageResultDto {
  base64: string;
  width: number;
  height: number;
}

/** `native.BarcodeDecode` 的入参（`path` 与 `base64` 二选一，`path` 优先） */
export interface BarcodeDecodeInput {
  path?: string | null;
  base64?: string | null;
}

/**
 * `native.BarcodeDecode` 的结果。
 *
 * 🔴 识别不出**不是**调用失败：`ok` 仍为 true、`found` 为 false，
 * 并照旧回传源图的 Base64（页面据此刷新预览）。
 */
export interface BarcodeDecodeResultDto {
  found: boolean;
  /** 未识别出时为空串 */
  format: string;
  /** 未识别出时为空串 */
  text: string;
  /** 源图的 PNG Base64 */
  base64: string;
  width: number;
  height: number;
}

// AI 助手（ChatView）—— 与 hostApi.chat 一一对应

/**
 * 发起一次流式对话的入参（宿主 `ChatSendInput`）。
 *
 * 🔴 只带「平台 + 模型 + 上下文消息」：采样参数（`max_tokens` / `temperature` / `top_p` /
 * `response_format` / `stream_options`）由宿主统一装配 ——
 * 它们与"密钥在宿主"同属线上协议，放一处则不可能前后端漂移。
 */
export interface ChatSendRequest {
  /** 平台成员名，如 `GiteeAI`（`CHAT_PLATFORMS` 之一） */
  platform: string;
  model: string;
  /** 上下文消息（前端已筛选 `sessionId`、倒序取 100 条、再按 `createTime` 升序） */
  messages: Array<{ role: string; content: string }>;
}

/** `native.ChatListModels` 的结果 */
export interface ChatListModelsResult {
  /** 模型 Id 列表（宿主按平台返回顺序原样给出，不排序） */
  models: string[];
}

/**
 * 一次 AI 工具调用的请求包（`native.AiStart` 入参，C# `AiToolInput`）。
 *
 * 🔴 **不含采样参数**：`max_tokens` / `temperature` / `response_format` 由宿主按写死常量装配，
 * 与「密钥留在宿主」同属线上协议，前端改不了也不该能改。
 */
export interface AiToolRequest {
  /** 工具名：`codeReview` / `regex` / `diagnose` / `sqlOptimize` / `explain` */
  tool: string;
  /** 平台成员名，如 `GiteeAI`（`CHAT_PLATFORMS` 之一） */
  platform: string;
  model: string;
  /** 主输入（代码 / 异常栈 / SQL / 需求描述） */
  text: string;
  /** 附加上下文（相关代码、日志、建表语句） */
  context?: string;
  /** 代码语言（代码审查 / 代码解释） */
  language?: string;
  /** 追问文本（报错诊断的多轮追问） */
  followUp?: string;
  /** 追问前的对话历史（宿主只取最近 8 条） */
  history?: AiHistoryMessage[];
}

/** AI 工具多轮追问里的一条历史消息（C# `AiHistoryMessage`） */
export interface AiHistoryMessage {
  /** `user` / `assistant` */
  role: string;
  content: string;
}

/**
 * GIF 录制会话的阶段名。
 *
 * 与 C# `Yuandl.DevTools.Services.Gif.GifRecorderPhase` 的枚举名**逐字对应**。
 * `Selecting` = 覆盖层已弹出在等用户框选；`Paused` 时帧循环阻塞在暂停闸门上。
 */
export type GifRecorderPhaseName =
  "Idle" | "Selecting" | "Recording" | "Paused" | "Finished" | "Canceled";

/** `native.GifBegin` 的结果 */
export interface GifBeginResult {
  /** 覆盖层是否已弹出（失败时宿主回 `ok:false`，不会走到这里） */
  started: boolean;
}

/**
 * 屏幕录制会话的阶段名。
 *
 * 🔴 注意与 `GifRecorderPhaseName` 不同：这里是 **camelCase**（不是枚举名逐字），
 * 由 C# `NativeBridge.RecorderPhaseName` 手工映射，改了要两边一起改。
 *
 * - `idle` —— 无会话
 * - `selecting` —— 覆盖层已弹出，等用户在屏幕上框选
 * - `starting` —— 已下录制指令，等引擎首帧
 * - `recording` —— 录制中
 * - `paused` —— 暂停中
 * - `stopping` —— 已下停止指令，等 MP4 收尾落盘
 * - `stopped` —— 引擎已终止（随后会话立即回到 `idle`）
 */
export type RecorderPhaseName =
  | "idle"
  | "selecting"
  | "starting"
  | "recording"
  | "paused"
  | "stopping"
  | "stopped";

/**
 * `native.RecorderStart` 的入参（25 项，camelCase）。
 *
 * 与 C# `RecorderStartRequest` 逐字段对应；`RecorderDefaultsPayload` 就是它的默认版。
 */
export interface RecorderStartOptions {
  /** 保存路径（.mp4）；必填，为空宿主回 `NoSavePath` */
  saveFilePath: string;
  logFilePath?: string;
  /** 麦克风设备 ID；空则不用输入设备 */
  audioInputDevice?: string;
  /** 扬声器设备 ID；空则不用输出设备 */
  audioOutputDevice?: string;
  isFragmentedMp4Enabled?: boolean;
  /** 帧率 1–240（越界宿主回 `InvalidFramerate`） */
  framerate?: number;
  isFixedFramerate?: boolean;
  /** 是否按 1920×1080 缩放输出 */
  isOutScreen1080P?: boolean;
  /** 比特率 100–200000 kbps（越界宿主回 `InvalidBitrate`） */
  bitrate?: number;
  isAudioEnabled?: boolean;
  isInputDeviceEnabled?: boolean;
  isOutputDeviceEnabled?: boolean;
  isMouseClicksDetected?: boolean;
  isLogEnabled?: boolean;
  isCaptureCam?: boolean;
  /** 鼠标点击特效锚点（C# `RecorderModel.AnchorPoint`） */
  anchorPoint?: number;
  /** 左键点击高亮色（`#AARRGGBB`） */
  mouseLeftClickDetectionColor?: string;
  /** 右键点击高亮色（`#AARRGGBB`） */
  mouseRightClickDetectionColor?: string;
  inputVolume?: number;
  outputVolume?: number;
}

// 「概览」页导航卡片（native 域的 home.* 方法，README §6.60）

/**
 * 快捷键对话框里一次按键的**原始**上报。
 *
 * 前端只如实报「按了哪些修饰键 + `KeyboardEvent.keyCode`」，
 * 键名、展示文本、有效性判定**全部在宿主**（与写进 `NavigationCard.KeyboardValue`
 * 的值同源，避免两处实现漂移）。
 */
export interface ShortcutKeyPress {
  win: boolean;
  ctrl: boolean;
  alt: boolean;
  shift: boolean;
  /** `KeyboardEvent.keyCode`（虚拟键码）；0 表示只按了修饰键 */
  code: number;
}

/**
 * 一张导航卡片 —— `native.HomeCards` 的元素。
 *
 * 由宿主一次性投影完（含路由解析、字形码位、快捷键文本），页面不再为每张卡发请求。
 */
export interface NavCardDto {
  /** `NavigationCard.Id` */
  id: number;
  /** 页面类名，如 `AdbToolPage`（对账信息，不直接展示） */
  name: string;
  /**
   * 标题**词条 key**，如 `pages.routeTitles.encodingBase64`。
   *
   * 🔴 宿主不再下发文案：前端用 `t(card.titleKey)` 按当前语言渲染。
   * 缺省表示该页没有可解析的标题条目，模板需回落到 `name`。
   */
  titleKey?: string | null;
  /** 库里的 Fluent 图标名，如 `Bug24` */
  iconFluent: string;
  /** 换算后的 Segoe MDL2 Assets 码位（十进制），前端用 `String.fromCharCode` 还原 */
  iconGlyph: number;
  /** 是否命中已知映射（false 时前端显示兜底字形） */
  iconKnown: boolean;
  /**
   * 解析出的前端路由；**键可能缺失**（宿主桥接统一 `WhenWritingNull`，null 不写出）
   * = 该页**尚无落点**。
   */
  route?: string | null;
  /** 是否已有新页面落点（等价 `route != null`，冗余给出便于模板直接判） */
  migrated: boolean;
  /** 逐键展示用的列表：修饰键名（`Ctrl`/`Alt`/`Shift`）或虚拟键码（Win=92、方向键 37-40） */
  keys: (string | number)[];
  /** 组合键整串文本，如 `Ctrl + D`；无快捷键时为空串 */
  keysText: string;
  /**
   * 库里存的 `KeyboardValue`。
   *
   * 🔴 **键可能缺失**（列为 NULL），且**允许与 `keysText` 不一致** ——
   * 部分行 `Shortcut` 有值而它为 NULL，按它匹配 → 本来就不生效。
   * 照留这个不一致（卡片上仍会画出 `Shortcut` 的键，但热键不注册）。
   */
  keyboardValue?: string | null;
  /** `Shortcut` 列的原始 JSON 文本，编辑对话框回填用 */
  shortcutJson: string;
  /** 该卡片的全局热键是否**真的**注册成功（无落点 / 被别的程序占用时为 false） */
  hotkeyRegistered: boolean;
}

/** `native.HomeCards` 的结果 */
export interface HomeCardsResult {
  /** 目标库的**脱敏**描述（排障用，不展示口令） */
  db: string;
  /**
   * 卡片热键重建摘要的**词条 key**（如 `pages.home.hotkeysSummary`）。
   *
   * 🔴 宿主只回 key + 参数，文案由前端 `t(key, params)` 按当前语言渲染。
   */
  hotkeysKey: string;
  /** 摘要词条的占位符参数（如 `{ registered, notSet, notMigrated, badCombo, blocked }`） */
  hotkeysParams: Record<string, string | number>;
  cards: NavCardDto[];
}

/**
 * `native.HomeDescribeShortcut` 的结果 —— 对话框上要显示与判定的全部东西。
 *
 * 键名与文本**只在宿主算**，前端只负责画。
 */
export interface HomeShortcutDescription {
  /** 逐键展示列表，语义同 `NavCardDto.keys` */
  keys: (string | number)[];
  /** 组合键整串文本，如 `Ctrl + Alt + NumPad3` */
  text: string;
  /** 是否是有效组合（含修饰键 + 主键 + 非辅助功能键） */
  valid: boolean;
  /** 是否为空组合（一个键都没按） */
  isEmpty: boolean;
  /** 是否允许保存：空（=清空快捷键）与有效都允许，无效不允许 */
  savable: boolean;
  /** 只按了一个非修饰键（「无效快捷键」提示条件） */
  singleNonModifier: boolean;
  /** 是否提示「Alt Gr 可能干扰快捷键」 */
  altGr: boolean;
  /** 是否为辅助功能键（Tab / Shift+Tab）。这类组合**不报错**，只是不占用 */
  accessible: boolean;
  /** 是否按下了主键（只有「有主键」才改保存按钮与错误态） */
  hasMainKey: boolean;
  /**
   * 按键总数是否少于全局热键下限（3 个：两个修饰键 + 主键）。
   *
   * 🔴 需求（用户明确要求，2026-10-30）：「两个键的组合（如 Ctrl+F）直接拦截，
   * 会跟系统冲突」—— 前端据此显示「请至少用三个键」而非笼统的「快捷键无效」。
   */
  tooFewKeys: boolean;
  /**
   * 是否是 **Windows / 系统级保留组合**（如 Ctrl+Shift+Esc、Alt+Tab、Win+E）。
   *
   * 🔴 需求：快捷键不能占用电脑自己的快捷键 —— 这类组合一律判为无效、禁止保存。
   */
  systemReserved: boolean;
  /**
   * 被系统占用的**原因标识**（如 `taskManager`）—— 前端据此查 i18n 词条。
   *
   * 宿主只回传稳定标识，不回传成品文案：界面文案归 i18n 词条管。
   */
  reservedKey?: string | null;
  /**
   * 本次上报是否被**忽略**（键鼠录制进行中 → 全局钩子那条通道的按键不参与快捷键设置）。
   */
  ignored?: boolean;
  /** 被忽略的原因标识（如 `globalHook`） */
  ignoredReason?: string | null;
}

/** `native.HomeSetShortcut` 的结果 */
export interface HomeSetShortcutResult {
  /** 保存后的卡片投影（找不到时为 null —— 但此时宿主已回 `ok:false`，走不到这里） */
  card?: NavCardDto | null;
  /** 重建后的热键摘要词条 key */
  hotkeysKey: string;
  /** 摘要词条的占位符参数 */
  hotkeysParams: Record<string, string | number>;
}

/**
 * `native.HomePageState` 的结果 —— **当前页**在「页头收藏」上的状态（§6.64）。
 *
 * 收藏键是 `NavigationCard.Name`（旧页面类名），前端只有路由；
 * 路由 → 类名 与 类名 → 标题/图标/组 两张表**只在宿主**，故这里一次性把
 * 前端画星标要用到的全部东西给齐（与卡片墙同一思路：不为每次点击单独发请求）。
 *
 * 🔴 `known === false` 表示「该路由没有对应的页面落点」（首页 / 未迁移页 / 未知路由），
 * 此时前端**隐藏**星标按钮 —— 没有落点的页面谈不上"收藏后能点开"。
 */
export interface HomePageStateResult {
  /** 是否是可收藏的页面（有旧页面类名且已登记元数据） */
  known: boolean;
  /** 回显的路由 */
  route: string;
  /** 旧页面类名（收藏键）；`known:false` 时为 null */
  name?: string | null;
  /**
   * 标题**词条 key**（如 `pages.routeTitles.utilityAdb`）。
   *
   * 🔴 宿主只回 key，文案由前端 `t(titleKey)` 按当前语言渲染。
   */
  titleKey?: string | null;
  /** 旧页面 Fluent 图标名 */
  iconFluent?: string;
  /** 换算后的 MDL2 码位（decimal） */
  iconGlyph?: number;
  /** 工具组名（与 `PageToolEnum` 成员同名，如 `Utility`） */
  toolType?: string;
  /** 是否系统页（`Node` 组）—— 这类页不显示收藏按钮 */
  isSystem: boolean;
  /** 是否已收藏（= 库里存在同名卡片行） */
  favorited: boolean;
  /** 卡片主键；未收藏时可能缺失 */
  cardId?: number | null;
  /** 数据库是否可用（不可用时点击会得到 `DbNotConfigured`） */
  dbAvailable: boolean;
  /** 数据库不可用的脱敏原因（`dbAvailable:false` 时有值） */
  dbError?: string | null;
  /** 该卡片当前的全局热键展示文本（无则缺失） */
  hotkey?: string | null;
  /** 该卡片的全局热键是否真的注册成功 */
  hotkeyRegistered?: boolean;
}

/** `native.HomeToggleFavorite` 的结果 */
export interface HomeToggleFavoriteResult {
  route: string;
  /** 旧页面类名（收藏键） */
  name: string;
  /** 标题**词条 key**（宿主只回 key，文案由前端渲染） */
  titleKey?: string | null;
  /** 切换后的收藏状态 */
  favorited: boolean;
  /** 收藏成功后的卡片投影（取消收藏时为 null）—— 前端可直接并进卡片墙 */
  card?: NavCardDto | null;
  /** 重建后的热键摘要词条 key */
  hotkeysKey: string;
  /** 摘要词条的占位符参数 */
  hotkeysParams: Record<string, string | number>;
}

/** `native.ScreenCutState` 的结果 */
export interface ScreenCutStateResult {
  /** 覆盖层是否活着（框选中 / 标注中） */
  active: boolean;
}

/**
 * `screencut.done` —— 截图会话终态。
 *
 * 🔴 **键可能缺失**（宿主桥接统一 `WhenWritingNull`）：取消时 `base64`/`savedPath`
 * 以**空串**给出（宿主侧用 `?? string.Empty` 归一，避免判 `undefined`）。
 */
export interface ScreenCutDonePayload {
  /** 用户取消（Esc / 右键 / 工具条「退出」/ Alt+F4） */
  canceled: boolean;
  /** 走「保存」按钮时的落盘路径（此时 base64 为空串，旧 ButtonSave 不回填页面图片） */
  savedPath: string;
  /** 完成时的成品 PNG Base64（无损；取消 / 落盘时为空串） */
  base64: string;
  /** 成品宽（物理像素） */
  width: number;
  /** 成品高（物理像素） */
  height: number;
  /** 是否已写入系统剪贴板 */
  clipboardCopied: boolean;
  /** 宿主回传的提示文案（逐字，本页负责展示） */
  notice: string;
}

/** `native.FFConverterProbe` 的结果 */
export interface FFConverterProbeResult {
  /** 是否探测到可用的 `ffmpeg.exe` */
  available: boolean;
  /** 解析到的绝对路径（未探测到为空串） */
  ffmpegPath: string;
}

/** `native.FFConverterFormats` 的结果 */
export interface FFConverterFormatsResult {
  /** 支持的目标格式（如 `MP4` / `MP3`，25 项） */
  formats: string[];
}

/** FFmpeg 单任务状态 */
export type FFmpegJobStatus =
  "Pending" | "Running" | "Completed" | "Canceled" | "Failed";

/** `native.FFConverterStart` 的入参 */
export interface FFConverterStartInput {
  /** 输入文件绝对路径列表（由前端选文件夹后展开） */
  inputs: string[];
  /** 输出文件夹绝对路径 */
  outputFolder: string;
  /** 目标格式（大写，如 `MP4`） */
  format: string;
  /** 并发度；<=0 表示由宿主按 CPU 核数取默认（核数/2） */
  maxParallel?: number;
}

/** `native.FFConverterStart` 的结果 */
export interface FFConverterStartResult {
  /** 本批次的任务（前端据此建表格行） */
  jobs: FFmpegJobDto[];
  /** 宿主实际采用的并发度 */
  maxParallel: number;
}

/** 单个转换任务（表格一行的初始快照） */
export interface FFmpegJobDto {
  /** 任务 Id（进度/结束消息据此对行） */
  taskId: string;
  /** 文件名（去扩展名） */
  fileName: string;
  /** 输入绝对路径 */
  inputPath: string;
  /** 输出绝对路径 */
  outputPath: string;
  /** 目标扩展名（含点，小写） */
  fileType: string;
  /** 源文件字节数 */
  sizeBytes: number;
  /** 源媒体总时长（秒） */
  totalDurationSeconds: number;
  /** 源媒体总时长文本 */
  totalDuration: string;
  progress: number;
  fps: string;
  frame: string;
  outputSizeBytes: number;
  bitrate: string;
  status: FFmpegJobStatus;
  error: string;
}

/** `native.VideoTranscriptProbe` 的结果 */
export interface VideoTranscriptProbeResult {
  /** 是否探测到可用的 `ffmpeg.exe`（抽音依赖） */
  ffmpegAvailable: boolean;
  /** 模型落盘目录（`%LOCALAPPDATA%\Yuandl.DevTools\WhisperModels`） */
  modelsDir: string;
  /** 模型清单与本地落盘状态 */
  models: VideoTranscriptModelDto[];
}

/** 单个 Whisper 模型的状态 */
export interface VideoTranscriptModelDto {
  /** 模型 Id（base / small / medium） */
  id: string;
  /** ggml 文件名 */
  fileName: string;
  /** 完整文件字节数 */
  sizeBytes: number;
  /** 本地是否已有完整文件 */
  available: boolean;
}

/** `native.DocumentProbe` 的结果（Word→PDF 渲染引擎 LibreOffice） */
export interface DocumentEngineDto {
  /** 引擎是否可用 */
  available: boolean;
  /** soffice 可执行文件完整路径（不可用时为空串） */
  path: string;
  /** 版本首行（可能为空） */
  version: string;
  /** 引擎缺失时给用户的官方下载页 */
  downloadUrl: string;
}

/** `native.DocumentWordToPdf` 的结果：成功给输出路径，取消给 canceled */
export type DocumentWordToPdfResult = { outputPath: string } | { canceled: true };

/** `native.VideoTranscriptStart` 的入参 */
export interface VideoTranscriptStartInput {  /** 输入媒体文件绝对路径（视频 / 音频均可；`downloadUrl` 非空时忽略） */
  input: string;
  /** Whisper 模型 Id */
  modelId: string;
  /** 识别语言（空串 = zh；auto = 自动检测） */
  language?: string;
  /** 媒体直链（视频直链解析页「提取文案」入口）：非空时宿主先下载到临时目录再转写 */
  downloadUrl?: string;
  /** 直链容器扩展名（决定临时文件后缀，异常输入回退 mp4） */
  downloadExt?: string;
}

/** `native.VideoTranscriptStart` 的结果 */
export interface VideoTranscriptStartResult {
  /** 任务 Id（进度/终态消息据此对行） */
  taskId: string;
}

/** `native.FrontEnvDevState` 的结果 */
export interface FrontEnvDevStateResult {
  /** 可用固定盘（`C:\` 形式） */
  drives: string[];
  /** 默认根目录（第一个固定盘） */
  defaultRootDir: string;
  /** 无盘时的兜底根目录 */
  fallbackRootDir: string;
  /** 当前是否管理员 */
  isAdmin: boolean;
  /** 部署步骤列表（前端勾选框据此渲染） */
  steps: FrontEnvDevStepDto[];
  /** 使用的 npm/pnpm 镜像源 */
  registry: string;
}

/** 部署步骤描述 */
export interface FrontEnvDevStepDto {
  /** 步骤 Id（宿主执行分派键，也是词条键后缀） */
  id: string;
  /** 进度权重 */
  weight: number;
}

/** `native.FrontEnvDevIsAdmin` 的结果 */
export interface FrontEnvDevIsAdminResult {
  isAdmin: boolean;
}

/** `native.FrontEnvDevStart` 的入参 */
export interface FrontEnvDevStartInput {
  /** 部署根目录（如 `D:\`） */
  rootDir: string;
  /** 勾选的步骤 Id 列表 */
  steps: string[];
}

/**
 * `native.DirCompare` 的单个差异项。
 *
 * `reason` 只在 `kind === 'modified'` 时有值：`size`（大小不同）/
 * `content`（大小相同但 SHA-256 不同）。开了「只比大小」时不会出现 `content`。
 */
export interface DirDiffItem {
  /** 相对路径（宿主已把分隔符归一为 `/`） */
  path: string;
  /** 差异类型 */
  kind: "added" | "removed" | "modified" | "same";
  leftSize: number;
  rightSize: number;
  /** `yyyy-MM-dd HH:mm:ss`；不存在时为空串 */
  leftModified: string;
  rightModified: string;
  reason?: "size" | "content" | "time-only";
}

/** 宿主返回的提示项（只给词条键 + 参数，文案由前端词条渲染） */
export interface HostWarning {
  messageKey: string;
  messageParams?: Record<string, string> | null;
}

/** `native.DirCompare` 的统计摘要 */
export interface DirDiffSummary {
  added: number;
  removed: number;
  modified: number;
  same: number;
  totalLeftBytes: number;
  totalRightBytes: number;
  /** 是否有条目被上限截断（结果不完整，需缩小范围或调高上限） */
  truncated: boolean;
  elapsedMs: number;
  /** 读不了 / 被占用的路径（不算失败） */
  warnings: HostWarning[];
}

/** `native.DirCompare` 的结果 */
export interface DirDiffOutcome {
  /** 被用户停止（items 是已比对出的部分结果） */
  canceled?: boolean;
  summary: DirDiffSummary;
  items: DirDiffItem[];
}

/** `native.DiskUsageScan` 的单层子项 */
export interface DiskUsageNode {
  name: string;
  path: string;
  isDirectory: boolean;
  /** 字节数（目录为递归累加值） */
  size: number;
  /** 目录内的文件数（文件恒为 1） */
  fileCount: number;
  modified: string;
}

/** `native.DiskUsageScan` / `native.DiskUsageDrives` 的驱动器容量 */
export interface DiskUsageDrive {
  /** 形如 `C:` */
  name: string;
  totalBytes: number;
  freeBytes: number;
  label: string;
}

/** `native.DiskUsageScan` 的结果（只含**一层**子项，页面按需下钻） */
export interface DiskUsageOutcome {
  /** 空串表示「此电脑」虚拟根 */
  path: string;
  name: string;
  totalSize: number;
  totalFiles: number;
  totalDirectories: number;
  elapsedMs: number;
  /** 是否因条目上限提前收手（此时 totalSize 是「至少这么大」） */
  truncated: boolean;
  children: DiskUsageNode[];
  /** 被合并进「其它」的项数与字节数 */
  othersCount: number;
  othersSize: number;
  warnings: string[];
  /** 只在虚拟根节点出现 */
  drives?: DiskUsageDrive[];
}

/** `native.DuplicateScan` 返回的一个重复组 */
export interface DuplicateGroup {
  /** 文件字节数（组内一致） */
  size: number;
  /** 全文件 SHA-256（十六进制小写） */
  hash: string;
  /** 组内文件路径 */
  paths: string[];
  /** 最后修改时间（取组内最新） */
  modified: string;
  /** 建议保留的那一个（层级最浅 + 路径最短 + 字典序） */
  keep: string;
  /** 可回收字节 = size × (paths.length - 1) */
  reclaimable: number;
}

/** `native.DuplicateScan` 的结果 */
export interface DuplicateOutcome {
  path: string;
  elapsedMs: number;
  /** 遍历到的文件总数 */
  scannedFiles: number;
  /** 按大小分组后进入比对的候选数 */
  candidates: number;
  /** 通过首尾块比对的数量 */
  blockMatched: number;
  /** 是否因条目上限提前收手 */
  truncated: boolean;
  /** 被用户停止（groups 是已扫到的部分结果） */
  canceled?: boolean;
  groups: DuplicateGroup[];
  duplicateFileCount: number;
  reclaimableBytes: number;
  warnings: HostWarning[];
}

/** `native.DuplicateRecycle` 的结果 */
export interface DuplicateRecycleResult {
  removed: string[];
  failed: Array<{ path: string; message: string }>;
  removedCount: number;
  failedCount: number;
}

/** `native.EnvCollect` 返回的一条环境变量 */
export interface EnvVariableEntry {
  name: string;
  /** 原始值（未展开 %VAR%） */
  value: string;
  /** 展开后的值 */
  expanded: string;
  /** `String` / `ExpandString` */
  kind: string;
  /** 出现过的层：process / user / machine */
  scopes: string[];
  /** 实际生效的值 */
  effective: string;
  /** 生效层 */
  effectiveScope: string;
}

/** PATH 里的一条 */
export interface EnvPathVariable {
  index: number;
  raw: string;
  expanded: string;
  scope: string;
  exists: boolean;
  /** empty / missing / duplicate / spaces / nonAscii / relative */
  issues: string[];
  executableCount: number;
}

/** 同名可执行文件落在多个 PATH 目录 */
export interface EnvPathConflict {
  name: string;
  directories: string[];
}

/** `native.EnvCollect` 的结果 */
export interface EnvOutcome {
  variables: EnvVariableEntry[];
  pathEntries: string[];
  pathDetails: EnvPathVariable[];
  conflicts: EnvPathConflict[];
  processCount: number;
  userCount: number;
  machineCount: number;
  /** 多层都存在但值不同的变量名 */
  shadowed: string[];
  warnings: HostWarning[];
  elapsedMs: number;
}

/** `native.EnvSetValue` / `EnvDeleteValue` / `EnvCleanPath` 的结果 */
export interface EnvWriteResult {
  scope: string;
  name: string;
  /** set / delete / clean */
  action: string;
  /** 清理动作的删除明细 */
  notes?: HostWarning[];
}

/** `file.HashDirectory` 参数 */
export interface HashDirectoryParams {
  /** 目录绝对路径 */
  path: string;
  /** 是否递归子目录 */
  recursive: boolean;
  /** 哈希算法，如 ["MD5","SHA256"] */
  algorithms: string[];
  /** 可选文件名通配符，如 *.zip */
  pattern?: string;
  /** 单文件大小上限（字节），超过跳过 */
  maxBytes?: number;
}

/** `file.HashDirectory` 结果行 */
export interface HashDirectoryRow {
  path: string;
  name: string;
  size: number;
  /** 算法名 → 大写十六进制哈希 */
  hashes: Record<string, string>;
}

/** `file.HashDirectory` 的跳过 / 失败条目（宿主只回词条键与参数） */
export interface HashDirectoryError {
  /** 出问题的文件绝对路径 */
  path: string;
  /** 前端词条键（`pages.hashList.errors.*`） */
  messageKey: string;
  /** 词条参数（path / maxBytes / detail） */
  messageParams?: Record<string, string> | null;
}

/** `file.HashDirectory` 结果 */
export interface HashDirectoryResult {
  directory: string;
  recursive: boolean;
  fileCount: number;
  totalBytes: number;
  elapsedMs: number;
  files: HashDirectoryRow[];
  errors: HashDirectoryError[];
}

/** `native.WakeOnLan` 结果 */
export interface WakeOnLanResult {
  /** 实际发出的魔术包总数（目标广播地址数 × 3 次重发） */
  sent: number;
  mac: string;
  port: number;
  /** 实际广播到的地址列表（全网广播 + 各网卡定向广播） */
  broadcast: string[];
}

/** `native.HostsRead` 结果 */
export interface HostsReadResult {
  content: string;
  path: string;
  isElevated: boolean;
  /** 宿主进程能否直接写 hosts（决定是否要走 UAC） */
  writable: boolean;
}

/** `native.HostsWrite` 结果 */
export interface HostsWriteResult {
  saved: boolean;
  flushed: boolean;
  /** flushdns 输出异常时的提示（null = 刷新成功） */
  flushError?: string | null;
}

/** hosts「方案」一项（`native.HostsListProfiles`，存 data 域的 `HostsProfile_Info` 表） */
export interface HostsProfileDto {
  /** 主键（方案按 Id 定位，不按名字 —— 名字允许改名） */
  id: number;
  name: string;
  description: string;
  /** 保存时的生效映射条数 */
  activeCount: number;
  /** 全文行数（宿主算好下发，列表不取全文） */
  lines: number;
  /** 保存时间（Unix 毫秒；格式化归前端，宿主不出本地化文本） */
  savedAtMs: number;
}

/** `native.HostsListProfiles` 结果 */
export interface HostsProfileListResult {
  items: HostsProfileDto[];
  /** 方案所在的表名（`HostsProfile_Info`，诊断用） */
  table: string;
}

/** `native.HostsSaveProfile` 结果 */
export interface HostsSaveProfileResult {
  saved: boolean;
  id: number;
  name: string;
  activeCount: number;
  /** 同名覆盖时为 true（新插入为 false） */
  updated: boolean;
}

/** `native.HostsReadProfile` 结果 */
export interface HostsProfileContentResult {
  id: number;
  name: string;
  content: string;
}

/** `native.HostsApplyProfile` 结果 */
export interface HostsApplyProfileResult {
  applied: boolean;
  id: number;
  name: string;
  flushed: boolean;
  flushError?: string | null;
  activeCount: number;
}

declare module "vue-router" {
  interface RouteMeta {
    /**
     * 页面标题的**词条 key** —— 指向 `pages.routeTitles.<titleKey>`。
     * 🔴 存 key 而不是文案本身：标签页标题 / 收藏卡片标题都要随语言切换。
     */
    titleKey?: string;
    /** 侧边菜单图标名（Element Plus 图标组件名） */
    icon?: string;
  }
}

/** Windows 服务条目（native.ServiceList） */
export interface WinServiceItem {
  name: string;
  displayName: string;
  status: string;
  /** .NET 的 ServiceStartMode 原始枚举名（Automatic / Manual / Disabled…） */
  startType: string;
  /**
   * 归一化的启动模式（宿主从注册表读，能区分「延迟自动」）。
   *
   * 🔴 不能用 `startType` 代替：.NET 的 `ServiceController.StartType`
   *    把「延迟自动」也报成 `Automatic` —— 界面上就分不出这两种自启动方式。
   */
  startMode: WinServiceStartMode;
  canStop: boolean;
}

/** 服务的启动模式（新建 / 修改时可选的四档） */
export type WinServiceStartMode = "auto" | "delayed-auto" | "manual" | "disabled";

/** 新建服务的入参（native.ServiceCreate） */
export interface WinServiceCreateOptions {
  /** 服务名（ServiceName，非显示名） */
  name: string;
  /** 显示名；为空时用服务名 */
  displayName?: string;
  /** 可执行文件的绝对路径（必须是已存在的 .exe） */
  binPath: string;
  /** 启动类型；缺省为 manual */
  startMode?: WinServiceStartMode;
  /** 服务描述 */
  description?: string;
}

/** 计划任务条目（native.TaskList） */
export interface WinTaskItem {
  /** 任务名（叶子名，不含文件夹） */
  name: string;
  /** 任务所在文件夹，根为 `\` */
  location: string;
  /** 下次触发时间；从不运行时为空串 */
  nextRun: string;
  /** 触发器类型稳定标识（逗号分隔，如 `Daily,Logon`）；未知时为空串 */
  triggers: string;
  /** 状态稳定标识：Ready / Running / Disabled / Queued / Unknown */
  status: string;
  /** 任务自带的描述（任务属性里的「描述」栏），可能为空串；悬停提示用 */
  description: string;
}

/** native.ServiceAction / TaskAction 的结果 */
export interface WinActionOkResult {
  ok: boolean;
  status?: string;
  output?: string;
}

/** native.WhoisQuery 的结果 */
export interface WhoisResult {
  query: string;
  server: string;
  text: string;
  elapsedMs: number;
}

/* ============ 网站压力测试（NativeBridge.Stress.cs） ============ */

/** 延迟直方图分桶（toMs 为 -1 表示无上界） */
export interface StressLatencyBucket {
  fromMs: number;
  toMs: number;
  count: number;
}

/** native.StressStatus 的最终报告 */
export interface StressReport {
  taskId: string;
  url: string;
  method: string;
  concurrency: number;
  durationSeconds: number;
  totalRequests: number;
  successCount: number;
  failCount: number;
  qps: number;
  avgMs: number;
  p50Ms: number;
  p90Ms: number;
  p99Ms: number;
  minMs: number;
  maxMs: number;
  histogram: StressLatencyBucket[];
  statusCodes: Record<string, number>;
  errorKinds: Record<string, number>;
  totalBytes: number;
  canceled: boolean;
  error: string;
}

/** 压测实时快照 */
export interface StressSnapshot {
  taskId: string;
  running: boolean;
  totalRequests: number;
  successCount: number;
  failCount: number;
  qps: number;
  avgMs: number;
  p90Ms: number;
  p99Ms: number;
  elapsedMs: number;
  phase: string;
  totalBytes: number;
}

/* ============ SSH / SFTP（NativeBridge.Ssh.cs） ============ */

/** native.SshConnect 的结果 */
export interface SshConnectResult {
  sessionId: string;
  host: string;
  port: number;
  user: string;
  serverVersion: string;
  fingerprint: string;
  hostKnown: boolean;
}

/** 远端目录项 */
export interface SshRemoteEntry {
  name: string;
  fullPath: string;
  isDirectory: boolean;
  isSymlink: boolean;
  size: number;
  sizeText: string;
  modified: string;
  permissions: string;
}

/** native.SshList 的结果 */
export interface SshListResult {
  path: string;
  entries: SshRemoteEntry[];
}

/** 传输结果 */
export interface SshTransferResult {
  localPath: string;
  remotePath: string;
  bytes: number;
  upload: boolean;
  elapsedMs: number;
}

/** 会话摘要 */
export interface SshSessionInfo {
  sessionId: string;
  host: string;
  port: number;
  user: string;
  shellOpen: boolean;
  sftpOpen: boolean;
}

/* ============================ 数据库只读浏览 ============================ */

/** 表/视图摘要（native.DbBrowseTables） */
export interface TableBrief {
  name: string;
  description: string;
  isView: boolean;
}

/** 字段摘要（native.DbBrowseColumns） */
export interface ColumnBrief {
  name: string;
  dataType: string;
  length: number;
  isPrimaryKey: boolean;
  isNullable: boolean;
  description: string;
}

/** 查询结果（native.DbBrowseQuery / DbBrowsePreview 内嵌 result） */
export interface DbQueryResult {
  columns: string[];
  rows: string[][];
  totalRows: number;
  returnedRows: number;
  truncated: boolean;
  /** 写语句的受影响行数（查询语句为 0） */
  affectedRows?: number;
  elapsedMs: number;
}

/* ============================ P6：文件时间戳（#46） ============================ */

/** `native.FileTimeApply` 里单个文件的时间快照（写入前的原值） */
export interface FileTimeSampleDto {
  path: string;
  size: number;
  createdUtc: string;
  modifiedUtc: string;
  accessedUtc: string;
  error?: string | null;
}

/** `native.FileTimeApply` 结果 */
export interface FileTimeResultDto {
  dryRun: boolean;
  total: number;
  changed: number;
  skipped: number;
  failed: number;
  samples: FileTimeSampleDto[];
  errors: string[];
}

/* ============================ P6：API 密钥保险箱（#48） ============================ */

/** 保险箱条目（**不含明文**，只有掩码） */
export interface SecretVaultItemDto {
  id: string;
  name: string;
  kind: string;
  note: string;
  tags: string;
  masked: string;
  length: number;
  createdUtc: string;
  updatedUtc: string;
}

/** `native.VaultList` 快照 */
export interface SecretVaultSnapshotDto {
  path: string;
  exists: boolean;
  items: SecretVaultItemDto[];
}

/* ============================ P6：窗口探测器（#49） ============================ */

/** 窗口节点（列表 / 控件树） */
export interface WindowNodeDto {
  /** 窗口句柄（用户态句柄值远小于 2^53，`number` 安全；回传宿主时按字符串拼接） */
  handle: number;
  title: string;
  className: string;
  processId: number;
  processName: string;
  visible: boolean;
  enabled: boolean;
  x: number;
  y: number;
  width: number;
  height: number;
  depth: number;
  childCount: number;
}

/** `native.WindowSpyInspect` 单窗口详情 */
export interface WindowDetailDto extends WindowNodeDto {
  threadId: number;
  owner: number;
  parent: number;
  root: number;
  controlId: number;
  styleHex: string;
  exStyleHex: string;
  styleFlags: string[];
  maximized: boolean;
  processPath: string;
  processStartUtc?: string | null;
}

/* ============================ P6：Git 仓库体检（#50） ============================ */

/** .git 内的大文件 */
export interface GitLooseFileDto {
  path: string;
  size: number;
}

/** git 对象（大对象排行项） */
export interface GitObjectEntryDto {
  sha: string;
  size: number;
  source: string;
}

/** `native.GitHealthInspect` 结果 */
export interface GitHealthResultDto {
  repoRoot: string;
  gitDir: string;
  isWorktree: boolean;
  branch: string;
  detached: boolean;
  headSha: string;
  branches: string[];
  tags: string[];
  branchCount: number;
  tagCount: number;
  lastCommitUtc?: string | null;
  remoteUrl: string;
  totalBytes: number;
  packBytes: number;
  looseBytes: number;
  packedObjectCount: number;
  looseCount: number;
  objectCount: number;
  commitCount: number;
  treeCount: number;
  blobCount: number;
  tagObjectCount: number;
  uncompressedBytes: number;
  largeGitFiles: GitLooseFileDto[];
  topBlobs: GitObjectEntryDto[];
  warnings: string[];
}

/* ============================ P6：进程句柄查看（#51） ============================ */

/** 单进程句柄数 */
export interface HandleProcessStatDto {
  processId: number;
  processName: string;
  handleCount: number;
}

/** `native.HandlesOverview` 结果 */
export interface HandleOverviewDto {
  elevated: boolean;
  totalHandles: number;
  processCount: number;
  accessibleProcesses: number;
  deniedProcesses: number;
  topProcesses: HandleProcessStatDto[];
  warnings: string[];
}

/** 进程打开的一个文件 */
export interface HandleFileEntryDto {
  path: string;
  handleHex: string;
  access: string;
  count: number;
}

/** `native.HandlesListProcess` 结果 */
export interface HandleProcessResultDto {
  processId: number;
  processName: string;
  totalHandles: number;
  scanned: number;
  fileHandles: number;
  truncated: boolean;
  items: HandleFileEntryDto[];
}

/** 打开某文件的句柄 */
export interface HandlePathMatchDto {
  processId: number;
  processName: string;
  handleHex: string;
  access: string;
  path: string;
}

/** `native.HandlesFindByPath` 结果 */
export interface HandlePathSearchResultDto {
  path: string;
  scannedHandles: number;
  scannedProcesses: number;
  timedOut: boolean;
  elevated: boolean;
  matches: HandlePathMatchDto[];
}

/* ============================ P6：AI 提示词模板（#47，data 域） ============================ */

/** AI 提示词模板（`AiPrompt_Info`） */
export interface AiPromptDto {
  id: number;
  name: string;
  category: string;
  content: string;
  description: string;
  tags: string;
  useCount: number;
  lastUsedTime?: string | null;
  createBy?: string | null;
  createTime: string;
  modifyBy?: string | null;
  modifyTime?: string | null;
}

/* ============================ P7：依赖树审计（#52） ============================ */

/** 一条直接依赖 */
export interface DirectDependencyDto {
  name: string;
  range: string;
  kind: string;
  resolvedVersion: string;
  resolvedPath: string;
  dev: boolean;
}

/** 某个版本的一次安装 */
export interface PackageOccurrenceDto {
  version: string;
  count: number;
  path: string;
  kind: string;
  requiredByCount: number;
  requiredBySample: string[];
}

/** 重复包（同名字多版本） */
export interface DuplicatePackageDto {
  name: string;
  versionCount: number;
  totalCount: number;
  versions: PackageOccurrenceDto[];
}

/** `native.DepTreeInspect` 结果 */
export interface DependencyTreeResultDto {
  projectDir: string;
  projectName: string;
  projectVersion: string;
  lockFile: string;
  lockKind: string;
  lockVersion: string;
  nodeCount: number;
  uniqueNameCount: number;
  duplicateNameCount: number;
  directCount: number;
  devDirectCount: number;
  missingCount: number;
  unreachableCount: number;
  unreachableSample: string[];
  edgeCount: number;
  unresolvedCount: number;
  direct: DirectDependencyDto[];
  duplicates: DuplicatePackageDto[];
  warnings: string[];
  elapsedMs: number;
}

/** 引入链上的一步 */
export interface ChainStepDto {
  name: string;
  version: string;
  range: string;
  path: string;
}

/** 一条引入链 */
export interface DependencyChainDto {
  version: string;
  path: string;
  steps: ChainStepDto[];
}

/** `native.DepTreeExplain` 结果 */
export interface DependencyExplainResultDto {
  packageName: string;
  occurrenceCount: number;
  chainCount: number;
  chains: DependencyChainDto[];
}

/* ============================ P7：敏感信息扫描（#54） ============================ */

/** 一条命中（🔴 只含掩码） */
export interface SecretFindingDto {
  file: string;
  line: number;
  column: number;
  ruleId: string;
  severity: string;
  masked: string;
  length: number;
  preview: string;
}

/** 规则命中统计 */
export interface SecretRuleStatDto {
  ruleId: string;
  matches: number;
}

/** `native.SecretScanRun` 结果 */
export interface SecretScanResultDto {
  root: string;
  singleFile: boolean;
  scannedFiles: number;
  scannedBytes: number;
  skippedFiles: number;
  binaryFiles: number;
  unreadableFiles: number;
  truncated: boolean;
  /** 被用户停止（findings 是已扫到的部分结果） */
  canceled?: boolean;
  ruleStats: SecretRuleStatDto[];
  findings: SecretFindingDto[];
  warnings: string[];
  elapsedMs: number;
}

/* ============================ P7：日志时间线（#55） ============================ */

/** 一份日志来源 */
export interface LogSourceDto {
  path: string;
  label: string;
}

/** 单份日志统计 */
export interface LogFileStatDto {
  path: string;
  label: string;
  index: number;
  ok: boolean;
  missing: boolean;
  error?: string | null;
  lines: number;
  parsed: number;
  skipped: number;
  truncated: boolean;
  firstTimeUtc?: string | null;
  lastTimeUtc?: string | null;
  spanMs: number;
  firstEpochMs?: number | null;
  offsetMs: number;
  timezoneShiftHours?: number | null;
}

/** 归并后的一条日志 */
export interface LogEntryDto {
  fileIndex: number;
  file: string;
  line: number;
  timeUtc: string;
  epochMs: number;
  level: string;
  traceId: string;
  message: string;
}

/** traceId 统计 */
export interface LogTraceStatDto {
  traceId: string;
  count: number;
  firstEpochMs: number;
}

/** `native.LogTimelineAnalyze` 结果 */
export interface LogTimelineResultDto {
  fileCount: number;
  totalLines: number;
  parsedLines: number;
  skippedLines: number;
  truncated: boolean;
  firstTimeUtc?: string | null;
  lastTimeUtc?: string | null;
  files: LogFileStatDto[];
  entries: LogEntryDto[];
  traces: LogTraceStatDto[];
  warnings: string[];
  elapsedMs: number;
}

/* ============ Vite 项目一键搭建（#60 / NativeBridge.ViteScaffold.cs） ============ */

/** 本机 Node 与包管理器探测结果 */
export interface ViteScaffoldEnvResult {
  nodeAvailable: boolean;
  nodePath: string;
  nodeVersion: string;
  managers: ViteScaffoldManagerDto[];
}

/** 单个包管理器 */
export interface ViteScaffoldManagerDto {
  id: "npm" | "pnpm" | "yarn" | string;
  path: string;
  version: string;
}

/** 搭建向导参数（`native.ViteScaffoldStart` 的入参） */
export interface ViteScaffoldRequestDto {
  parentDirectory: string;
  projectName: string;
  template: "vue" | "react";
  typeScript: boolean;
  cssLanguage: "css" | "scss" | "less";
  scriptSetup: boolean;
  /** element-plus / pinia / router / axios / eslint / vitest */
  addons: string[];
  packageManager: "npm" | "pnpm" | "yarn";
  gitInit: boolean;
  installDependencies: boolean;
  generateEnvFiles: boolean;
  generateGitignore: boolean;
  generateEditorconfig: boolean;
}

/** 搭建启动结果 */
export interface ViteScaffoldStartedDto {
  taskId: string;
}

/** 宿主回推：一行搭建日志 */
export interface ViteScaffoldLogPayload {
  taskId: string;
  /** 自家步骤的词条键（与 detail 二选一） */
  messageKey?: string | null;
  messageParams?: Record<string, string> | null;
  /** 包管理器 / git 的原始输出 */
  detail?: string | null;
  level: "info" | "warn" | "error" | string;
}

/** 宿主回推：搭建终态 */
export interface ViteScaffoldDonePayload {
  taskId: string;
  success: boolean;
  canceled: boolean;
  directory: string;
  messageKey?: string | null;
  messageParams?: Record<string, string> | null;
}

/** 单项依赖探测结果（#12，对应 C# `DependencyStatus`） */
export interface DependencyStatusDto {
  /** 稳定标识（node / pnpm / git …） */
  id: string;
  /** 展示名（弹窗标题用） */
  displayName: string;
  /** 是否找到了可执行文件 */
  found: boolean;
  /** 可执行文件完整路径（未找到为空串） */
  path: string;
  /** 报告的版本号（首行，可能为空） */
  version: string;
  /** 版本是否满足最低要求（未设要求恒 true） */
  versionOk: boolean;
  /** 官网下载页 */
  downloadUrl: string;
  /** winget 包 id（null = 无 winget 包） */
  wingetId: string | null;
}

/** 一次探测的结果（#12） */
export interface DependencyProbeResultDto {
  items: DependencyStatusDto[];
  /** winget 是否可用（决定弹窗里有没有「一键安装」按钮） */
  wingetAvailable: boolean;
}

/** 依赖安装启动结果 */
export interface DependencyStartedDto {
  taskId: string;
}

/** 宿主回推：一行依赖安装日志 */
export interface DependencyLogPayload {
  taskId: string;
  line: string;
  level: "info" | "error" | "done" | string;
}

/** 宿主回推：依赖安装终态（成功时带重新探测的状态） */
export interface DependencyDonePayload {
  taskId: string;
  ok: boolean;
  canceled: boolean;
  status?: DependencyStatusDto | null;
}

/* ============================ Git 代码审查（#10 GitDiffReviewer 复刻） ============================ */

/** 变更状态（宿主侧枚举的小写字符串） */
export type GitReviewChangeStatusDto =
  | "added"
  | "modified"
  | "deleted"
  | "renamed"
  | "copied"
  | "typechanged"
  | "broken"
  | "unknown"
  | string;

/** 单个文件的变更条目 */
export interface GitReviewChangeEntryDto {
  path: string;
  oldPath: string | null;
  status: GitReviewChangeStatusDto;
  score: string | null;
  insertions: number;
  deletions: number;
  binary: boolean;
}

/** 一次「基线 → 目标」的变更集 */
export interface GitReviewChangeSetDto {
  repoRoot: string;
  baseSha: string;
  targetSha: string;
  baseShort: string;
  targetShort: string;
  nonFastForward: boolean;
  truncated: boolean;
  totalInsertions: number;
  totalDeletions: number;
  entries: GitReviewChangeEntryDto[];
}

/** 已登记仓库 */
export interface GitReviewRepoInfoDto {
  path: string;
  name: string;
  addedAt: string;
}

/** `native.GitReviewBootstrap` 结果 */
export interface GitReviewBootstrapDto {
  repos: GitReviewRepoInfoDto[];
  activeRepo: string;
}

/** `native.GitReviewListChanges` 结果 */
export interface GitReviewListChangesDto {
  changeSet: GitReviewChangeSetDto;
  headSha: string;
}

/** 提交历史条目 */
export interface GitReviewCommitDto {
  sha: string;
  short: string;
  message: string;
  author: string;
  /** ISO 8601（宿主 git %aI，字段名 dateIso） */
  dateIso: string;
}

/** `native.GitReviewGetFileContent` 结果 */
export interface GitReviewFileContentDto {
  oldText: string;
  newText: string;
  binary: boolean;
  truncated: boolean;
  language: string;
  encoding: string;
  size: number;
  modifiedUtc: string | null;
}

/* ============================ 视频直链解析（#8 方案 C，B5） ============================ */

/** 一条可用直链（yt-dlp formats[] 条目投影） */
export interface VideoLinkFormatDto {
  formatId: string;
  ext: string;
  url: string;
  width: number | null;
  height: number | null;
  fps: number | null;
  vcodec: string;
  acodec: string;
  filesize: number | null;
  filesizeApprox: number | null;
  tbr: number | null;
  formatNote: string;
  protocol: string;
}

/** `native.VideoParse` 结果 */
export interface VideoLinkInfoDto {
  requestedUrl: string;
  webpageUrl: string;
  title: string;
  uploader: string;
  durationSeconds: number | null;
  thumbnail: string;
  extractor: string;
  isLive: boolean;
  formats: VideoLinkFormatDto[];
  elapsedMs: number;
}

/** `native.VideoParse` 被取消时的部分结果 */
export interface VideoParseCanceledDto {
  canceled: true;
}

/** `native.VideoDownloadStart` 的入参（解析页操作列「下载」） */
export interface VideoDownloadStartInput {
  /** 媒体直链（direct 模式必需） */
  url: string;
  /** 容器扩展名（mp4 / webm / m4a …） */
  ext: string;
  /** 视频标题（用于命名保存文件） */
  title: string;
  /** 清晰度标签（拼进文件名） */
  formatNote?: string;
  /** 视频页面地址（ytdlp 模式必需） */
  webpageUrl?: string;
  /** yt-dlp 格式 Id（ytdlp 模式必需） */
  formatId?: string;
  /** 下载模式：direct = 直链流式；ytdlp = yt-dlp 子进程（m3u8/DASH/分离流） */
  mode: "direct" | "ytdlp";
  /** 用户自填的 yt-dlp.exe 路径（空则走配置/依赖注册表） */
  ytDlpPath?: string;
}

/** `native.VideoDownloadStart` 的结果 */
export interface VideoDownloadStartResult {
  /** 任务 Id（进度/终态消息据此对行） */
  taskId: string;
  /** 预计算的保存路径（最终扩展名可能因 yt-dlp 合并而不同） */
  savePath: string;
}

/* 翻译（多引擎，移植自「开发工具集」Yuandl.Extensions.Translator）              */

/** `native.Translate` 的入参（语种用规范代码：auto / zh-CN / zh-TW / en / ja …） */
export interface TranslateRequestDto {
  /** 引擎键：bing / microsoft / baidu / youdao / deepl / api */
  engine: string;
  /** 原文 */
  text: string;
  /** 源语言（auto = 自动检测） */
  from: string;
  /** 目标语言 */
  to: string;
}

/** `native.Translate` 的结果（引擎失败折成 ok:false，不抛异常） */
export interface TranslateOutcomeDto {
  /** 是否成功 */
  ok: boolean;
  /** 译文；失败时为空串 */
  text: string;
  /** 引擎检测到的源语言（引擎返回才有） */
  detected?: string | null;
  /** 失败原因；成功时为 null */
  error?: string | null;
}

/** `native.GetTranslatorConfig` 的结果（appsettings `Translator` 段原值） */
export interface TranslatorConfigResult {
  config: {
    Engine?: string;
    Microsoft?: { Key?: string; Region?: string };
    Baidu?: { AppId?: string; Key?: string };
    Youdao?: { AppId?: string; Key?: string };
    DeepL?: { Key?: string };
    Api?: { Url?: string; Token?: string };
  };
}

/* 屏幕明暗调节（GDI Gamma Ramp）                                                 */

/** `native.ScreenAdjustApply` 的入参（全部为 -100–100 或约定区间的数值） */
export interface ScreenAdjustParamsDto {
  /** 亮度 0–100（默认 100 = 原始） */
  brightness: number;
  /** 对比度 -100–100 */
  contrast: number;
  /** 伽马 0.1–5（<1 提亮 >1 压暗） */
  gamma: number;
  /** 色温 1500–12000 K（6500 = 中性） */
  kelvin: number;
  /** 饱和度 -100–100（曲线近似） */
  saturation: number;
  /** 红通道增益 -100–100 */
  red: number;
  /** 绿通道增益 -100–100 */
  green: number;
  /** 蓝通道增益 -100–100 */
  blue: number;
}

/** 屏幕调节持久化配置（appsettings `ScreenAdjust` 段原值） */
export interface ScreenAdjustConfig {
  Brightness?: number;
  Contrast?: number;
  Gamma?: number;
  Kelvin?: number;
  Saturation?: number;
  Red?: number;
  Green?: number;
  Blue?: number;
  /** 宿主启动时自动恢复上次档位 */
  RestoreOnStart?: boolean;
}

/** `native.ScreenAdjustGetConfig` 的结果 */
export interface ScreenAdjustConfigResult {
  config: ScreenAdjustConfig;
}

/* 文件 / 文件夹监控（FileSystemWatcher + 攒批推送）                              */

/** `native.FileWatcherStart` 的入参 */
export interface FileWatcherStartInput {
  /** 要监控的目录（绝对路径） */
  path: string;
  /** 是否包含子目录 */
  includeSubdirs: boolean;
  /** 监控「新增」 */
  watchCreated: boolean;
  /** 监控「修改」 */
  watchChanged: boolean;
  /** 监控「删除」 */
  watchDeleted: boolean;
  /** 监控「重命名」 */
  watchRenamed: boolean;
  /** 文件名过滤（如 `*.log`；空 = 全部） */
  pattern: string;
  /** 批量推送间隔毫秒（100–5000） */
  batchMs: number;
}

/** 单条监控事件 */
export interface FileWatcherEventDto {
  /** 事件类型：created / changed / deleted / renamed / error */
  type: string;
  /** 名称（重命名后） */
  name: string;
  /** 旧名（仅重命名） */
  oldName?: string | null;
  /** 完整路径 */
  path: string;
  /** 是否目录 */
  isDirectory: boolean;
  /** 文件大小（能取到才有） */
  size: number;
  /** 事件时间（ISO 8601） */
  time: string;
}

/** `file-watcher.events` 回推负载 */
export interface FileWatcherEventsPayload {
  sessionId: string;
  events: FileWatcherEventDto[];
  /** 本批被折叠掉的溢出条数 */
  overflow: number;
}

/** HTML 转视频的任务状态 */
export type HtmlVideoStatus =
  | "Pending"
  | "Running"
  | "Completed"
  | "Canceled"
  | "Failed";

/** HTML 转视频的执行阶段 */
export type HtmlVideoPhase = "render" | "encode" | "done";

/** `native.HtmlVideoProbe` 的返回 */
export interface HtmlVideoProbeResult {
  /** 是否找到 Chrome/Edge */
  browserAvailable: boolean;
  /** 浏览器可执行文件路径（未找到为空串） */
  browserPath: string;
  /** 是否找到 ffmpeg */
  ffmpegAvailable: boolean;
  /** ffmpeg 路径（未找到为空串） */
  ffmpegPath: string;
  /** 本机可用的 H.264 编码器（按推荐顺序，首项即默认值） */
  h264Encoders: string[];
  /** 推荐的 H.264 编码器 */
  preferredEncoder: string;
  /** 是否支持 WebM（libvpx-vp9） */
  vp9: boolean;
}

/** `native.HtmlVideoStart` 的单个任务入参 */
export interface HtmlVideoJobInput {
  /** 任务显示名 */
  name?: string;
  /** 源类型：file / url / html */
  sourceKind: "file" | "url" | "html";
  /** 文件路径、网址，或 HTML 源码 */
  sourcePath: string;
  /** 视口宽度 */
  width: number;
  /** 视口高度 */
  height: number;
  /** 目标帧率 */
  fps: number;
  /** 录制时长上限（秒）：固定时长模式下就是录制时长 */
  durationSeconds: number;
  /** 收尾方式：duration（录满即停）/ script（页面自报播完即停） */
  stopMode?: "duration" | "script";
  /** 自动收尾的判断表达式（返回 true 即停） */
  stopScript?: string;
  /** 判定结束后继续多录的毫秒数 */
  tailMs?: number;
  /** 开始前等待（毫秒） */
  waitBeforeMs?: number;
  /** 背景色（十六进制） */
  background?: string;
  /** mp4 / webm */
  format?: "mp4" | "webm";
  /** 编码器名 */
  encoder?: string;
  /** 质量 CRF */
  crf?: number;
  /** libx264 预设 */
  preset?: string;
  /** 初始化脚本（导航后、抓帧前执行） */
  initScript?: string;
  /** 开始脚本（抓帧就绪后执行，如 startPlay()） */
  startScript?: string;
  /** 是否自动铺满舞台（内置录屏模式 + 舞台缩放，缺省开启） */
  autoFit?: boolean;
  /** 隐藏元素 CSS */
  hideCss?: string;
  /** 可选的配音音频文件路径（字幕转语音成品），编码时混入视频 */
  audioPath?: string;
}

/** `native.HtmlVideoStart` 的入参 */
export interface HtmlVideoStartInput {
  /** 任务列表 */
  jobs: HtmlVideoJobInput[];
  /** 成品输出目录（必须已存在） */
  outputFolder: string;
  /** 并发度（1~3；0 表示自动） */
  maxParallel: number;
}

/** HTML 转视频任务行（宿主回传的完整快照） */
export interface HtmlVideoJobDto {
  /** 任务 Id（进度/终态消息据此对行） */
  taskId: string;
  /** 任务显示名 */
  name: string;
  /** 源类型 */
  sourceKind: string;
  /** 源描述（路径或网址） */
  sourcePath: string;
  /** 成品输出路径 */
  outputPath: string;
  /** 视口宽度 */
  width: number;
  /** 视口高度 */
  height: number;
  /** 目标帧率 */
  fps: number;
  /** 录制时长上限（秒） */
  durationSeconds: number;
  /** 收尾方式 */
  stopMode: string;
  /** 自动收尾表达式 */
  stopScript: string;
  /** 结束后额外保留的毫秒数 */
  tailMs: number;
  /** 开始前等待（毫秒） */
  waitBeforeMs: number;
  /** 背景色 */
  background: string;
  /** mp4 / webm */
  format: string;
  /** 编码器 */
  encoder: string;
  /** 质量 CRF */
  crf: number;
  /** 预设 */
  preset: string;
  /** 初始化脚本 */
  initScript: string;
  /** 开始脚本 */
  startScript: string;
  /** 隐藏 CSS */
  hideCss: string;
  /** 配音音频路径（空串表示无配音） */
  audioPath: string;
  /** 运行态 */
  status: HtmlVideoStatus;
  /** 当前阶段 */
  phase: HtmlVideoPhase;
  /** 总进度 0-100 */
  progress: number;
  /** 已抓帧数 */
  renderedFrames: number;
  /** 预期总帧数 */
  totalFrames: number;
  /** 实测帧率 */
  realFps: number;
  /** 已耗时（秒） */
  elapsedSeconds: number;
  /** 成品字节数 */
  outputSizeBytes: number;
  /** 失败原因 */
  error: string;
}

/** `native.HtmlVideoStart` 的返回 */
export interface HtmlVideoStartResult {
  /** 本批次任务 */
  jobs: HtmlVideoJobDto[];
  /** 实际并发度 */
  maxParallel: number;
}

/** `native.SubtitleTtsStart` 的入参 */
export interface SubtitleTtsStartInput {
  /** SRT 字幕文件绝对路径 */
  srtPath: string;
  /** 音色短名（如 zh-CN-XiaoxiaoNeural） */
  shortName: string;
  /** 语速调整百分比（0 正常，正数加快） */
  rate: number;
  /** 音量（1~100） */
  volume: number;
  /** 超长句变速上限（1.0~2.0，默认 1.35） */
  maxSpeed: number;
  /** 成品格式：mp3 / m4a / wav */
  format: "mp3" | "m4a" | "wav";
  /** 输出目录（必须已存在） */
  outputFolder: string;
}

/** `native.SubtitleTtsStart` 的返回 */
export interface SubtitleTtsStartResult {
  /** 成品音频的预期输出路径 */
  outputPath: string;
}
