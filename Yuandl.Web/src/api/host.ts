import type {
  DependencyExplainResultDto,
  DependencyTreeResultDto,
  AsmInspectResultDto,
  FwStatusDto,
  FwRulesResultDto,
  IisOverviewDto,
  LogSourceDto,
  LogTimelineResultDto,
  SecretScanResultDto,
  AppSettingsResult,
  ColumnBrief,
  DbQueryResult,
  TableBrief,
  AppTableName,
  ApiSendRequest,
  HashDirectoryParams,
  HashDirectoryResult,
  WakeOnLanResult,
  HostsReadResult,
  HostsWriteResult,
  HostsApplyProfileResult,
  HostsProfileContentResult,
  HostsProfileListResult,
  HostsSaveProfileResult,
  ApiWebSocketState,
  BatchRenameOptions,
  BatchRenameOutcome,
  BatchRenameUndoResult,
  CertificateResult,
  CertificateProbeResult,
  CertificateScanResult,
  DevCertInfoDto,
  DevCertListResult,
  DevCertExportFormat,
  BundleScanResultDto,
  EventLogQueryResult,
  FileLockKillResultDto,
  FileLockQueryResultDto,
  LicenseScanResultDto,
  GifComposeResultDto,
  GifInfoDto,
  GifSplitResultDto,
  RedisCommandResultDto,
  RedisConnectResultDto,
  RedisDeleteResultDto,
  RedisKeyDetailDto,
  RedisScanResultDto,
  RedisSetResultDto,
  RedisTtlResultDto,
  JwtSignResultDto,
  RuntimesCollectResultDto,
  FileTimeResultDto,
  SecretVaultItemDto,
  SecretVaultSnapshotDto,
  WindowNodeDto,
  WindowDetailDto,
  GitHealthResultDto,
  HandleOverviewDto,
  HandleProcessResultDto,
  HandlePathSearchResultDto,
  SignatureKeyPairDto,
  SignatureSignResultDto,
  SignatureVerifyResultDto,
  WebServerDetectDto,
  WebServerValidateResultDto,
  HexChunkDto,
  HexFileInfoDto,
  HexSearchResultDto,
  ChatListModelsResult,
  ChatSendRequest,
  AiToolRequest,
  CleanupCommandListResult,
  CleanupOpenResult,
  CleanupSelectAllResult,
  CleanupSelection,
  CleanupTab,
  ClipboardImageResult,
  ClipboardTextResult,
  ColorPickerStateResult,
  ComparisonResultDto,
  CopyTextResult,
  DataDeleteResult,
  DataInsertManyResult,
  DataInsertResult,
  DataListResult,
  DataUpdateResult,
  RdpConnectPayload,
  RdpCredentialItem,
  RdpTestResult,
  DatabaseConnectionConfigDto,
  DatabaseSyncConfigDto,
  DbSyncAddTaskResult,
  DbSyncBackupResult,
  DbSyncDeleteTaskResult,
  DbSyncParseResult,
  DbSyncRestoreResult,
  DbSyncSaveTaskResult,
  DbSyncStartSyncResult,
  DbSyncStopSyncResult,
  DbSyncTaskListResult,
  DbSyncTestConnectionResult,
  EncodingInfo,
  FileDetails,
  FileDialogOptions,
  FileEntry,
  FileExistsResult,
  FileListResult,
  FilePickResult,
  FileReadBase64Result,
  FileReadResult,
  FileWriteResult,
  GifBeginResult,
  HomeCardsResult,
  HomePageStateResult,
  HomeSetShortcutResult,
  HomeShortcutDescription,
  HomeToggleFavoriteResult,
  RecorderStartOptions,
  ScreenCutStateResult,
  FFConverterProbeResult,
  FFConverterFormatsResult,
  FFConverterStartInput,
  FFConverterStartResult,
  HtmlVideoProbeResult,
  HtmlVideoStartInput,
  HtmlVideoStartResult,
  SubtitleTtsStartInput,
  SubtitleTtsStartResult,
  VideoTranscriptProbeResult,
  VideoTranscriptStartInput,
  VideoTranscriptStartResult,
  FrontEnvDevStateResult,
  FrontEnvDevIsAdminResult,
  FrontEnvDevStartInput,
  HotkeyListResult,
  HostInfo,
  FileIconItem,
  InstalledApp,
  KeystoreGenerateInput,
  KeystoreGenerateResult,
  KeytoolPathResult,
  MqttClientStateResult,
  MqttServerClientsResult,
  MqttServerStateResult,
  MouseKeyPlayResult,
  MouseKeyRecordResult,
  MouseKeyStateResult,
  MouseKeyStopResult,
  NetworkAdapterListResult,
  NetworkApplyResult,
  NetworkMode,
  NewWindowResult,
  CalendarWidgetPreset,
  CalendarWidgetState,
  DynamicIslandAnchor,
  DynamicIslandPomodoroInput,
  DynamicIslandState,
  DynamicIslandToolEntry,
  OpenExternalResult,
  UpdateCheckResult,
  CleanJunkResult,
  OptimizeApplyResult,
  OptimizeSettingsResult,
  OptimizeUndoResult,
  OptimizeSystemTool,
  PingResult,
  PickerOverlayResult,
  InstalledFontsResult,
  DirDiffOutcome,
  DiskUsageOutcome,
  DiskUsageDrive,
  DuplicateOutcome,
  DuplicateRecycleResult,
  EnvOutcome,
  PortManagerKillResult,
  PortScanProgress,
  ScreenZoomResult,
  PortManagerListResult,
  PortManagerRestartResult,
  PortManagerStopResult,
  PortProxyAddResult,
  PortProxyDeleteResult,
  PortProxyListResult,
  PortProxyRunningIdsResult,
  PortProxySaveResult,
  PortProxyStartResult,
  PortProxyStopResult,
  ProcessInfo,
  SerialConvertTextResult,
  SaveAppSettingsResult,
  AboutInfo,
  AiConnectTestResult,
  AiProviderListResult,
  AiProviderTemplateResult,
  DatabaseTestResult,
  SaveAiProviderResult,
  ToolPathCheckResult,
  SerialOptionsResult,
  SerialStateResult,
  ShareResult,
  ShortcutKeyPress,
  SinglePathPickResult,
  SocketClientStateResult,
  SocketServerClientsResult,
  SocketServerStateResult,
  SpecialFolderResult,
  StartupItem,
  SystemInfoResult,
  TextReplaceParams,
  TextReplaceResult,
  TimeZoneListResult,
  TimestampConvertResult,
  WindowAction,
  WindowActionResult,
  WinActionOkResult,
  WinServiceCreateOptions,
  WinServiceItem,
  WinServiceStartMode,
  WinTaskItem,
  WhoisResult,
  StressReport,
  StressSnapshot,
  SshConnectResult,
  SshListResult,
  SshTransferResult,
  SshSessionInfo,
  EnvWriteResult,
  ViteScaffoldEnvResult,
  ViteScaffoldRequestDto,
  ViteScaffoldStartedDto,
  DependencyProbeResultDto,
  DependencyStartedDto,
  GitReviewBootstrapDto,
  GitReviewChangeSetDto,
  GitReviewCommitDto,
  GitReviewFileContentDto,
  GitReviewListChangesDto,
  VideoLinkInfoDto,
  VideoParseCanceledDto,
  VideoDownloadStartInput,
  VideoDownloadStartResult,
  DocumentEngineDto,
  DocumentWordToPdfResult,
  TranslateRequestDto,
  TranslateOutcomeDto,
  TranslatorConfigResult,
  ScreenAdjustParamsDto,
  ScreenAdjustConfigResult,
  FileWatcherStartInput,
} from "@/types/host";
import type {
  AdbApkPayload,
  AdbDevicePayload,
  AdbEnvCheckPayload,
  AdbFileListPayload,
  AdbLogEntryPayload,
  AdbRecordStopPayload,
  GifStatePayload,
  MusicCloudSearchPayload,
  MusicSongPayload,
  MusicStatePayload,
  RecorderDevicesPayload,
  RecorderStartResult,
  RecorderStatePayload,
  TtsStatePayload,
  TtsVoicePayload,
} from "@/api/messages";
import { invokeDomain, isDomainAvailable, NO_TIMEOUT } from "@/api/bridge";

/**
 * 宿主能力客户端（按域分组，与 C# 侧一一对应，方案 §5.1）
 * - 每个方法都返回**业务数据**（已拆解 BridgeResult），失败抛 `HostCallError`；
 * - 链路不可用抛 `HostUnavailableError`；超时抛 `HostTimeoutError`；
 * - 需要"原始字符串"或自定义错误策略时，改用 `@/api/bridge` 的 `callDomain`。
 */
export const hostApi = {
  /** 宿主基础能力 */
  shell: {
    /** 连通性自检 */
    async ping(message: string): Promise<PingResult> {
      return invokeDomain<PingResult>("shell", "Ping", [message]);
    },

    /** 获取宿主与环境信息 */
    async getHostInfo(): Promise<HostInfo> {
      return invokeDomain<HostInfo>("shell", "GetHostInfo");
    },

    /**
     * 把**原生壳文案**推给宿主（WPF 标题栏 tooltip / 托盘菜单 / 状态栏）。
     *
     * 🔴 宿主不维护自己的 i18n 资源：界面语言由前端切换，切完把整包文案推过去，
     *    宿主只保存快照并套到 WPF 控件上。
     */
    async setNativeText(
      text: Record<string, string>,
    ): Promise<{ applied: boolean }> {
      return invokeDomain("shell", "SetNativeText", [JSON.stringify(text)]);
    },

    /**
     * 通知宿主「首屏页面已渲染完成」（启动揭幕信号）。
     *
     * 由 `main.ts` 在路由首屏渲染后的下一帧调用（见该处注释）；
     * 宿主收到即把主窗口摆回屏幕中央并关闭启动加载动画。
     * 无参数、无业务数据 —— 调用本身就是全部内容。
     */
    async setFrontendReady(): Promise<{ ready: boolean }> {
      return invokeDomain("shell", "SetFrontendReady");
    },
  },

  /** 本地文件与原生文件对话框 */
  file: {
    /** 返回是否存在。 */
    async exists(path: string): Promise<FileExistsResult> {
      return invokeDomain<FileExistsResult>("file", "Exists", [path]);
    },

    /** 读取文本。 */
    async readText(path: string): Promise<FileReadResult> {
      return invokeDomain<FileReadResult>("file", "ReadText", [path]);
    },

    /**
     * 读取文件并返回 Base64（供图片等二进制内容使用）。
     *
     * 与 `readText` 的区别：后者按文本解码，二进制内容会被损坏。
     */
    async readBase64(path: string): Promise<FileReadBase64Result> {
      return invokeDomain<FileReadBase64Result>("file", "ReadBase64", [path]);
    },

    /** 写入文本。 */
    async writeText(path: string, content: string): Promise<FileWriteResult> {
      return invokeDomain<FileWriteResult>("file", "WriteText", [
        path,
        content,
      ]);
    },

    /**
     * 写入**二进制**文件（内容以 Base64 传入）。
     *
     * 与 `writeText` 配对：文本走 UTF-8 编码，二进制（ICO / 图片）必须走这条，
     * 否则字节会被编码器改写。桥接参数只支持字符串，故二进制一律以 Base64 传递。
     */
    async writeBase64(path: string, base64: string): Promise<FileWriteResult> {
      return invokeDomain<FileWriteResult>("file", "WriteBase64", [
        path,
        base64,
      ]);
    },

    /** 列出。 */
    async list(path: string): Promise<FileListResult> {
      return invokeDomain<FileListResult>("file", "List", [path]);
    },

    /** 获取信息。 */
    async getInfo(path: string): Promise<FileEntry> {
      return invokeDomain<FileEntry>("file", "GetInfo", [path]);
    },

    /** 取系统特殊目录绝对路径 */
    async getSpecialFolder(name: string): Promise<SpecialFolderResult> {
      return invokeDomain<SpecialFolderResult>("file", "GetSpecialFolder", [
        name,
      ]);
    },

    /**
     * 弹出系统"打开文件"对话框。
     *
     * 🔴 这是**模态**对话框，调用会阻塞到用户选择完毕，时长完全由人决定，
     *    所以传 `0` 关掉默认 10s 超时 —— 给固定超时会导致「用户在对话框里
     *    停留超过 10 秒 → Promise 已 reject → 选完的文件被静默丢弃」，
     *    表现为「第一次选没反应，第二次才行」（用户实测，2026-10-30）。
     */
    async pickOpen(options: FileDialogOptions = {}): Promise<FilePickResult> {
      return invokeDomain<FilePickResult>(
        "file",
        "PickOpen",
        [JSON.stringify(options)],
        NO_TIMEOUT,
      );
    },

    /** 弹出系统"选择文件夹"对话框（模态，不设超时，理由同 {@link pickOpen}） */
    async pickFolder(
      options: FileDialogOptions = {},
    ): Promise<SinglePathPickResult> {
      return invokeDomain<SinglePathPickResult>(
        "file",
        "PickFolder",
        [JSON.stringify(options)],
        NO_TIMEOUT,
      );
    },

    /** 弹出系统"另存为"对话框（模态，不设超时，理由同 {@link pickOpen}） */
    async pickSave(
      options: FileDialogOptions = {},
    ): Promise<SinglePathPickResult> {
      return invokeDomain<SinglePathPickResult>(
        "file",
        "PickSave",
        [JSON.stringify(options)],
        NO_TIMEOUT,
      );
    },

    /** 枚举目录并批量计算文件哈希（MD5/SHA1/SHA256/SHA512，宿主流式 IO；大目录耗时较长，放宽超时） */
    async hashDirectory(
      params: HashDirectoryParams,
    ): Promise<HashDirectoryResult> {
      return invokeDomain<HashDirectoryResult>(
        "file",
        "HashDirectory",
        [JSON.stringify(params)],
        600_000,
      );
    },

    /** 取系统可用编码列表（供"更改编码"下拉） */
    async getEncodings(): Promise<EncodingInfo[]> {
      return invokeDomain<EncodingInfo[]>("file", "GetEncodings");
    },

    /** 批量文本查找/替换/还原备份（一次调用完成，避免文件 IO 往返；大目录耗时较长，放宽超时） */
    async textReplace(params: TextReplaceParams): Promise<TextReplaceResult> {
      return invokeDomain<TextReplaceResult>(
        "file",
        "TextReplace",
        [JSON.stringify(params)],
        300_000,
      );
    },

    /** 启动批量替换（异步，进度/完成经消息通道回推），返回任务 ID */
    async textReplaceStart(
      params: TextReplaceParams,
    ): Promise<{ taskId: string }> {
      return invokeDomain<{ taskId: string }>("file", "TextReplaceStart", [
        JSON.stringify(params),
      ]);
    },

    /** 取消进行中的批量替换任务 */
    async textReplaceCancel(taskId: string): Promise<{ canceled: boolean }> {
      return invokeDomain<{ canceled: boolean }>("file", "TextReplaceCancel", [
        taskId,
      ]);
    },

    /** 解码证书字符串（Base64/PEM/PFX），返回详情 */
    async decodeCertificate(
      data: string,
      password: string,
    ): Promise<CertificateResult> {
      return invokeDomain<CertificateResult>("file", "DecodeCertificate", [
        data,
        password,
      ]);
    },

    /** 读取证书文件并解码 */
    async parseCertificateFile(path: string): Promise<CertificateResult> {
      return invokeDomain<CertificateResult>("file", "ParseCertificateFile", [
        path,
      ]);
    },
  },

  /** 进程级 / 系统级能力（Vue 无法自行完成） */
  native: {
    /** 用系统默认浏览器打开外部链接（仅限 http/https） */
    async openExternal(url: string): Promise<OpenExternalResult> {
      return invokeDomain<OpenExternalResult>("native", "OpenExternal", [url]);
    },

    /** 用系统默认程序打开本地文件或目录 */
    async openPath(path: string): Promise<{ path: string }> {
      return invokeDomain<{ path: string }>("native", "OpenPath", [path]);
    },

    /** 手动检查更新（设置页「检查更新」按钮）：现查 Gitee 最新 Release，不走过期缓存 */
    async updateCheckNow(): Promise<UpdateCheckResult> {
      return invokeDomain<UpdateCheckResult>("native", "UpdateCheckNow", []);
    },

    /**
     * 在资源管理器中定位指定路径。
     *
     * 🔴 文件 → 打开所在目录并选中它；目录 → 直接打开该目录。
     *    宿主侧不做「用默认程序打开」，所以传 exe 路径**不会启动那个程序**。
     */
    async revealInExplorer(
      path: string
    ): Promise<{ revealed: boolean; isDirectory: boolean }> {
      return invokeDomain<{ revealed: boolean; isDirectory: boolean }>(
        "native",
        "RevealInExplorer",
        [path]
      );
    },

    /** 执行 ping 测试（输出经消息通道回推），返回 taskId */
    async ping(
      host: string,
      packetSize: number,
      timeout: number,
      tryTimes: number,
    ): Promise<{ taskId: string }> {
      return invokeDomain<{ taskId: string }>("native", "Ping", [
        host,
        String(packetSize),
        String(timeout),
        String(tryTimes),
      ]);
    },

    /**
     * 立即中断一次正在跑的 ping（宿主杀掉 ping.exe，不必等它自己超时退出）。
     *
     * 幂等：任务已结束 / taskId 不存在时返回 `cancelled: false` 而不是报错 ——
     * 关闭页面时静默调用它，弹错只会制造噪音。
     */
    async pingCancel(taskId: string): Promise<{ cancelled: boolean }> {
      return invokeDomain<{ cancelled: boolean }>("native", "PingCancel", [taskId]);
    },

    /**
     * 启动一段 TCP 端口的后台扫描，**立即返回** taskId 与端口总数。
     *
     * 🔴 不再同步等结果：早期写法是"一次调用跑完整轮"，桥层有 10s 超时保护，
     * 扫 1 万个端口时必然抛「宿主调用超时：native.PortScanStart（10000ms）」。
     * 现在扫描在宿主后台跑，前端用 {@link portScanStatus} 轮询进度与命中。
     */
    async portScanStart(
      host: string,
      startPort: number,
      endPort: number,
      timeoutMs: number,
      concurrency: number,
      readBanner: boolean,
    ): Promise<{ taskId: string; totalPorts: number }> {
      return invokeDomain<{ taskId: string; totalPorts: number }>(
        "native",
        "PortScanStart",
        [
          host,
          String(startPort),
          String(endPort),
          String(timeoutMs),
          String(concurrency),
          readBanner ? "true" : "false",
        ],
      );
    },

    /**
     * 查询端口扫描进度。轮询间隔建议 400–600ms。
     *
     * `phase` 取 `running` / `done` / `canceled` / `failed` / `none`（没有任务）。
     * `openPorts` 是**截至当前的增量全量**（已发现的所有开放端口），直接渲染即可。
     */
    async portScanStatus(taskId: string): Promise<PortScanProgress> {
      return invokeDomain<PortScanProgress>("native", "PortScanStatus", [
        taskId,
      ]);
    },

    /** 取消当前端口扫描（没有任务时静默成功） */
    async portScanStop(): Promise<{ stopped: boolean }> {
      return invokeDomain<{ stopped: boolean }>("native", "PortScanStop", []);
    },

    /** 以 Shell 方式启动外部程序（系统工具快捷启动） */
    async shellRun(
      filename: string,
      args = "",
      workingDirectory = "",
    ): Promise<{ launched: boolean }> {
      return invokeDomain<{ launched: boolean }>("native", "ShellRun", [
        filename,
        args,
        workingDirectory,
      ]);
    },

    /** 列出启动项 */
    async listStartupItems(): Promise<StartupItem[]> {
      return invokeDomain<StartupItem[]>("native", "ListStartupItems");
    },

    /** 添加启动项 */
    async addStartupItem(
      name: string,
      command: string,
      allUsers: boolean,
    ): Promise<{ added: boolean }> {
      return invokeDomain<{ added: boolean }>("native", "AddStartupItem", [
        name,
        command,
        String(allUsers),
      ]);
    },

    /** 删除启动项 */
    async deleteStartupItem(
      name: string,
      allUsers: boolean,
    ): Promise<{ deleted: boolean }> {
      return invokeDomain<{ deleted: boolean }>("native", "DeleteStartupItem", [
        name,
        String(allUsers),
      ]);
    },

    /** 启用/禁用启动项 */
    async setStartupEnabled(
      name: string,
      allUsers: boolean,
      enabled: boolean,
    ): Promise<{ updated: boolean }> {
      return invokeDomain<{ updated: boolean }>("native", "SetStartupEnabled", [
        name,
        String(allUsers),
        String(enabled),
      ]);
    },

    /**
     * 修改启动项（删旧值 + 写新值 + 沿用原启用状态）。
     * 旧值可能位于 Policies\Explorer\Run 或 WOW6432Node 下，故须传出原注册表路径。
     */
    async modifyStartupItem(input: {
      oldName: string;
      oldAllUsers: boolean;
      oldRegistryPath: string;
      enabled: boolean;
      newName: string;
      newPath: string;
      newArguments: string;
      newAllUsers: boolean;
    }): Promise<{ modified: boolean }> {
      return invokeDomain<{ modified: boolean }>(
        "native",
        "ModifyStartupItem",
        [
          input.oldName,
          String(input.oldAllUsers),
          input.oldRegistryPath,
          String(input.enabled),
          input.newName,
          input.newPath,
          input.newArguments,
          String(input.newAllUsers),
        ],
      );
    },

    /**
     * 打开注册表并定位到指定键（写 regedit 的 LastKey 后启动 regedit）。
     * @param address 完整地址，如 `HKEY_CURRENT_USER\Software\...\Run`；也接受 HKCU/HKLM 缩写。
     */
    async openRegistryLocation(address: string): Promise<{ opened: boolean }> {
      return invokeDomain<{ opened: boolean }>(
        "native",
        "OpenRegistryLocation",
        [address],
      );
    },

    /** 打开文件的系统「属性」对话框（Shell.Application 的 Properties 动词，失败降级 explorer /select） */
    async showFileProperties(
      path: string,
    ): Promise<{ opened: boolean; fallback?: boolean }> {
      return invokeDomain<{ opened: boolean; fallback?: boolean }>(
        "native",
        "ShowFileProperties",
        [path],
      );
    },

    /** 读取文件的详细信息（版本/厂商/时间戳等） */
    async getFileDetails(path: string): Promise<FileDetails> {
      return invokeDomain<FileDetails>("native", "GetFileDetails", [path]);
    },

    /** 异步扫描注册表（结果经消息通道回推），返回 taskId */
    async scanRegistryStart(
      keyword: string,
      roots: string[],
    ): Promise<{ taskId: string }> {
      return invokeDomain<{ taskId: string }>("native", "ScanRegistryStart", [
        keyword,
        JSON.stringify(roots),
      ]);
    },

    /**
     * 取消正在进行的注册表扫描（宿主真正中断遍历，CPU 不再继续烧）。
     *
     * 幂等：没有任务在跑时返回 `cancelled: false`。取消后宿主仍会回推一次
     * `registryscan.done`（`cancelled: true` + 已扫到的部分结果）。
     */
    async scanRegistryCancel(): Promise<{ cancelled: boolean }> {
      return invokeDomain<{ cancelled: boolean }>("native", "ScanRegistryCancel", []);
    },

    /** 删除注册表值 */
    async deleteRegistryValue(
      address: string,
      valueName: string,
    ): Promise<{ deleted: boolean }> {
      return invokeDomain<{ deleted: boolean }>(
        "native",
        "DeleteRegistryValue",
        [address, valueName],
      );
    },

    /** 列出系统进程 */
    async listProcesses(): Promise<ProcessInfo[]> {
      return invokeDomain<ProcessInfo[]>("native", "ListProcesses");
    },

    /** 结束进程 */
    async killProcess(pid: number): Promise<{ killed: boolean }> {
      return invokeDomain<{ killed: boolean }>("native", "KillProcess", [
        String(pid),
      ]);
    },

    /** 用 cmdkey 保存凭据 + mstsc 连接远程桌面（旧签名兼容） */
    async connectRdp(
      host: string,
      username: string,
      password: string,
    ): Promise<{ connected: boolean }> {
      return invokeDomain<{ connected: boolean }>("native", "ConnectRdp", [
        host,
        username,
        password,
      ]);
    },

    /** 通过凭据管理器保存凭据并连接远程桌面 */
    async connectRdpEx(
      payload: RdpConnectPayload,
    ): Promise<{ connected: boolean; targets: string[] }> {
      return invokeDomain<{ connected: boolean; targets: string[] }>(
        "native",
        "ConnectRdpEx",
        [JSON.stringify(payload)],
      );
    },

    /** 测试远程桌面端口可达性（3 秒超时） */
    async testRdpPort(
      host: string,
      port: number,
    ): Promise<RdpTestResult> {
      return invokeDomain<RdpTestResult>("native", "TestRdpPort", [
        host,
        String(port),
      ]);
    },

    /** 列出已保存的 RDP 凭据（不含密码） */
    async listRdpCredentials(): Promise<{ items: RdpCredentialItem[] }> {
      return invokeDomain<{ items: RdpCredentialItem[] }>(
        "native",
        "ListRdpCredentials",
      );
    },

    /** 清除一条 RDP 凭据 */
    async deleteRdpCredential(
      target: string,
    ): Promise<{ removed: boolean }> {
      return invokeDomain<{ removed: boolean }>("native", "DeleteRdpCredential", [
        target,
      ]);
    },

    /** 删除分组并把其下连接归零（宿主侧事务性级联） */
    async deleteRdpGroup(
      id: number,
    ): Promise<{ removed: number; ungrouped: number }> {
      return invokeDomain<{ removed: number; ungrouped: number }>(
        "native",
        "RdpDeleteGroupCascade",
        [String(id)],
      );
    },

    /** 列出已安装软件 */
    async listInstalledApps(): Promise<InstalledApp[]> {
      return invokeDomain<InstalledApp[]>("native", "ListInstalledApps");
    },

    /** 启动卸载程序 */
    async uninstallApp(
      uninstallString: string,
    ): Promise<{ launched: boolean }> {
      return invokeDomain<{ launched: boolean }>("native", "UninstallApp", [
        uninstallString,
      ]);
    },

    /**
     * 批量取文件图标（进程管理 / 软件管理的图标列共用）。
     *
     * 返回项里的 `path` 就是**传进去的原串**（宿主不改写），可直接用来建查表字典。
     * 时长与路径数正相关（首次约每 150 条 200ms 量级），宿主侧有按路径的缓存，
     * 第二次刷新基本是纯查表 —— 所以调用方不必自己做节流。
     */
    async getFileIcons(paths: string[]): Promise<FileIconItem[]> {
      return invokeDomain<FileIconItem[]>("native", "GetFileIcons", [
        JSON.stringify(paths),
      ]);
    },

    /** 列出系统时区 */
    async listTimeZones(): Promise<TimeZoneListResult> {
      return invokeDomain<TimeZoneListResult>("native", "ListTimeZones");
    },

    /** 时间戳 ↔ 日期时间转换 */
    async convertTimestamp(input: {
      timestamp: number;
      timezoneId: string;
      changeField?: string;
      changeValue?: number;
    }): Promise<TimestampConvertResult> {
      return invokeDomain<TimestampConvertResult>(
        "native",
        "ConvertTimestamp",
        [JSON.stringify(input)],
      );
    },

    /** 列出可用驱动器 */
    async listDrives(): Promise<string[]> {
      return invokeDomain<string[]>("native", "ListDrives");
    },

    /** 异步递归搜索文件/目录名（结果经消息通道回推），返回 taskId */
    async searchFilesStart(
      pattern: string,
      paths: string[],
      filterDirs: string[],
      isExact: boolean,
    ): Promise<{ taskId: string }> {
      return invokeDomain<{ taskId: string }>("native", "SearchFilesStart", [
        pattern,
        JSON.stringify(paths),
        JSON.stringify(filterDirs),
        String(isExact),
      ]);
    },

    /** 取消文件搜索 */
    async searchFilesCancel(taskId: string): Promise<{ canceled: boolean }> {
      return invokeDomain<{ canceled: boolean }>(
        "native",
        "SearchFilesCancel",
        [taskId],
      );
    },

    /** 写入系统剪贴板 */
    async copyText(text: string): Promise<CopyTextResult> {
      return invokeDomain<CopyTextResult>("native", "CopyText", [text]);
    },

    /** 读取系统剪贴板文本 */
    /** 系统已安装字体列表（宿主 InstalledFontCollection，与控制面板一致） */
    async listInstalledFonts(): Promise<InstalledFontsResult> {
      return invokeDomain<InstalledFontsResult>("native", "ListInstalledFonts");
    },

    /**
     * 抓取光标附近 N×N 物理像素（放大镜）。返回 PNG Base64 + 每像素十六进制色。
     * 页面轮询调用（~100ms 一帧）；浏览器环境无此能力。
     */
    async readScreenZoom(size: number): Promise<ScreenZoomResult> {
      return invokeDomain<ScreenZoomResult>(
        "native",
        "ReadScreenZoom",
        [String(size)],
        5_000,
      );
    },

    /**
     * 比对两个文件或两个目录（宿主遍历真实文件系统）。
     *
     * `compareContent = false` 时只比大小 —— 目录树动辄上千文件，逐个读字节在
     * GB 级目录上是分钟级 IO；先比大小、需要时再开内容比对是更实用的默认。
     * 扫描有上界，超了结果里的 `summary.truncated` 会是 `true`。
     */
    async dirCompare(options: {
      leftPath: string;
      rightPath: string;
      compareContent: boolean;
      ignoreCase: boolean;
      includeSame: boolean;
      excludeGlobs: string;
      maxEntries: number;
    }): Promise<DirDiffOutcome> {
      return invokeDomain<DirDiffOutcome>(
        "native",
        "DirCompare",
        [
          options.leftPath,
          options.rightPath,
          String(options.compareContent),
          String(options.ignoreCase),
          String(options.includeSame),
          options.excludeGlobs,
          String(options.maxEntries),
        ],
        300_000,
      );
    },

    /**
     * 停止当前目录对比（幂等）。
     *
     * 取消不是错误：宿主返回 `canceled=true` 的部分结果，已比对出的差异保留。
     */
    async dirCompareStop(): Promise<{ cancelled: boolean }> {
      const result = await invokeDomain<{ cancelled: boolean }>(
        "native",
        "DirCompareStop",
      );
      return { cancelled: result.cancelled ?? false };
    },

    /**
     * 扫描一个目录的占用（**只回一层**：该目录的直接子项，按大小降序）。
     *
     * `path` 传空串则返回驱动器清单（虚拟根「此电脑」）。
     * 页面靠反复调用下钻 —— 整棵树序列化进渲染进程会卡死。
     */
    async diskUsageScan(
      path: string,
      maxChildren = 200,
    ): Promise<DiskUsageOutcome> {
      return invokeDomain<DiskUsageOutcome>(
        "native",
        "DiskUsageScan",
        [path, String(maxChildren)],
        300_000,
      );
    },

    /**
     * 停止当前正在进行的磁盘扫描。
     *
     * 宿主侧用 `CancellationTokenSource` 打断跑在 `Task.Run` 里的递归遍历 ——
     * 大目录（几十万文件）要几十秒，没有这个接口用户只能干等。
     *
     * 没有正在进行的扫描时宿主也返回成功（`cancelled: false`），
     * 所以前端可以放心地点，不需要先查询状态。
     */
    async diskUsageCancel(): Promise<boolean> {
      const result = await invokeDomain<{ cancelled: boolean }>(
        "native",
        "DiskUsageCancel",
      );
      return result.cancelled ?? false;
    },

    /** 列举驱动器容量（不递归，很快；顶部条形图用） */
    async diskUsageDrives(): Promise<DiskUsageDrive[]> {
      const result = await invokeDomain<{ drives: DiskUsageDrive[] }>(
        "native",
        "DiskUsageDrives",
      );
      return result.drives ?? [];
    },

    /**
     * 扫描目录里的重复文件（按大小分组 → 首尾 64KB → 全量 SHA-256 三层过滤）。
     *
     * 同步等结果：10 万文件在 SSD 上通常 3–10 秒，宿主内部有条目上限 50 万，
     * 所以给 5 分钟超时兜底，正常不会碰到。
     */
    async duplicateScan(params: {
      path: string;
      minSize?: number;
      includeEmpty?: boolean;
      skipSystemDirs?: boolean;
      maxGroups?: number;
    }): Promise<DuplicateOutcome> {
      return invokeDomain<DuplicateOutcome>(
        "native",
        "DuplicateScan",
        [
          params.path,
          String(params.minSize ?? 1024),
          params.includeEmpty ? "1" : "0",
          params.skipSystemDirs === false ? "0" : "1",
          String(params.maxGroups ?? 500),
        ],
        300_000,
      );
    },

    /** 停止当前重复文件扫描（幂等；已扫到的分组保留为部分结果） */
    async duplicateScanStop(): Promise<{ cancelled: boolean }> {
      const result = await invokeDomain<{ cancelled: boolean }>(
        "native",
        "DuplicateScanStop",
      );
      return { cancelled: result.cancelled ?? false };
    },

    /** 把一批文件移入**回收站**（不是硬删除；SHFileOperation + FOF_ALLOWUNDO） */
    async duplicateRecycle(paths: string[]): Promise<DuplicateRecycleResult> {
      return invokeDomain<DuplicateRecycleResult>(
        "native",
        "DuplicateRecycle",
        [JSON.stringify(paths)],
        120_000,
      );
    },

    /** 收集进程 / 用户 / 系统三层环境变量，并做 PATH 体检（只读） */
    async envCollect(): Promise<EnvOutcome> {
      return invokeDomain<EnvOutcome>("native", "EnvCollect", [], 120_000);
    },

    /** 写入一个用户/系统层环境变量（value 空串 = 删除）；进程层不接受写入 */
    async envSetValue(
      scope: "user" | "machine",
      name: string,
      value: string,
    ): Promise<EnvWriteResult> {
      return invokeDomain<EnvWriteResult>("native", "EnvSetValue", [
        scope,
        name,
        value,
      ]);
    },

    /** 删除一个用户/系统层环境变量 */
    async envDeleteValue(
      scope: "user" | "machine",
      name: string,
    ): Promise<EnvWriteResult> {
      return invokeDomain<EnvWriteResult>("native", "EnvDeleteValue", [
        scope,
        name,
      ]);
    },

    /** 一键清理用户层 PATH（删掉不存在/空/重复条目），返回删除明细 */
    async envCleanPath(): Promise<EnvWriteResult> {
      return invokeDomain<EnvWriteResult>("native", "EnvCleanPath", []);
    },

    /** 读取用户层 PATH 原始值（未展开 %VAR%），供单条目删除 */
    async envGetUserPath(): Promise<string> {
      return invokeDomain<string>("native", "EnvGetUserPath", []);
    },

    /** 整体写回用户层 PATH（REG_EXPAND_SZ，保留 %VAR% 引用） */
    async envSetUserPath(raw: string): Promise<EnvWriteResult> {
      return invokeDomain<EnvWriteResult>("native", "EnvSetUserPath", [raw]);
    },

    /** 读取剪贴板文本。 */
    async readClipboardText(): Promise<ClipboardTextResult> {
      return invokeDomain<ClipboardTextResult>("native", "ReadClipboardText");
    },

    /** 读取系统剪贴板图片（Base64 PNG） */
    async readClipboardImage(): Promise<ClipboardImageResult> {
      return invokeDomain<ClipboardImageResult>("native", "ReadClipboardImage");
    },

    /** 发送 Wake-on-LAN 魔术包（UDP 广播，各网卡广播地址连发 3 包；10s 超时） */
    async wakeOnLan(mac: string, port = "9"): Promise<WakeOnLanResult> {
      return invokeDomain<WakeOnLanResult>(
        "native",
        "WakeOnLan",
        [mac, port],
        10_000,
      );
    },

    /** 读取 hosts 原文 + 是否管理员 / 可写 */
    async hostsRead(): Promise<HostsReadResult> {
      return invokeDomain<HostsReadResult>("native", "HostsRead");
    },

    /** 保存 hosts（无权限自动走 UAC copy），可选保存后 flushdns */
    async hostsWrite(
      content: string,
      flushDns = true,
    ): Promise<HostsWriteResult> {
      return invokeDomain<HostsWriteResult>(
        "native",
        "HostsWrite",
        [content, String(flushDns)],
        60_000,
      );
    },

    /** 列出 hosts 方案（data 域 `HostsProfile_Info` 表，按保存时间倒序） */
    async hostsListProfiles(): Promise<HostsProfileListResult> {
      return invokeDomain<HostsProfileListResult>(
        "native",
        "HostsListProfiles",
        [],
        20_000,
      );
    },

    /** 读取方案原文（预览用） */
    async hostsReadProfile(id: number): Promise<HostsProfileContentResult> {
      return invokeDomain<HostsProfileContentResult>(
        "native",
        "HostsReadProfile",
        [String(id)],
        20_000,
      );
    },

    /** 把当前 hosts 存成方案（同名覆盖，保留原主键） */
    async hostsSaveProfile(
      name: string,
      description = "",
    ): Promise<HostsSaveProfileResult> {
      return invokeDomain<HostsSaveProfileResult>(
        "native",
        "HostsSaveProfile",
        [name, description],
        30_000,
      );
    },

    /** 应用方案：写回 hosts（无权限自动走 UAC copy），可选 flushdns */
    async hostsApplyProfile(
      id: number,
      flushDns = true,
    ): Promise<HostsApplyProfileResult> {
      return invokeDomain<HostsApplyProfileResult>(
        "native",
        "HostsApplyProfile",
        [String(id), String(flushDns)],
        60_000,
      );
    },

    /** 删除方案（只删表里这一行） */
    async hostsDeleteProfile(
      id: number,
    ): Promise<{ removed: boolean; id: number; name: string }> {
      return invokeDomain<{ removed: boolean; id: number; name: string }>(
        "native",
        "HostsDeleteProfile",
        [String(id)],
        20_000,
      );
    },

    /** 批量重命名干跑预览（§2.1）：逐条 `原名 → 新名` 判定，不落盘 */
    async batchRenamePreview(options: BatchRenameOptions): Promise<BatchRenameOutcome> {
      return invokeDomain<BatchRenameOutcome>(
        "native",
        "BatchRenamePreview",
        [JSON.stringify(options)],
        30_000,
      );
    },

    /** 批量重命名执行（两阶段改名 + 写撤销清单） */
    async batchRenameExecute(options: BatchRenameOptions): Promise<BatchRenameOutcome> {
      return invokeDomain<BatchRenameOutcome>(
        "native",
        "BatchRenameExecute",
        [JSON.stringify(options)],
        60_000,
      );
    },

    /** 撤销上一次批量改名（按撤销清单逆序恢复） */
    async batchRenameUndo(undoFile: string): Promise<BatchRenameUndoResult> {
      return invokeDomain<BatchRenameUndoResult>(
        "native",
        "BatchRenameUndo",
        [JSON.stringify({ undoFile })],
        60_000,
      );
    },

    /**
     * 探测事件日志可读性（§2.2）。Security 非管理员时 `ok:false` + 原因码。
     *
     * @param logs 日志名数组；空 = Application/System/Security 三个
     */
    async eventLogProbe(
      logs: string[],
    ): Promise<{ logs: Array<{ logName: string; ok: boolean; reason: string }> }> {
      return invokeDomain("native", "EventLogProbe", [JSON.stringify(logs)], 15_000);
    },

    /**
     * 事件日志过滤 + 分页查询（时间倒序）。
     *
     * @param query 查询参数（logName/levels/source/keywords/since/page/pageSize）
     */
    async eventLogQuery(query: {
      logName: string;
      levels: string[];
      source: string;
      keywords: string;
      since: string;
      page: number;
      pageSize: number;
    }): Promise<EventLogQueryResult> {
      return invokeDomain<EventLogQueryResult>(
        "native",
        "EventLogQuery",
        [JSON.stringify(query)],
        60_000,
      );
    },

    /** 十六进制查看：探测文件大小（§2.10） */
    async hexFileOpen(path: string): Promise<HexFileInfoDto> {
      return invokeDomain<HexFileInfoDto>("native", "HexFileOpen", [path], 15_000);
    },

    /** 十六进制查看：按偏移读一段字节（Base64，单次 ≤ 1MB） */
    async hexFileRead(path: string, offset: number, length: number): Promise<HexChunkDto> {
      return invokeDomain<HexChunkDto>(
        "native",
        "HexFileRead",
        [path, String(offset), String(length)],
        30_000,
      );
    },

    /** 十六进制查看：搜索字节序列（`??` 通配，单次 ≤ 500 命中） */
    async hexFileSearch(path: string, patternHex: string, fromOffset: number): Promise<HexSearchResultDto> {
      return invokeDomain<HexSearchResultDto>(
        "native",
        "HexFileSearch",
        [path, patternHex, String(fromOffset)],
        60_000,
      );
    },

    /**
     * 扫描本机证书存储（清单 ⑧.71）。
     *
     * @param scopes 范围白名单项，形如 `CurrentUser/My`、`LocalMachine/Root`
     */
    async certificateScanStores(
      scopes: string[],
    ): Promise<CertificateScanResult> {
      return invokeDomain<CertificateScanResult>(
        "native",
        "CertificateScanStores",
        [JSON.stringify(scopes)],
        30_000,
      );
    },

    /**
     * 批量对域名做 TLS 握手取站点证书（清单 ⑧.71）。
     *
     * 元素可写 `example.com` 或 `example.com:8443`（逐条覆盖端口）。
     */
    async certificateProbeHosts(
      hosts: string[],
      port = 443,
    ): Promise<CertificateProbeResult> {
      return invokeDomain<CertificateProbeResult>(
        "native",
        "CertificateProbeHosts",
        [JSON.stringify(hosts), String(port)],
        60_000,
      );
    },

    /**
     * 列出可作签发者的根 CA（个人存储中 CA=true 且带私钥的证书）。
     *
     * @param withTrustState 是否同时探测「是否已装进受信任的根」（多开一次存储，稍慢）
     */
    async devCertListAuthorities(withTrustState = true): Promise<DevCertListResult> {
      return invokeDomain<DevCertListResult>(
        "native",
        "DevCertListAuthorities",
        [String(withTrustState)],
        30_000,
      );
    },

    /**
     * 创建自签根 CA。
     *
     * @param options.commonName CA 显示名（写入 CN）
     * @param options.years 有效期年数（1~20）
     * @param options.keyBits RSA 位数（2048 / 3072 / 4096）
     * @param options.installTrust 是否立即装进受信任的根（会弹系统确认框）
     */
    async devCertCreateRoot(options: {
      commonName: string;
      years: number;
      keyBits: number;
      installTrust: boolean;
    }): Promise<DevCertInfoDto> {
      return invokeDomain<DevCertInfoDto>(
        "native",
        "DevCertCreateRoot",
        [JSON.stringify(options)],
        180_000,
      );
    },

    /**
     * 用指定 CA 签发服务器证书。
     *
     * @param options.caThumbprint 签发者指纹（必须带私钥）
     * @param options.commonName 证书 CN
     * @param options.san 主题备用名称（域名或 IP，至少一条）
     * @param options.years 有效期年数（会被钳制到 CA 到期时间之内）
     * @param options.keyBits RSA 位数
     */
    async devCertIssue(options: {
      caThumbprint: string;
      commonName: string;
      san: string[];
      years: number;
      keyBits: number;
    }): Promise<DevCertInfoDto> {
      return invokeDomain<DevCertInfoDto>(
        "native",
        "DevCertIssue",
        [JSON.stringify(options)],
        180_000,
      );
    },

    /**
     * 列出由指定 CA 签发的证书（传空串则列出个人存储里的全部服务器证书）。
     *
     * @param caThumbprint CA 指纹
     */
    async devCertListIssued(caThumbprint: string): Promise<DevCertListResult> {
      return invokeDomain<DevCertListResult>(
        "native",
        "DevCertListIssued",
        [caThumbprint],
        30_000,
      );
    },

    /**
     * 导出证书字节（Base64，落盘由前端用 file.pickSave + writeBase64 完成）。
     *
     * @param options.thumbprint 目标指纹
     * @param options.format 导出格式
     * @param options.password PFX 密码（其余格式忽略）
     */
    async devCertExport(options: {
      thumbprint: string;
      format: DevCertExportFormat;
      password: string;
    }): Promise<{ base64: string }> {
      return invokeDomain<{ base64: string }>(
        "native",
        "DevCertExport",
        [JSON.stringify(options)],
        60_000,
      );
    },

    /**
     * 删除证书（可选连同根存储里的信任副本一起删）。
     *
     * @param options.thumbprint 目标指纹
     * @param options.removeTrust 是否同时移除根的信任副本
     */
    async devCertDelete(options: {
      thumbprint: string;
      removeTrust: boolean;
    }): Promise<{ removed: number }> {
      return invokeDomain<{ removed: number }>(
        "native",
        "DevCertDelete",
        [JSON.stringify(options)],
        30_000,
      );
    },

    /**
     * 把一张 CA 装进当前用户的受信任根（已存在则跳过）。
     *
     * @param thumbprint CA 指纹
     */
    async devCertTrust(thumbprint: string): Promise<{ trusted: boolean }> {
      return invokeDomain<{ trusted: boolean }>(
        "native",
        "DevCertTrust",
        [thumbprint],
        180_000,
      );
    },

    /** Bundle 体积分析：扫描目录全部文件（#26） */
    async bundleStatsScan(folder: string): Promise<BundleScanResultDto> {
      return invokeDomain<BundleScanResultDto>(
        "native",
        "BundleStatsScan",
        [JSON.stringify({ folder })],
        120_000,
      );
    },

    /** 停止当前 Bundle 体积扫描（幂等；已收集的清单保留为部分结果） */
    async bundleStatsStop(): Promise<{ cancelled: boolean }> {
      const result = await invokeDomain<{ cancelled: boolean }>(
        "native",
        "BundleStatsStop",
      );
      return { cancelled: result.cancelled ?? false };
    },

    /** 依赖许可证扫描：自动识别 node_modules / packages.lock.json（#32） */
    async licenseListScan(folder: string): Promise<LicenseScanResultDto> {
      return invokeDomain<LicenseScanResultDto>(
        "native",
        "LicenseListScan",
        [JSON.stringify({ folder })],
        120_000,
      );
    },

    /** 签名验签：生成 RSA / ECDSA 密钥对（PEM + JWK）（#36） */
    async signatureGenerateKeyPair(options: {
      algo: "rsa" | "ec";
      rsaKeySize?: number;
      ecCurve?: string;
    }): Promise<SignatureKeyPairDto> {
      return invokeDomain<SignatureKeyPairDto>(
        "native",
        "SignatureGenerateKeyPair",
        [JSON.stringify(options)],
        30_000,
      );
    },

    /** 签名验签：对数据签名（#36） */
    async signatureSign(request: {
      privateKey: string;
      dataBase64: string;
      padding?: "pss" | "pkcs1";
    }): Promise<SignatureSignResultDto> {
      return invokeDomain<SignatureSignResultDto>(
        "native",
        "SignatureSign",
        [JSON.stringify(request)],
        30_000,
      );
    },

    /** 签名验签：验签（RSA 自动试 PSS/PKCS1；ECDSA 自动试 DER/裸 r||s）（#36） */
    async signatureVerify(request: {
      publicKey: string;
      dataBase64: string;
      signatureBase64: string;
    }): Promise<SignatureVerifyResultDto> {
      return invokeDomain<SignatureVerifyResultDto>(
        "native",
        "SignatureVerify",
        [JSON.stringify(request)],
        30_000,
      );
    },

    /** JWT 签发：用私钥对 `header.payload` 签名（RS / PS / ES）（#40） */
    async jwtSign(request: {
      signingInput: string;
      algorithm: string;
      privateKey: string;
    }): Promise<JwtSignResultDto> {
      return invokeDomain<JwtSignResultDto>(
        "native",
        "JwtSign",
        [JSON.stringify(request)],
        30_000,
      );
    },

    /** Redis：建立连接（#44） */
    async redisConnect(request: {
      host: string;
      port: number;
      password?: string;
      user?: string;
      database: number;
      ssl: boolean;
    }): Promise<RedisConnectResultDto> {
      return invokeDomain<RedisConnectResultDto>(
        "native",
        "RedisConnect",
        [JSON.stringify(request)],
        30_000,
      );
    },

    /** Redis：SCAN 一页键（#44） */
    async redisScan(request: {
      connectionId: string;
      pattern: string;
      cursor: number;
      count: number;
    }): Promise<RedisScanResultDto> {
      return invokeDomain<RedisScanResultDto>(
        "native",
        "RedisScan",
        [JSON.stringify(request)],
        30_000,
      );
    },

    /** Redis：读键详情（#44） */
    async redisGet(connectionId: string, key: string): Promise<RedisKeyDetailDto> {
      return invokeDomain<RedisKeyDetailDto>(
        "native",
        "RedisGet",
        [JSON.stringify({ connectionId, key })],
        30_000,
      );
    },

    /** Redis：写字符串键（#44） */
    async redisSet(request: {
      connectionId: string;
      key: string;
      value: string;
      ttlSeconds: number;
    }): Promise<RedisSetResultDto> {
      return invokeDomain<RedisSetResultDto>(
        "native",
        "RedisSet",
        [JSON.stringify(request)],
        30_000,
      );
    },

    /** Redis：删除键（#44） */
    async redisDelete(connectionId: string, keys: string[]): Promise<RedisDeleteResultDto> {
      return invokeDomain<RedisDeleteResultDto>(
        "native",
        "RedisDelete",
        [JSON.stringify({ connectionId, keys })],
        30_000,
      );
    },

    /** Redis：设置 / 移除过期时间（#44） */
    async redisTtl(request: {
      connectionId: string;
      key: string;
      seconds: number;
    }): Promise<RedisTtlResultDto> {
      return invokeDomain<RedisTtlResultDto>(
        "native",
        "RedisTtl",
        [JSON.stringify(request)],
        30_000,
      );
    },

    /** Redis：命令台（#44） */
    async redisCommand(connectionId: string, command: string): Promise<RedisCommandResultDto> {
      return invokeDomain<RedisCommandResultDto>(
        "native",
        "RedisCommand",
        [JSON.stringify({ connectionId, command })],
        60_000,
      );
    },

    /** Redis：断开连接（#44） */
    async redisDisconnect(connectionId: string): Promise<{ closed: boolean; activeCount: number }> {
      return invokeDomain<{ closed: boolean; activeCount: number }>(
        "native",
        "RedisDisconnect",
        [connectionId],
        15_000,
      );
    },

    /** GIF 拆帧：读基本信息（#43） */
    async gifFramesInspect(path: string): Promise<GifInfoDto> {
      return invokeDomain<GifInfoDto>("native", "GifFramesInspect", [path], 30_000);
    },

    /** GIF 拆帧：导出指定帧区间为 PNG（#43） */
    async gifFramesSplit(request: {
      inputPath: string;
      outputDirectory: string;
      fromFrame: number;
      toFrame: number;
    }): Promise<GifSplitResultDto> {
      return invokeDomain<GifSplitResultDto>(
        "native",
        "GifFramesSplit",
        [JSON.stringify(request)],
        300_000,
      );
    },

    /** GIF 合成：多张图 → GIF（#43） */
    async gifFramesCompose(request: {
      inputPaths: string[];
      outputPath: string;
      delayMs: number;
      loopCount: number;
      maxWidth: number;
      quality: string;
    }): Promise<GifComposeResultDto> {
      return invokeDomain<GifComposeResultDto>(
        "native",
        "GifFramesCompose",
        [JSON.stringify(request)],
        600_000,
      );
    },

    /** 文件时间戳批量修改：预览（`dryRun=true`）或写入（#46） */
    async fileTimeApply(request: {
      paths: string[];
      recursive: boolean;
      pattern: string;
      dryRun: boolean;
      targets: string[];
      createdUtc: string | null;
      modifiedUtc: string | null;
      accessedUtc: string | null;
      offsetSeconds: number | null;
    }): Promise<FileTimeResultDto> {
      return invokeDomain<FileTimeResultDto>(
        "native",
        "FileTimeApply",
        [JSON.stringify(request)],
        600_000,
      );
    },

    /** Git 仓库体检（只读解析 .git）（#50） */
    async gitHealthInspect(path: string, topCount = 20): Promise<GitHealthResultDto> {
      return invokeDomain<GitHealthResultDto>(
        "native",
        "GitHealthInspect",
        [path, String(topCount)],
        300_000,
      );
    },

    /** 句柄概览：总数 / 进程分布 / 权限（#51） */
    async handlesOverview(top = 20): Promise<HandleOverviewDto> {
      return invokeDomain<HandleOverviewDto>(
        "native",
        "HandlesOverview",
        [String(top)],
        120_000,
      );
    },

    /** 某进程打开的文件（按路径归并）（#51） */
    async handlesListProcess(pid: number): Promise<HandleProcessResultDto> {
      return invokeDomain<HandleProcessResultDto>(
        "native",
        "HandlesListProcess",
        [String(pid)],
        120_000,
      );
    },

    /** 全系统搜索「谁打开了这个文件」（#51） */
    async handlesFindByPath(
      path: string,
      timeoutMs = 20_000,
    ): Promise<HandlePathSearchResultDto> {
      return invokeDomain<HandlePathSearchResultDto>(
        "native",
        "HandlesFindByPath",
        [path, String(timeoutMs)],
        300_000,
      );
    },

    /** 窗口探测器：枚举顶层窗口（#49） */
    async windowSpyList(options: {
      includeInvisible: boolean;
      includeNoise: boolean;
    }): Promise<WindowNodeDto[]> {
      const result = await invokeDomain<{ items: WindowNodeDto[] }>(
        "native",
        "WindowSpyList",
        [JSON.stringify(options)],
        60_000,
      );
      return result.items ?? [];
    },

    /** 窗口探测器：单窗口详情（#49） */
    async windowSpyInspect(handle: number): Promise<WindowDetailDto> {
      return invokeDomain<WindowDetailDto>(
        "native",
        "WindowSpyInspect",
        [String(handle)],
        30_000,
      );
    },

    /** 窗口探测器：展开后代控件（#49） */
    async windowSpyChildren(handle: number, maxDepth = 3): Promise<WindowNodeDto[]> {
      const result = await invokeDomain<{ items: WindowNodeDto[] }>(
        "native",
        "WindowSpyChildren",
        [String(handle), String(maxDepth)],
        60_000,
      );
      return result.items ?? [];
    },

    /** 窗口探测器：屏幕坐标处的窗口（#49） */
    async windowSpyFromPoint(x: number, y: number): Promise<WindowNodeDto | null> {
      const result = await invokeDomain<{ item: WindowNodeDto | null }>(
        "native",
        "WindowSpyFromPoint",
        [String(x), String(y)],
        30_000,
      );
      return result.item ?? null;
    },

    /** 窗口探测器：当前鼠标位置下的窗口（#49） */
    async windowSpyFromCursor(): Promise<WindowNodeDto | null> {
      const result = await invokeDomain<{ item: WindowNodeDto | null }>(
        "native",
        "WindowSpyFromCursor",
        [],
        30_000,
      );
      return result.item ?? null;
    },

    /** API 密钥保险箱：列条目（不含明文）（#48） */
    async vaultList(): Promise<SecretVaultSnapshotDto> {
      return invokeDomain<SecretVaultSnapshotDto>("native", "VaultList", [], 30_000);
    },

    /** API 密钥保险箱：取单条明文（仅供编辑回填）（#48） */
    async vaultReveal(id: string): Promise<string> {
      const result = await invokeDomain<{ value: string }>(
        "native",
        "VaultReveal",
        [id],
        30_000,
      );
      return result.value ?? "";
    },

    /** API 密钥保险箱：新增 / 更新（#48） */
    async vaultSave(request: {
      id?: string | null;
      name: string;
      kind: string;
      value: string;
      note: string;
      tags: string;
    }): Promise<SecretVaultItemDto> {
      return invokeDomain<SecretVaultItemDto>(
        "native",
        "VaultSave",
        [JSON.stringify(request)],
        30_000,
      );
    },

    /** API 密钥保险箱：删除（#48） */
    async vaultDelete(ids: string[]): Promise<number> {
      const result = await invokeDomain<{ removed: number }>(
        "native",
        "VaultDelete",
        [JSON.stringify(ids)],
        30_000,
      );
      return result.removed;
    },

    /** API 密钥保险箱：把明文直接复制到剪贴板（明文不进前端）（#48） */
    async vaultCopy(id: string): Promise<void> {
      await invokeDomain<{ length: number }>("native", "VaultCopy", [id], 30_000);
    },

    /** 依赖树审计（#52） */
    async depTreeInspect(path: string, maxDuplicates = 60): Promise<DependencyTreeResultDto> {
      return invokeDomain<DependencyTreeResultDto>(
        "native",
        "DepTreeInspect",
        [path, String(maxDuplicates)],
        120_000,
      );
    },

    /** 依赖树审计：反查包的全部引入链（#52） */
    async depTreeExplain(path: string, packageName: string): Promise<DependencyExplainResultDto> {
      return invokeDomain<DependencyExplainResultDto>(
        "native",
        "DepTreeExplain",
        [path, packageName],
        120_000,
      );
    },

    /** .NET 程序集只读解析（宿主不加载不执行目标代码） */
    async assemblyInspect(path: string, options: { includeInternal?: boolean } = {}): Promise<AsmInspectResultDto> {
      return invokeDomain<AsmInspectResultDto>(
        "native",
        "AssemblyInspect",
        [path, JSON.stringify(options)],
        120_000,
      );
    },

    /** 当前进程是否管理员（决定防火墙 / IIS 页是否放开写操作） */
    async fwIsAdmin(): Promise<{ isAdmin: boolean }> {
      return invokeDomain<{ isAdmin: boolean }>("native", "FwIsAdmin", [], 10_000);
    },

    /** 防火墙总览：三个配置文件状态 + 规则总数（读操作不需要管理员） */
    async fwGetStatus(): Promise<FwStatusDto> {
      return invokeDomain<FwStatusDto>("native", "FwGetStatus", [], 30_000);
    },

    /** 防火墙规则列表（服务端过滤；写操作需要管理员） */
    async fwListRules(filter: {
      keyword?: string;
      direction?: string;
      action?: string;
      protocol?: number;
      enabledOnly?: boolean;
      maxCount?: number;
    }): Promise<FwRulesResultDto> {
      return invokeDomain<FwRulesResultDto>(
        "native",
        "FwListRules",
        [JSON.stringify(filter)],
        60_000,
      );
    },

    /** 启用/停用一条防火墙规则（需要管理员） */
    async fwSetRuleEnabled(key: string, enabled: boolean): Promise<{ touched: number }> {
      return invokeDomain<{ touched: number }>(
        "native",
        "FwSetRuleEnabled",
        [key, String(enabled)],
        60_000,
      );
    },

    /** 删除防火墙规则（按名字移除，同名规则一并删除；需要管理员） */
    async fwDeleteRule(key: string): Promise<{ removed: number }> {
      return invokeDomain<{ removed: number }>(
        "native",
        "FwDeleteRule",
        [key],
        60_000,
      );
    },

    /** 新建端口防火墙规则（需要管理员） */
    async fwCreatePortRule(request: {
      name: string;
      description: string;
      /** `tcp` / `udp` */
      protocol: string;
      localPorts: string;
      /** `in` / `out` */
      direction: string;
      /** `allow` / `block` */
      action: string;
      profiles: number;
    }): Promise<{ key: string }> {
      return invokeDomain<{ key: string }>(
        "native",
        "FwCreatePortRule",
        [JSON.stringify(request)],
        60_000,
      );
    },

    /** IIS 总览：站点 + 应用池（未安装 IIS 时返回 IisNotInstalled 错误） */
    async iisGetOverview(): Promise<IisOverviewDto> {
      return invokeDomain<IisOverviewDto>("native", "IisGetOverview", [], 60_000);
    },

    /** 启动/停止 IIS 站点（需要管理员） */
    async iisSetSiteState(siteName: string, start: boolean): Promise<{ state: string }> {
      return invokeDomain<{ state: string }>(
        "native",
        "IisSetSiteState",
        [siteName, String(start)],
        60_000,
      );
    },

    /** IIS 应用池操作：start / stop / recycle（需要管理员） */
    async iisSetAppPoolState(poolName: string, action: string): Promise<{ state: string }> {
      return invokeDomain<{ state: string }>(
        "native",
        "IisSetAppPoolState",
        [poolName, action],
        60_000,
      );
    },

    /** 敏感信息扫描（#54） */
    async secretScanRun(request: {
      path: string;
      recursive: boolean;
      extensions: string;
      ignoreDirs: string;
      maxFileBytes: number;
      maxFiles: number;
      maxFindings: number;
      entropyDetect: boolean;
      entropyThreshold: number;
    }): Promise<SecretScanResultDto> {
      return invokeDomain<SecretScanResultDto>(
        "native",
        "SecretScanRun",
        [JSON.stringify(request)],
        300_000,
      );
    },

    /** 停止当前敏感信息扫描（幂等；已扫到的命中保留为部分结果） */
    async secretScanStop(): Promise<{ cancelled: boolean }> {
      const result = await invokeDomain<{ cancelled: boolean }>(
        "native",
        "SecretScanStop",
      );
      return { cancelled: result.cancelled ?? false };
    },

    /** 日志时间线对齐（#55） */
    async logTimelineAnalyze(request: {
      files: LogSourceDto[];
      timePattern: string;
      timeFormat: string;
      tracePattern: string;
      maxEntries: number;
      maxLinesPerFile: number;
    }): Promise<LogTimelineResultDto> {
      return invokeDomain<LogTimelineResultDto>(
        "native",
        "LogTimelineAnalyze",
        [JSON.stringify(request)],
        300_000,
      );
    },

    /** .NET / Node 运行时盘点（#42） */
    async runtimesCollect(): Promise<RuntimesCollectResultDto> {
      return invokeDomain<RuntimesCollectResultDto>(
        "native",
        "RuntimesCollect",
        [],
        60_000,
      );
    },

    /** 文件占用解锁：查占用进程（Restart Manager）（#38） */
    async fileLockFind(filePath: string): Promise<FileLockQueryResultDto> {
      return invokeDomain<FileLockQueryResultDto>(
        "native",
        "FileLockFind",
        [JSON.stringify({ filePath })],
        30_000,
      );
    },

    /** 文件占用解锁：结束占用进程（#38） */
    async fileLockKill(filePath: string, pids: number[]): Promise<FileLockKillResultDto> {
      return invokeDomain<FileLockKillResultDto>(
        "native",
        "FileLockKill",
        [JSON.stringify({ filePath, pids })],
        60_000,
      );
    },

    /** Nginx / Caddy：探测本机安装（§2.7） */
    async webServerDetect(): Promise<WebServerDetectDto> {
      return invokeDomain<WebServerDetectDto>("native", "WebServerDetect", [], 20_000);
    },

    /** Nginx / Caddy：真校验配置文本（§2.7） */
    async webServerValidate(
      engine: "nginx" | "caddy",
      configText: string,
    ): Promise<WebServerValidateResultDto> {
      return invokeDomain<WebServerValidateResultDto>(
        "native",
        "WebServerValidate",
        [JSON.stringify({ engine, configText })],
        60_000,
      );
    },

    /** 启动 Mock Server（TcpListener 只绑 127.0.0.1，无 HttpListener 授权问题；port 0 = 随机） */
    async mockServerStart(
      rulesJson: string,
      port = "0",
    ): Promise<{ running: boolean; port: number; ruleCount: number }> {
      return invokeDomain(
        "native",
        "MockServerStart2",
        [rulesJson, port],
        30_000,
      );
    },

    /** 返回模拟数据服务 Stop。 */
    async mockServerStop(): Promise<{ running: boolean; wasRunning: boolean }> {
      return invokeDomain("native", "MockServerStop");
    },

    /** 返回模拟数据服务状态。 */
    async mockServerStatus(): Promise<{
      running: boolean;
      port: number;
      ruleCount: number;
    }> {
      return invokeDomain("native", "MockServerStatus");
    },

    /** 拉取 Mock Server 最近 200 条访问日志（前端轮询） */
    async mockServerLogs(): Promise<{ logs: string[] }> {
      return invokeDomain("native", "MockServerLogs");
    },

    /** 把 Base64 图片写入系统剪贴板 */
    async writeClipboardImage(base64: string): Promise<{ written: boolean }> {
      return invokeDomain<{ written: boolean }>(
        "native",
        "WriteClipboardImage",
        [base64],
      );
    },

    /**
     * 开始屏幕取色（§6.52）。
     *
     * 宿主会装上全局鼠标钩子、把光标换成吸管、并浮出放大镜与取色面板；
     * 过程中的颜色变化经 `colorpicker.color` 回推、左键点选后经 `colorpicker.done` 回推。
     * 失败（装不上钩子）时宿主回 `ok:false`，调用方提示即可。
     */
    async startColorPicker(): Promise<ColorPickerStateResult> {
      return invokeDomain<ColorPickerStateResult>("native", "StartColorPicker");
    },

    /** 取消进行中的取色（离开页面 / 隐藏到托盘）。幂等，无会话时也回 `ok:true` */
    async cancelColorPicker(): Promise<ColorPickerStateResult> {
      return invokeDomain<ColorPickerStateResult>(
        "native",
        "CancelColorPicker",
      );
    },

    /**
     * 回填取色浮窗的文案。
     *
     * 浮窗是宿主原生窗口（必须盖在别的程序之上，所以不能是 Vue 页），
     * 但**文本内容由前端算** —— 格式化与颜色命名是纯逻辑，按搬运判据归前端，
     * 宿主只负责把接到的字符串画出来。
     */
    async updatePickerOverlay(
      hex: string,
      name: string,
    ): Promise<PickerOverlayResult> {
      return invokeDomain<PickerOverlayResult>(
        "native",
        "UpdatePickerOverlay",
        [hex, name],
      );
    },

    /** 查找 keytool.exe 路径 */
    async findKeytoolPath(): Promise<KeytoolPathResult> {
      return invokeDomain<KeytoolPathResult>("native", "FindKeytoolPath");
    },

    /** 用 keytool 生成 Android keystore */
    async generateKeystore(
      input: KeystoreGenerateInput,
    ): Promise<KeystoreGenerateResult> {
      return invokeDomain<KeystoreGenerateResult>(
        "native",
        "GenerateKeystore",
        [JSON.stringify(input)],
      );
    },

    /** 控制宿主窗口 */
    async windowAction(action: WindowAction): Promise<WindowActionResult> {
      return invokeDomain<WindowActionResult>("native", "WindowAction", [
        action,
      ]);
    },

    /**
     * 读取宿主窗口当前状态。
     *
     * 前端标题栏挂载时用它对齐「最大化 / 还原」字形 —— `window.state` 事件只在
     * 状态变化时推送，页面刷新后没有事件可等，必须主动读一次。
     */
    async getWindowState(): Promise<{ isMaximized: boolean }> {
      return invokeDomain<{ isMaximized: boolean }>(
        "native",
        "GetWindowState",
        [],
      );
    },

    /**
     * 以「按住标题栏」的方式拖动窗口。
     *
     * 🔴 宿主侧走系统模态拖窗循环，**Promise 会一直挂到用户松开鼠标**才 resolve；
     * 调用方不要 await 它去做后续逻辑（这里不返回数据，只表示已启动）。
     * 时长由用户决定，故同样关掉默认 10s 超时 —— 否则拖超过 10 秒会收到
     * 一个假的「宿主调用超时」拒绝。
     */
    async startWindowDrag(): Promise<{ dragging: boolean }> {
      return invokeDomain<{ dragging: boolean }>(
        "native",
        "StartWindowDrag",
        [],
        NO_TIMEOUT,
      );
    },

    /**
     * 开始键鼠录制（MouseKeyPage）。
     *
     * 宿主装上 `WH_MOUSE_LL` / `WH_KEYBOARD_LL` 两个全局低层钩子；用户操作的是
     * **别的窗口**（主窗口已隐藏），页面收不到任何消息 —— 所以录制与回放都只能由宿主做。
     * 装不上钩子时回 `ok:false`，调用方提示即可。
     *
     * @param recordKeyboard 是否录键盘。
     * @param recordMouse 是否录鼠标。
     * @param hideWindow 是否把宿主窗口最小化（「隐藏当前窗口」复选框）。
     */
    async startMouseKeyRecord(
      recordKeyboard: boolean,
      recordMouse: boolean,
      hideWindow: boolean,
    ): Promise<MouseKeyRecordResult> {
      return invokeDomain<MouseKeyRecordResult>(
        "native",
        "StartMouseKeyRecord",
        [String(recordKeyboard), String(recordMouse), String(hideWindow)],
      );
    },

    /**
     * 停止录制并取回累积的脚本。
     *
     * @param restoreWindow 是否把窗口从最小化恢复（与开始时的 `hideWindow` 配对）。
     */
    async stopMouseKeyRecord(
      restoreWindow = true,
    ): Promise<MouseKeyStopResult> {
      return invokeDomain<MouseKeyStopResult>("native", "StopMouseKeyRecord", [
        String(restoreWindow),
      ]);
    },

    /**
     * 回放脚本（立即返回；进度与终态经 `mousekey.progress` / `mousekey.done` 回推）。
     *
     * 回放体在宿主**后台线程**上跑 —— 里面的节流是同步等待，放 UI 线程会冻结界面。
     */
    async playMouseKeyScript(
      script: string,
      count: number,
      startSeconds: number,
    ): Promise<MouseKeyPlayResult> {
      return invokeDomain<MouseKeyPlayResult>("native", "PlayMouseKeyScript", [
        script,
        String(count),
        String(startSeconds),
      ]);
    },

    /** 取消正在进行的回放。幂等；取消**不会**回 `mousekey.done`。 */
    async cancelMouseKeyPlayback(): Promise<{ canceled: boolean }> {
      return invokeDomain<{ canceled: boolean }>(
        "native",
        "CancelMouseKeyPlayback",
      );
    },

    /**
     * 取键鼠会话快照（录制中 / 回放中）。
     *
     * 页面切走再回来时组件是**重建**的，而会话是应用级单例 —— 不查一次的话，
     * 界面会显示"空闲"而实际上录制/回放仍在跑。
     */
    async mouseKeyState(): Promise<MouseKeyStateResult> {
      return invokeDomain<MouseKeyStateResult>("native", "MouseKeyState");
    },

    /** 返回鼠标键 Reset。 */
    async mouseKeyReset(): Promise<{ recording: boolean }> {
      return invokeDomain<{ recording: boolean }>("native", "MouseKeyReset");
    },

    /**
     * 重建「开始/停止录制」的全局热键注册（保存快捷键后调用）。
     *
     * 宿主重新读 `Keyboard_Info` 表、注销旧组合、注册新组合，
     * 返回提示词条键 + 参数（文案由前端词条渲染）。
     * 录制时窗口会最小化，只有宿主侧的系统级热键（Win32 `RegisterHotKey`）
     * 才能在窗口隐藏后仍触发停止 —— 这是它与页面内 `keydown` 的本质区别。
     */
    async refreshMouseKeyHotkeys(): Promise<{
      summaryKey: string;
      summaryParams?: Record<string, string> | null;
    }> {
      return invokeDomain<{
        summaryKey: string;
        summaryParams?: Record<string, string> | null;
      }>("native", "RefreshMouseKeyHotkeys");
    },

    /**
     * 读取应用设置（设置页）。
     *
     * 一次往返给齐：配置文件路径与是否存在、**可写段**整树、**敏感段**脱敏快照、数据库状态。
     *
     * 🔴 敏感段只有掩码没有原值 —— `Database:ConnectionString` 与 `AiApiKeys:*` 是明文
     * 口令/密钥，宿主在桥接层就截断了，不可能进渲染进程。
     */
    async getAppSettings(): Promise<AppSettingsResult> {
      return invokeDomain<AppSettingsResult>("native", "GetAppSettings");
    },

    /**
     * 合并保存应用设置。
     *
     * @param patch 形如 `{ App: {...}, AiApiKeys: { GiteeAI: "sk-…" } }`。段值为 `null`
     *              表示删除该段；对象段内部按键合并（写一把 Key 不会抹掉其它 Key）。
     *              非白名单键会被宿主忽略。敏感段允许写，但回读永远只有掩码。
     */
    async saveAppSettings(
      patch: Record<string, unknown>,
    ): Promise<SaveAppSettingsResult> {
      return invokeDomain<SaveAppSettingsResult>("native", "SaveAppSettings", [
        JSON.stringify(patch),
      ]);
    },

    /**
     * 测试 AI 平台连通性（走模型列表接口，与 AI 助手页同一条链路）。
     *
     * @param provider 平台名（DeepSeek / GiteeAI / AliyunAI / Siliconflow）
     * @param apiKey   要测试的 Key；传空串则用已保存的 Key
     */
    async testAiConnect(
      provider: string,
      apiKey: string,
    ): Promise<AiConnectTestResult> {
      return invokeDomain<AiConnectTestResult>("native", "TestAiConnect", [
        provider,
        apiKey,
      ]);
    },

    /** 测试数据库连接。 */
    async testDatabaseConnection(
      provider: string,
      connectionString: string,
    ): Promise<DatabaseTestResult> {
      return invokeDomain<DatabaseTestResult>(
        "native",
        "TestDatabaseConnection",
        [provider, connectionString],
      );
    },

    /**
     * 测试云音乐 API 接口地址（用一次真实搜索验证"可达 + 协议对得上"）。
     *
     * @param baseUrl 设置页里**尚未保存**的地址；传空串则测已保存的配置。
     *                只写 `127.0.0.1:3000` 也可以 —— 宿主会补 `http://`。
     */
    async musicCloudTest(baseUrl: string): Promise<{
      ok: boolean;
      latencyMs: number;
      songCount: number;
      /** 失败原因的**词条键**（宿主不再回界面文案）。 */
      messageKey?: string | null;
      /** 词条占位符参数。 */
      messageParams?: Record<string, string> | null;
    }> {
      return invokeDomain<{
        ok: boolean;
        latencyMs: number;
        songCount: number;
        messageKey?: string | null;
        messageParams?: Record<string, string> | null;
      }>("native", "MusicCloudTest", [JSON.stringify({ baseUrl })], 30_000);
    },

    /** 获取 About 信息。 */
    async getAboutInfo(): Promise<AboutInfo> {
      return invokeDomain<AboutInfo>("native", "GetAboutInfo");
    },

    /** 检查工具路径。 */
    async checkToolPath(
      kind: string,
      path: string,
    ): Promise<ToolPathCheckResult> {
      return invokeDomain<ToolPathCheckResult>("native", "CheckToolPath", [
        kind,
        path,
      ]);
    },

    /** 列出 AI 提供方。 */
    async listAiProviders(): Promise<AiProviderListResult> {
      return invokeDomain<AiProviderListResult>("native", "ListAiProviders");
    },

    /** 保存 AI 提供方。 */
    async saveAiProvider(provider: {
      name: string;
      baseUrl: string;
      model: string;
    }): Promise<SaveAiProviderResult> {
      return invokeDomain<SaveAiProviderResult>("native", "SaveAiProvider", [
        JSON.stringify(provider),
      ]);
    },

    /** 删除 AI 提供方。 */
    async deleteAiProvider(
      name: string,
    ): Promise<{ removed: boolean; applied: string[]; name: string }> {
      return invokeDomain<{
        removed: boolean;
        applied: string[];
        name: string;
      }>("native", "DeleteAiProvider", [name]);
    },

    /** 列出 AI 提供方模板。 */
    async listAiProviderTemplates(): Promise<AiProviderTemplateResult> {
      return invokeDomain<AiProviderTemplateResult>(
        "native",
        "ListAiProviderTemplates",
      );
    },

    /** 打开应用设置文件。 */
    async openAppSettingsFile(): Promise<{ revealed: boolean }> {
      return invokeDomain<{ revealed: boolean }>(
        "native",
        "OpenAppSettingsFile",
      );
    },

    /** 取已注册的全局热键（只读） */
    async getHotkeys(): Promise<HotkeyListResult> {
      return invokeDomain<HotkeyListResult>("native", "GetHotkeys");
    },

    /** 打开一个新窗口（多窗口），可指定初始路由 */
    async newWindow(route?: string): Promise<NewWindowResult> {
      return invokeDomain<NewWindowResult>("native", "NewWindow", [
        JSON.stringify({ route }),
      ]);
    },
  },

  /**
   * 垃圾清理（JunkCleaner）。
   *
   * 扫描/清理都是"立即返回 taskId + 消息回推"模式：
   * 扫描结果按类别经 `junkcleaner.item` 回推，进度经 `junkcleaner.progress`，
   * 结束经 `junkcleaner.done` —— 因为一次扫描动辄数十秒，不能阻塞调用。
   */
  cleanup: {
    /** 取指定页签的清理类别清单（会重置宿主侧会话，应在页面挂载时调用一次） */
    async listCommands(tab: CleanupTab): Promise<CleanupCommandListResult> {
      return invokeDomain<CleanupCommandListResult>(
        "native",
        "CleanupListCommands",
        [tab],
      );
    },

    /** 全选/反选：按"是否已全选"切换，返回切换后的勾选下标 */
    async toggleSelectAll(
      tab: CleanupTab,
      selected: number[],
    ): Promise<CleanupSelectAllResult> {
      return invokeDomain<CleanupSelectAllResult>(
        "native",
        "CleanupToggleSelectAll",
        [tab, JSON.stringify(selected)],
      );
    },

    /** 开始扫描（勾选类别下标） */
    async scanStart(
      tab: CleanupTab,
      selected: number[],
    ): Promise<{ taskId: string }> {
      return invokeDomain<{ taskId: string }>("native", "CleanupScanStart", [
        tab,
        JSON.stringify(selected),
      ]);
    },

    /** 开始清理（各类别及其勾选的明细下标） */
    async cleanStart(
      tab: CleanupTab,
      selections: CleanupSelection[],
    ): Promise<{ taskId: string }> {
      return invokeDomain<{ taskId: string }>("native", "CleanupCleanStart", [
        tab,
        JSON.stringify(selections),
      ]);
    },

    /** 取消当前扫描/清理任务 */
    async cancel(taskId: string): Promise<{ canceled: boolean }> {
      return invokeDomain<{ canceled: boolean }>("native", "CleanupCancel", [
        taskId,
      ]);
    },

    /** 打开扫描项位置 */
    async openLocation(
      itemType: string,
      path: string,
    ): Promise<CleanupOpenResult> {
      return invokeDomain<CleanupOpenResult>("native", "CleanupOpenLocation", [
        itemType,
        path,
      ]);
    },
  },

  /**
   * 系统优化（WinsOptimizer）。
   *
   * 设置项一律**即时读注册表、即时写注册表**，不保留宿主侧会话状态 ——
   * 前端只持有渲染副本，写入后按需整体重读（`readSettings`）以保证界面与注册表一致。
   */
  optimize: {
    /** 读取全部设置项 + 环境信息（Win11 判定、计算机名） */
    async readSettings(): Promise<OptimizeSettingsResult> {
      return invokeDomain<OptimizeSettingsResult>(
        "native",
        "OptimizeReadSettings",
      );
    },

    /** 写入一个设置项（布尔以 `'true'`/`'false'` 传递，整数以十进制字符串传递） */
    async applySetting(
      tag: string,
      boolValue: boolean,
      intValue = 0,
    ): Promise<OptimizeApplyResult> {
      return invokeDomain<OptimizeApplyResult>(
        "native",
        "OptimizeApplySetting",
        [tag, boolValue ? "true" : "false", String(intValue)],
      );
    },

    /** 撤销上一次优化（用写入前快照还原注册表） */
    async undoLast(): Promise<OptimizeUndoResult> {
      return invokeDomain<OptimizeUndoResult>("native", "OptimizeUndoLast");
    },

    /** 重启 Windows 资源管理器 */
    async restartExplorer(): Promise<{ success: boolean }> {
      return invokeDomain<{ success: boolean }>(
        "native",
        "OptimizeRestartExplorer",
      );
    },

    /** 立即重启计算机 */
    async restartComputer(): Promise<{ success: boolean }> {
      return invokeDomain<{ success: boolean }>(
        "native",
        "OptimizeRestartComputer",
      );
    },

    /** 打开设备管理器 / 服务 / 控制面板 */
    async openSystemTool(
      target: OptimizeSystemTool,
    ): Promise<{ success: boolean }> {
      return invokeDomain<{ success: boolean }>(
        "native",
        "OptimizeOpenSystemTool",
        [target],
      );
    },

    /** 清理系统垃圾文件；返回逐项结果（步骤标识 + 退出码） */
    async cleanSystemJunk(): Promise<CleanJunkResult> {
      return invokeDomain<CleanJunkResult>("native", "OptimizeCleanSystemJunk");
    },

    /** 读取当前计算机名 */
    async getComputerName(): Promise<{ name: string }> {
      return invokeDomain<{ name: string }>(
        "native",
        "OptimizeGetComputerName",
      );
    },

    /** 修改计算机名（需重启生效） */
    async setComputerName(name: string): Promise<{ success: boolean }> {
      return invokeDomain<{ success: boolean }>(
        "native",
        "OptimizeSetComputerName",
        [name],
      );
    },

    /** 读取系统信息（处理器/内存/显卡/系统/硬盘/网卡） */
    async getSystemInfo(): Promise<SystemInfoResult> {
      return invokeDomain<SystemInfoResult>("native", "OptimizeGetSystemInfo");
    },

    /** 设置文件夹共享（net share） */
    async setFolderSharing(folderPath: string): Promise<ShareResult> {
      return invokeDomain<ShareResult>("native", "OptimizeSetFolderSharing", [
        folderPath,
      ]);
    },

    /** 取消文件夹共享 */
    async cancelFolderSharing(folderPath: string): Promise<ShareResult> {
      return invokeDomain<ShareResult>(
        "native",
        "OptimizeCancelFolderSharing",
        [folderPath],
      );
    },

    /** 枚举全部网络适配器 */
    async listNetworkAdapters(): Promise<NetworkAdapterListResult> {
      return invokeDomain<NetworkAdapterListResult>(
        "native",
        "OptimizeListNetworkAdapters",
      );
    },

    /** 应用网络配置（`static` 自定义 IP / `dhcp` 自动获取） */
    async applyNetwork(
      adapterName: string,
      mode: NetworkMode,
      ip = "",
      mask = "",
      gateway = "",
      dns = "",
    ): Promise<NetworkApplyResult> {
      return invokeDomain<NetworkApplyResult>(
        "native",
        "OptimizeApplyNetwork",
        [adapterName, mode, ip, mask, gateway, dns],
      );
    },
  },

  /**
   * TCP Socket 调试（Socket 调试页）。
   *
   * 服务端与客户端都在宿主进程内（浏览器无法开监听端口/建裸 TCP 连接），
   * 前端只持有开关状态与日志副本；日志经 `socket.log` 实时回推，
   * 服务端客户端列表经 `socket.server.clients` 回推、客户端状态经 `socket.client.state` 回推。
   *
   * `compatEchoTerminator` / `compatQuotedSend` 两个开关用于复现历史兼容行为做对照，
   * 默认关闭（即默认走修正后的行为）。
   */
  socket: {
    /** 开启监听 */
    async startServer(
      ip: string,
      port: string,
      compatEchoTerminator = false,
    ): Promise<SocketServerStateResult> {
      return invokeDomain<SocketServerStateResult>(
        "native",
        "SocketServerStart",
        [ip, port, compatEchoTerminator ? "false" : "true"],
      );
    },

    /** 停止监听 */
    async stopServer(): Promise<SocketServerStateResult> {
      return invokeDomain<SocketServerStateResult>(
        "native",
        "SocketServerStop",
      );
    },

    /** 取监听状态 */
    async serverState(): Promise<SocketServerStateResult> {
      return invokeDomain<SocketServerStateResult>(
        "native",
        "SocketServerState",
      );
    },

    /** 取已连接客户端列表 */
    async serverClients(): Promise<SocketServerClientsResult> {
      return invokeDomain<SocketServerClientsResult>(
        "native",
        "SocketServerClients",
      );
    },

    /** 广播文本给全部客户端 */
    async sendServer(message: string): Promise<{ sent: boolean }> {
      return invokeDomain<{ sent: boolean }>("native", "SocketServerSend", [
        message,
      ]);
    },

    /** 客户端开始连接（异步） */
    async startClient(
      ip: string,
      port: string,
      heartbeat: string,
      compatQuotedSend = false,
    ): Promise<SocketClientStateResult> {
      return invokeDomain<SocketClientStateResult>(
        "native",
        "SocketClientStart",
        [ip, port, heartbeat, compatQuotedSend ? "true" : "false"],
      );
    },

    /** 客户端断开 */
    async stopClient(): Promise<SocketClientStateResult> {
      return invokeDomain<SocketClientStateResult>(
        "native",
        "SocketClientStop",
      );
    },

    /** 取客户端状态 */
    async clientState(): Promise<SocketClientStateResult> {
      return invokeDomain<SocketClientStateResult>(
        "native",
        "SocketClientState",
      );
    },

    /** 客户端发送文本（`compatQuotedSend` 复现加 JSON 引号的兼容行为） */
    async sendClient(
      message: string,
      compatQuotedSend = false,
    ): Promise<{ sent: boolean }> {
      return invokeDomain<{ sent: boolean }>("native", "SocketClientSend", [
        message,
        compatQuotedSend ? "true" : "false",
      ]);
    },

    /** 更新心跳内容（不重连） */
    async setHeartbeat(heartbeat: string): Promise<{ updated: boolean }> {
      return invokeDomain<{ updated: boolean }>(
        "native",
        "SocketClientSetHeartbeat",
        [heartbeat],
      );
    },

    /** 释放会话（页面卸载） */
    async reset(): Promise<{ reset: boolean }> {
      return invokeDomain<{ reset: boolean }>("native", "SocketReset");
    },
  },

  /**
   * MQTT 调试（MQTT 测试页）。
   *
   * broker 与客户端都在宿主进程内（复用已搬运的 `MQTTHelper`）。
   * 结果一律经 `mqtt.log` 回推 —— 日志回调是唯一出口，
   * 故 subscribe / unsubscribe / reconnect 等方法**只保证"已发出"**，成败看日志。
   */
  mqtt: {
    /** 启动内置 broker */
    async startServer(
      ip: string,
      port: string,
      persistentSessions = true,
    ): Promise<MqttServerStateResult> {
      return invokeDomain<MqttServerStateResult>("native", "MqttServerStart", [
        ip,
        port,
        persistentSessions ? "true" : "false",
      ]);
    },

    /** 停止 broker */
    async stopServer(): Promise<MqttServerStateResult> {
      return invokeDomain<MqttServerStateResult>("native", "MqttServerStop");
    },

    /** 取 broker 状态 */
    async serverState(): Promise<MqttServerStateResult> {
      return invokeDomain<MqttServerStateResult>("native", "MqttServerState");
    },

    /** 取 broker 已连接客户端 */
    async serverClients(): Promise<MqttServerClientsResult> {
      return invokeDomain<MqttServerClientsResult>(
        "native",
        "MqttServerClients",
      );
    },

    /** 启动客户端（`validate` 打开时才校验用户名/密码） */
    async startClient(
      ip: string,
      port: string,
      userName: string,
      password: string,
      validate = false,
    ): Promise<MqttClientStateResult> {
      return invokeDomain<MqttClientStateResult>("native", "MqttClientStart", [
        ip,
        port,
        userName,
        password,
        validate ? "true" : "false",
      ]);
    },

    /** 断开客户端 */
    async stopClient(): Promise<MqttClientStateResult> {
      return invokeDomain<MqttClientStateResult>("native", "MqttClientStop");
    },

    /** 取客户端状态 */
    async clientState(): Promise<MqttClientStateResult> {
      return invokeDomain<MqttClientStateResult>("native", "MqttClientState");
    },

    /** 重连（成败看日志） */
    async reconnect(): Promise<MqttClientStateResult> {
      return invokeDomain<MqttClientStateResult>(
        "native",
        "MqttClientReconnect",
      );
    },

    /** 订阅主题（成败看日志） */
    async subscribe(topic: string): Promise<{ topic: string }> {
      return invokeDomain<{ topic: string }>("native", "MqttClientSubscribe", [
        topic,
      ]);
    },

    /** 退订主题（成败看日志） */
    async unsubscribe(topic: string): Promise<{ topic: string }> {
      return invokeDomain<{ topic: string }>(
        "native",
        "MqttClientUnsubscribe",
        [topic],
      );
    },

    /** 发布消息 */
    async publish(
      topic: string,
      message: string,
      retained: boolean,
    ): Promise<{ published: boolean }> {
      return invokeDomain<{ published: boolean }>(
        "native",
        "MqttClientPublish",
        [topic, message, retained ? "true" : "false"],
      );
    },

    /** 释放会话（页面卸载） */
    async reset(): Promise<{ reset: boolean }> {
      return invokeDomain<{ reset: boolean }>("native", "MqttReset");
    },
  },

  /**
   * 串口调试。
   *
   * 失败时宿主已把提示拼成 `{标题}：{正文}` 两段式文案，
   * 页面直接展示 `HostCallError.message` 即可，**不要再加前缀**。
   */
  serial: {
    /** 取当前状态（页面挂载时对齐） */
    async getState(): Promise<SerialStateResult> {
      return invokeDomain<SerialStateResult>("native", "SerialGetState");
    },

    /** 取下拉候选（宿主给出，保证与解析分支同源） */
    async getOptions(): Promise<SerialOptionsResult> {
      return invokeDomain<SerialOptionsResult>("native", "SerialOptions");
    },

    /** 打开串口 */
    async open(
      portName: string,
      baudRate: string,
      parity: string,
      dataBits: string,
      stopBits: string,
    ): Promise<{ ok: boolean }> {
      return invokeDomain<{ ok: boolean }>("native", "SerialOpen", [
        portName,
        baudRate,
        parity,
        dataBits,
        stopBits,
      ]);
    },

    /** 关闭串口 */
    async close(): Promise<{ ok: boolean }> {
      return invokeDomain<{ ok: boolean }>("native", "SerialClose");
    },

    /** 发送发送区内容；`txHex` 为真时按十六进制解析 */
    async send(text: string, txHex: boolean): Promise<{ ok: boolean }> {
      return invokeDomain<{ ok: boolean }>("native", "SerialSend", [
        text,
        txHex ? "true" : "false",
      ]);
    },

    /** 发送文件内容 */
    async sendFile(filePath: string): Promise<{ ok: boolean }> {
      return invokeDomain<{ ok: boolean }>("native", "SerialSendFile", [
        filePath,
      ]);
    },

    /** 保存接收区内容 */
    async saveRx(filePath: string): Promise<{ ok: boolean }> {
      return invokeDomain<{ ok: boolean }>("native", "SerialSaveRx", [
        filePath,
      ]);
    },

    /** 切换十六进制显示（会对已有显示文本就地重编码） */
    async setRxHex(on: boolean): Promise<{ ok: boolean }> {
      return invokeDomain<{ ok: boolean }>("native", "SerialSetRxHex", [
        on ? "true" : "false",
      ]);
    },

    /** 切换是否显示接收时间 */
    async setRxShowTime(on: boolean): Promise<{ ok: boolean }> {
      return invokeDomain<{ ok: boolean }>("native", "SerialSetRxShowTime", [
        on ? "true" : "false",
      ]);
    },

    /** 暂停 / 恢复显示 */
    async setPaused(on: boolean): Promise<{ ok: boolean }> {
      return invokeDomain<{ ok: boolean }>("native", "SerialSetPaused", [
        on ? "true" : "false",
      ]);
    },

    /** 文本 ↔ 十六进制互转（发送框切换时使用） */
    async convertText(
      text: string,
      toHex: boolean,
    ): Promise<SerialConvertTextResult> {
      return invokeDomain<SerialConvertTextResult>(
        "native",
        "SerialConvertText",
        [text, toHex ? "true" : "false"],
      );
    },

    /** 清空接收区 */
    async clearRx(): Promise<{ ok: boolean }> {
      return invokeDomain<{ ok: boolean }>("native", "SerialClearRx");
    },

    /** 清空收发计数 */
    async clearCounters(): Promise<{ ok: boolean }> {
      return invokeDomain<{ ok: boolean }>("native", "SerialClearCounters");
    },

    /** 释放会话（页面卸载） */
    async reset(): Promise<{ reset: boolean }> {
      return invokeDomain<{ reset: boolean }>("native", "SerialReset");
    },
  },

  /**
   * 数据库同步。
   *
   * 任务清单落宿主侧 SQLite（非 localStorage），
   * 因此增删改查都要经宿主；页面自身只持有返回的配置副本。
   *
   * 提示文案由页面拼（宿主只回事实 / 错误码），例如连接测试的
   * `{ ok, timedOut, timeoutSeconds }` 对应三条不同话术。
   */
  dbSync: {
    /** 取全部同步任务（按创建时间升序；连接配置已由宿主解密） */
    async listTasks(): Promise<DbSyncTaskListResult> {
      return invokeDomain<DbSyncTaskListResult>("native", "DbSyncListTasks");
    },

    /** 新建默认任务并落库 */
    async addTask(): Promise<DbSyncAddTaskResult> {
      return invokeDomain<DbSyncAddTaskResult>("native", "DbSyncAddTask");
    },

    /** 保存任务（有主键则更新，否则插入并回填主键） */
    async saveTask(
      config: DatabaseSyncConfigDto,
    ): Promise<DbSyncSaveTaskResult> {
      return invokeDomain<DbSyncSaveTaskResult>("native", "DbSyncSaveTask", [
        JSON.stringify(config),
      ]);
    },

    /** 按主键删除任务 */
    async deleteTask(taskId: number): Promise<DbSyncDeleteTaskResult> {
      return invokeDomain<DbSyncDeleteTaskResult>(
        "native",
        "DbSyncDeleteTask",
        [String(taskId)],
      );
    },

    /** 测试数据库连接（宿主内部限时，超时不算失败而是回 `timedOut:true`） */
    async testConnection(
      config: DatabaseConnectionConfigDto,
    ): Promise<DbSyncTestConnectionResult> {
      return invokeDomain<DbSyncTestConnectionResult>(
        "native",
        "DbSyncTestConnection",
        [JSON.stringify(config)],
      );
    },

    /** 解析连接字符串并自动识别数据库类型 */
    async parseConnectionString(
      connectionString: string,
    ): Promise<DbSyncParseResult> {
      return invokeDomain<DbSyncParseResult>(
        "native",
        "DbSyncParseConnectionString",
        [connectionString],
      );
    },

    /** 备份数据库到指定目录 */
    async backup(
      config: DatabaseConnectionConfigDto,
      targetDirectory: string,
    ): Promise<DbSyncBackupResult> {
      return invokeDomain<DbSyncBackupResult>("native", "DbSyncBackup", [
        JSON.stringify(config),
        targetDirectory,
      ]);
    },

    /** 从备份文件还原数据库 */
    async restore(
      config: DatabaseConnectionConfigDto,
      backupFilePath: string,
    ): Promise<DbSyncRestoreResult> {
      return invokeDomain<DbSyncRestoreResult>("native", "DbSyncRestore", [
        JSON.stringify(config),
        backupFilePath,
      ]);
    },

    /** 对比源/目标库差异（含逐表逐列明细） */
    async compare(
      source: DatabaseConnectionConfigDto,
      target: DatabaseConnectionConfigDto,
    ): Promise<ComparisonResultDto> {
      return invokeDomain<ComparisonResultDto>("native", "DbSyncCompare", [
        JSON.stringify(source),
        JSON.stringify(target),
      ]);
    },

    /** 启动同步；返回宿主分配的任务 ID（进度/完成经 `dbsync.*` 回推） */
    async startSync(
      config: DatabaseSyncConfigDto,
    ): Promise<DbSyncStartSyncResult> {
      return invokeDomain<DbSyncStartSyncResult>("native", "DbSyncStartSync", [
        JSON.stringify(config),
      ]);
    },

    /** 停止定时同步 */
    async stopSync(taskId: number): Promise<DbSyncStopSyncResult> {
      return invokeDomain<DbSyncStopSyncResult>("native", "DbSyncStopSync", [
        String(taskId),
      ]);
    },

    /** 释放会话（页面卸载） */
    async reset(): Promise<{ reset: boolean }> {
      return invokeDomain<{ reset: boolean }>("native", "DbSyncReset");
    },
  },

  /**
   * 端口管理。
   *
   * 本页无会话状态（只做即时查询与一次性动作），故没有 `reset`。
   * 宿主只回事实（列表、`stopped`/`restarted`/`killed`）与错误码，
   * 话术由页面拼。
   */
  portManager: {
    /** 枚举全部活动端口（含占用进程画像；`memoryUsageFormatted` 由页面自行格式化） */
    async listPorts(): Promise<PortManagerListResult> {
      return invokeDomain<PortManagerListResult>(
        "native",
        "PortManagerListPorts",
      );
    },

    /** 停止指定进程 */
    async stopProcess(pid: number): Promise<PortManagerStopResult> {
      return invokeDomain<PortManagerStopResult>(
        "native",
        "PortManagerStopProcess",
        [String(pid)],
      );
    },

    /** 重启指定进程 */
    async restartProcess(
      pid: number,
      commandLine: string,
      workingDirectory: string,
    ): Promise<PortManagerRestartResult> {
      return invokeDomain<PortManagerRestartResult>(
        "native",
        "PortManagerRestartProcess",
        [String(pid), commandLine, workingDirectory],
      );
    },

    /** 强制释放端口 */
    async killPort(port: number): Promise<PortManagerKillResult> {
      return invokeDomain<PortManagerKillResult>(
        "native",
        "PortManagerKillPort",
        [String(port)],
      );
    },

    /** 在资源管理器中选中并显示指定文件（"查看位置"） */
    async revealInExplorer(path: string): Promise<{ revealed: boolean }> {
      return invokeDomain<{ revealed: boolean }>(
        "native",
        "PortManagerRevealInExplorer",
        [path],
      );
    },
  },

  /**
   * 端口转发。
   *
   * 规则落宿主侧 SQLite（`mydatabase.db`），转发器活在宿主进程里；
   * 页面只持有规则快照与 `portproxy.log` 的日志镜像。
   * **离开页面不会停转发**，故 `reset` 只回收规则库句柄。
   */
  portProxy: {
    /** 取全部规则（含宿主侧真实运行态 `running`） */
    async list(): Promise<PortProxyListResult> {
      return invokeDomain<PortProxyListResult>("native", "PortProxyList");
    },

    /** 取正在转发的规则 ID */
    async runningIds(): Promise<PortProxyRunningIdsResult> {
      return invokeDomain<PortProxyRunningIdsResult>(
        "native",
        "PortProxyRunningIds",
      );
    },

    /**
     * 新增规则。
     *
     * 校验（端口范围 / 远程主机 / 重复 / 被占用）由宿主做，
     * 失败抛出的 `HostCallError.code` 见 `PortProxyValidateCode`。
     */
    async add(
      localPort: string,
      remoteHost: string,
      remotePort: string,
      remark: string,
      isEnabled: boolean,
    ): Promise<PortProxyAddResult> {
      return invokeDomain<PortProxyAddResult>("native", "PortProxyAdd", [
        localPort,
        remoteHost,
        remotePort,
        remark,
        isEnabled ? "true" : "false",
      ]);
    },

    /** 保存（更新）规则 */
    async save(
      id: number,
      localPort: string,
      remoteHost: string,
      remotePort: string,
      remark: string,
      isEnabled: boolean,
    ): Promise<PortProxySaveResult> {
      return invokeDomain<PortProxySaveResult>("native", "PortProxySave", [
        String(id),
        localPort,
        remoteHost,
        remotePort,
        remark,
        isEnabled ? "true" : "false",
      ]);
    },

    /** 删除规则（在跑的先停掉） */
    async remove(id: number): Promise<PortProxyDeleteResult> {
      return invokeDomain<PortProxyDeleteResult>("native", "PortProxyDelete", [
        String(id),
      ]);
    },

    /** 开始转发 */
    async start(id: number): Promise<PortProxyStartResult> {
      return invokeDomain<PortProxyStartResult>("native", "PortProxyStart", [
        String(id),
      ]);
    },

    /** 停止转发 */
    async stop(id: number): Promise<PortProxyStopResult> {
      return invokeDomain<PortProxyStopResult>("native", "PortProxyStop", [
        String(id),
      ]);
    },

    /** 回收规则库句柄（页面卸载；不停转发） */
    async reset(): Promise<{ reset: boolean }> {
      return invokeDomain<{ reset: boolean }>("native", "PortProxyReset");
    },
  },

  /**
   * 通用表数据（D2 决策：书签 / 剪贴板历史 / 常用颜色 / 文件搜索过滤 / 远程桌面
   * 从 `localStorage` 回归远程库，README §6.47）。
   *
   * 宿主侧按**表名白名单**分发到泛型 CRUD（`AppTableRegistry`），未登记表名回
   * `HostCallError.code === 'UnknownTable'`；数据库未配置回 `'DbNotConfigured'`。
   * 数据量都很小（最大的是书签 597 行），`list` 整表返回，筛选排序由页面做
   * —— 与改造前的 `localStorage` 行为一致。
   */
  data: {
    /** 取某张表全部行 */
    async list<T>(table: AppTableName | string): Promise<T[]> {
      const result = await invokeDomain<DataListResult<T>>(
        "native",
        "DataList",
        [table],
      );
      return result.rows ?? [];
    },

    /** 插入一行，返回自增主键 */
    async insert<T extends object>(
      table: AppTableName | string,
      row: T,
    ): Promise<number> {
      const result = await invokeDomain<DataInsertResult>(
        "native",
        "DataInsert",
        [table, JSON.stringify(row)],
      );
      return result.id;
    },

    /** 批量插入（导入场景），返回受影响行数 */
    async insertMany<T extends object>(
      table: AppTableName | string,
      rows: T[],
    ): Promise<number> {
      if (rows.length === 0) return 0;
      const result = await invokeDomain<DataInsertManyResult>(
        "native",
        "DataInsertMany",
        [table, JSON.stringify(rows)],
      );
      return result.inserted;
    },

    /** 更新一行（主键取自 `row.id`） */
    async update<T extends object>(
      table: AppTableName | string,
      row: T,
    ): Promise<number> {
      const result = await invokeDomain<DataUpdateResult>(
        "native",
        "DataUpdate",
        [table, JSON.stringify(row)],
      );
      return result.affected;
    },

    /** 按主键删除一行 */
    async remove(table: AppTableName | string, id: number): Promise<number> {
      const result = await invokeDomain<DataDeleteResult>(
        "native",
        "DataDelete",
        [table, String(id)],
      );
      return result.removed;
    },

    /** 按主键批量删除 */
    async removeMany(
      table: AppTableName | string,
      ids: number[],
    ): Promise<number> {
      if (ids.length === 0) return 0;
      const result = await invokeDomain<DataDeleteResult>(
        "native",
        "DataDeleteMany",
        [table, ids.join(",")],
      );
      return result.removed;
    },
  },

  /**
   * 批量 DES 加解密（远程桌面连接的 `Host` / `UserName` / `PassWord` 三列在库里是密文）。
   *
   * 为什么不让前端自己算：密钥与算法都在宿主侧（`EncodeHelper`），
   * 前端自实现会有「两套 DES」的漂移风险，且密钥不该进前端。
   * 为什么是批量：逐字段调用会让 N 条连接产生 3N 次跨进程往返。
   */
  des: {
    /** 返回加密。 */
    async encryptMany(texts: string[]): Promise<string[]> {
      if (texts.length === 0) return [];
      const result = await invokeDomain<{ values: string[] }>(
        "native",
        "DesEncryptMany",
        [JSON.stringify(texts)],
      );
      return result.values ?? [];
    },

    /** 返回解密。 */
    async decryptMany(texts: string[]): Promise<string[]> {
      if (texts.length === 0) return [];
      const result = await invokeDomain<{ values: string[] }>(
        "native",
        "DesDecryptMany",
        [JSON.stringify(texts)],
      );
      return result.values ?? [];
    },
  },

  /**
   * API 客户端（Postman / Bruno 式工具）。
   *
   * 🔴 **网络动作必须经宿主**：页面源是 `https://app.yuandl/`，前端 `fetch` 任意第三方
   * 接口会被 CORS 拦死；且代理（含 SOCKS）、关闭证书校验、客户端证书、原始响应字节、
   * 精确 TTFB 都是进程级能力。所以 REST / GraphQL / SOAP / WebSocket 全部在宿主发起。
   *
   * 两种交互形态并存：
   * - **HTTP 请求走 taskId + 消息回推**（`HostMessageNames.ApiClientResponse`）——
   *   超时可配到分钟级，且需要「停止」按钮，同步等待两头都做不到；
   * - **WebSocket 走会话事件**（`HostMessageNames.ApiClientWs`）—— 长连接本就没有
   *   「一次调用一个结果」的语义。
   */
  apiClient: {
    /** 发起一次请求；立即返回 taskId，结果经 `apiclient.response` 回推 */
    async httpSend(request: ApiSendRequest): Promise<{ taskId: string }> {
      return invokeDomain<{ taskId: string }>("native", "ApiHttpSend", [
        JSON.stringify(request),
      ]);
    },

    /** 取消在飞请求；取消后宿主仍会回推一条 `apiclient.response`（`errorCode: 'Canceled'`） */
    async httpCancel(taskId: string): Promise<{ canceled: boolean }> {
      return invokeDomain<{ canceled: boolean }>("native", "ApiHttpCancel", [
        taskId,
      ]);
    },

    /** 打开 WebSocket 会话；`headers` 每项形如 `名:值` */
    async wsOpen(
      url: string,
      headers: string[] = [],
      ignoreSslErrors = false,
      proxyUrl = "",
    ): Promise<ApiWebSocketState> {
      return invokeDomain<ApiWebSocketState>("native", "ApiWsOpen", [
        url,
        JSON.stringify(headers),
        ignoreSslErrors ? "true" : "false",
        proxyUrl,
      ]);
    },

    /** 发送一条消息；`isBinary` 为真时 `payload` 传 Base64 */
    async wsSend(
      sessionId: string,
      payload: string,
      isBinary = false,
    ): Promise<{ sent: boolean }> {
      return invokeDomain<{ sent: boolean }>("native", "ApiWsSend", [
        sessionId,
        payload,
        isBinary ? "true" : "false",
      ]);
    },

    /** 返回工作区 Close。 */
    async wsClose(sessionId: string): Promise<{ closed: boolean }> {
      return invokeDomain<{ closed: boolean }>("native", "ApiWsClose", [
        sessionId,
      ]);
    },

    /** 取会话快照（页面重挂时对齐界面） */
    async wsState(sessionId: string): Promise<ApiWebSocketState> {
      return invokeDomain<ApiWebSocketState>("native", "ApiWsState", [
        sessionId,
      ]);
    },

    /**
     * 释放本页全部网络资源（页面卸载）。
     *
     * 🔴 必须调：在飞请求不取消会一直占连接，WebSocket 不关会长连接漏到进程退出。
     */
    async reset(): Promise<{ canceled: number }> {
      return invokeDomain<{ canceled: number }>("native", "ApiClientReset");
    },
  },

  /**
   * AI 助手（ChatPage）—— 模型列表与流式对话。
   *
   * 🔴 **整条 AI 请求链路在宿主**，两个硬理由：
   * - **密钥**：API Key 放在 exe 同目录的 `appsettings.json`，
   *   交给 Vue 等于把密钥发进渲染进程（脚本可读、DevTools 可见）；
   * - **同源策略**：页面源是 `https://app.yuandl/`，前端 `fetch` 第三方 AI 接口会被 CORS 拦死。
   *
   * 对话走「先回 taskId、增量经消息通道回推」（`HostMessageNames.ChatDelta` / `ChatDone`）——
   * 回复是流式的，同步等待会把一次跨 COM 调用占住几十秒，且没法做「停止」按钮。
   *
   * ⚠️ **持久化不走这里**：会话与消息落远程库 `ChatSession_Info` / `ChatMessage_Info`，
   * 由页面用 `hostApi.data.*` 读写（与书签 / 剪贴板历史同一条路）。
   */
  chat: {
    /** 取某平台的可用模型列表；失败回 `ChatModelsFailed`（`message` 即宿主回传的 `ErrorMsg` 原文） */
    async listModels(platform: string): Promise<ChatListModelsResult> {
      return invokeDomain<ChatListModelsResult>("native", "ChatListModels", [
        platform,
      ]);
    },

    /** 发起一次流式对话；立即返回 taskId，增量/结束经 `chat.delta` / `chat.done` 回推 */
    async sendStart(request: ChatSendRequest): Promise<{ taskId: string }> {
      return invokeDomain<{ taskId: string }>("native", "ChatSendStart", [
        JSON.stringify(request),
      ]);
    },

    /** 取消在飞对话（「停止」）；取消后宿主**仍会**回推一条 `chat.done`（`canceled: true`） */
    async sendCancel(taskId: string): Promise<{ canceled: boolean }> {
      return invokeDomain<{ canceled: boolean }>("native", "ChatSendCancel", [
        taskId,
      ]);
    },

    /**
     * 释放本窗口全部在飞对话（页面卸载）。
     *
     * 🔴 必须调：不取消的话连接会一直读到结束，`chat.delta` 还会推给一个已不存在的消息泡。
     */
    async reset(): Promise<{ canceled: number }> {
      return invokeDomain<{ canceled: number }>("native", "ChatReset");
    },
  },

  /**
   * AI 工具（方案 §5）：代码审查 / 正则生成 / 报错诊断 / SQL 优化 / 代码解释。
   *
   * 🔴 整条请求链路都在宿主：密钥不下发渲染进程；页面源是 `app.yuandl`，
   * 直接 `fetch` 第三方接口会被 CORS 拦死。
   * 这里只有三个动作：发起、取消、清场 —— 结果一律走 `ai.stream` / `ai.done` / `ai.failed`。
   */
  ai: {
    /**
     * 发起一次调用；立即返回 `taskId`。
     *
     * 只有「请求包读不出来 / 工具名不认识」才会在这里 reject，
     * 其余失败（未配置 Key、限流、超长、上游错误）都走 `ai.failed`。
     */
    async start(request: AiToolRequest): Promise<{ taskId: string }> {
      return invokeDomain<{ taskId: string }>("native", "AiStart", [
        JSON.stringify(request),
      ]);
    },

    /** 取消在飞调用（「停止」）；取消后宿主**仍会**回推一条 `ai.done`（`canceled: true`） */
    async cancel(taskId: string): Promise<{ canceled: boolean }> {
      return invokeDomain<{ canceled: boolean }>("native", "AiCancel", [taskId]);
    },

    /** 释放本窗口全部在飞调用（页面卸载）；不调的话增量会一直推给已经不存在的结果面板 */
    async reset(): Promise<{ canceled: number }> {
      return invokeDomain<{ canceled: number }>("native", "AiReset");
    },
  },

  /**
   * 文件 / 文件夹监控（FileWatcherView）—— FileSystemWatcher 封装 + 攒批推送。
   *
   * 🔴 **必须在宿主**：文件系统变更通知是操作系统级能力，浏览器沙箱没有等价物。
   *    事件经消息通道回推（`file-watcher.events`），服务端按 batchMs 攒批、每批上限 200 条。
   *
   * ⚠️ **会话是应用级的**：页面卸载必须调 `stop()`，否则 watch 句柄与推送持续存在。
   */
  fileWatcher: {
    /** 启动监控（已有会话会先停掉旧的） */
    async start(input: FileWatcherStartInput): Promise<{ sessionId: string }> {
      return invokeDomain<{ sessionId: string }>("native", "FileWatcherStart", [
        JSON.stringify(input),
      ]);
    },

    /** 停止监控（幂等；未在监控时 stopped 为 false） */
    async stop(): Promise<{ stopped: boolean }> {
      return invokeDomain<{ stopped: boolean }>("native", "FileWatcherStop");
    },

    /** 查询监控状态（页面切换回来对账用） */
    async status(): Promise<{ running: boolean }> {
      return invokeDomain<{ running: boolean }>("native", "FileWatcherStatus");
    },
  },

  /**
   * 屏幕明暗调节（ScreenAdjustView）—— GDI Gamma Ramp 实现的全屏调节。
   *
   * 🔴 **必须在宿主**：`SetDeviceGammaRamp` 是进程级 GDI 调用，浏览器沙箱不可触达；
   *    调节作用于整个屏幕（含本应用），参数持久化在 appsettings 的 `ScreenAdjust` 段，
   *    `RestoreOnStart` 为 true 时宿主启动自动恢复。
   */
  screenAdjust: {
    /** 应用一组调节参数（全中性参数等于复位）；`floor` > 0 表示驱动拒绝后抬底降级生效 */
    async apply(params: ScreenAdjustParamsDto): Promise<{ ok: boolean; floor: number; error?: string }> {
      return invokeDomain<{ ok: boolean; floor: number; error?: string }>(
        "native",
        "ScreenAdjustApply",
        [JSON.stringify(params)],
      );
    },

    /** 复位全部显示器到原始曲线（幂等安全） */
    async reset(): Promise<{ ok: boolean; error?: string }> {
      return invokeDomain<{ ok: boolean; error?: string }>("native", "ScreenAdjustReset");
    },

    /** 读取持久化配置 */
    async getConfig(): Promise<ScreenAdjustConfigResult> {
      return invokeDomain<ScreenAdjustConfigResult>("native", "ScreenAdjustGetConfig");
    },

    /** 保存持久化配置（开机恢复档） */
    async saveConfig(
      patch: Record<string, unknown>,
    ): Promise<{ saved: boolean; applied: string[] }> {
      return invokeDomain<{ saved: boolean; applied: string[] }>(
        "native",
        "ScreenAdjustSaveConfig",
        [JSON.stringify(patch)],
      );
    },
  },

  /**
   * 多引擎翻译（TranslateView）—— 移植自「开发工具集」Yuandl.Extensions.Translator。
   *
   * 🔴 **必须在宿主**：Bing / DeepL 网页端点没有 CORS 头，页面 fetch 必被拦；
   *    HttpClient 只有原生进程能用。引擎实现见宿主 `Yuandl.Services/Translate/TranslateService.cs`。
   *
   * ⚠️ **密钥纪律**：各家密钥落在 appsettings 的 `Translator` 段，经 `getConfig` /
   *    `saveConfig` 原值读写（与 AI Key 同一纪律），不进日志、不进事件回推。
   */
  translator: {
    /** 翻译一段文本；引擎内部失败折成 `ok:false` 的结果（不抛异常），取消/超时才会 reject */
    async translate(
      request: TranslateRequestDto,
    ): Promise<TranslateOutcomeDto> {
      return invokeDomain<TranslateOutcomeDto>("native", "Translate", [
        JSON.stringify(request),
      ]);
    },

    /** 读取引擎配置（appsettings `Translator` 段原值） */
    async getConfig(): Promise<TranslatorConfigResult> {
      return invokeDomain<TranslatorConfigResult>("native", "GetTranslatorConfig");
    },

    /** 合并保存引擎配置（按键合并，不抹掉未提交的键） */
    async saveConfig(
      patch: Record<string, unknown>,
    ): Promise<{ saved: boolean; applied: string[] }> {
      return invokeDomain<{ saved: boolean; applied: string[] }>(
        "native",
        "SaveTranslatorConfig",
        [JSON.stringify(patch)],
      );
    },
  },

  /**
   * 二维码 / 条形码（QRCodePage）—— 生成、识别、图片存取。
   *
   * 🔴 **生成与识别必须在宿主**：要拿到像素级控制（宽高 / 边距 / 前景背景 / Logo 居中合成）、
   * 要吃 GDI+ 位图，更要紧的是「出图可验证」—— 宿主侧引的 ZXing 已被 `tools/oracle-qrcode`
   * 固化成基准，端到端能做 SHA256 逐字节比对；换前端 wasm 版就同时失去这两点。
   *
   * ⚠️ **持久化不走这里**：历史落远程库 `BarCode_Info`，由页面用 `hostApi.data.*` 读写。
   * 但**图片不进库** —— `ImgSource` 是 `varchar(255)`，塞 Base64 会撞 1406；
   * 现在图落 `%LOCALAPPDATA%\Yuandl.DevTools\BarCode\`，
   * 库里只存相对路径（见 `storeImage` / `readImage`）。
   */
  barcode: {
    // 🔴 生成 / 识别 / 格式清单已全前端化（bwip-js + zxing-wasm，见 api/web/barcode.ts），
    //    宿主侧 ZXing 链路已删除；本域只剩图片仓库与另存（宿主文件 IO）。

    /** 把生成/识别出的图存进本地仓库，返回**入库用的相对路径**（形如 `BarCode\ab12….png`） */
    async storeImage(imageBase64: string): Promise<{ path: string }> {
      return invokeDomain<{ path: string }>("native", "BarcodeStoreImage", [
        imageBase64,
      ]);
    },

    /**
     * 按入库的相对路径读回图的 Base64（历史行缩略图）。
     *
     * `found: false` 不是错误：远程库多机共享，别的机器写的行在本机就没有文件 ——
     * 此时页面回退到"按参数重新生成缩略图"。
     */
    async readImage(
      storedPath: string,
    ): Promise<{ base64: string; found: boolean }> {
      return invokeDomain<{ base64: string; found: boolean }>(
        "native",
        "BarcodeReadImage",
        [storedPath],
      );
    },

    /** 删除本地仓库里的图（历史行被删时顺手清理；幂等） */
    async deleteImage(storedPath: string): Promise<{ removed: boolean }> {
      return invokeDomain<{ removed: boolean }>(
        "native",
        "BarcodeDeleteImage",
        [storedPath],
      );
    },

    /**
     * 把 Base64 图另存到用户选定的路径。
     *
     * 🔴 编码器行为：只有 `.png` 落成 PNG，**其余扩展名（含对话框默认的 `.bmp`）
     * 全落成 JPEG**（详见 C# `BarcodeImageCodec.SaveImageToFile`）。
     */
    async saveToFile(
      imageBase64: string,
      filePath: string,
    ): Promise<{ path: string }> {
      return invokeDomain<{ path: string }>("native", "BarcodeSaveToFile", [
        imageBase64,
        filePath,
      ]);
    },
  },

  /**
   * GIF 录制（GifGather 页）—— 屏幕选区覆盖层 + 逐帧编码。
   *
   * 🔴 **为什么整条链路在宿主**：屏幕捕获（屏幕 DC 上的 `StretchBlt`）、全屏覆盖层、
   * 鼠标穿透、GIF 的 LZW 量化编码，浏览器一件都做不到；而且产物是**本地文件**，
   * 天然属于宿主。页面只负责"发起 + 收结果 + 显示成品"。
   *
   * ⚠️ **交互形态是"一次发起 + 消息回推"**：`begin` 立刻返回、绝不等待录制结束
   * （用户要在覆盖层上先框选、再自己决定何时开始/暂停/完成，同步等待会占住调用几十分钟）。
   * 过程状态看 `gif.state`、终态看 `gif.done`。
   *
   * ⚠️ **会话是应用级的**：页面卸载后录制照常进行到收尾。
   * `reset()` 只在"还没开录（正在框选）"时才取消，已经在录就放任它继续。
   */
  gif: {
    /**
     * 弹出选区覆盖层，开始一次录制会话。
     *
     * 宿主会先把主窗口最小化（否则会被一起录进画面），再铺满整个虚拟桌面等你框选。
     * 失败时抛 `HostCallError`：`code = Busy` 表示已有会话在跑，`InvalidOptions` 表示参数不合法。
     */
    async begin(options: {
      includeCursor: boolean;
      fps: number;
      /** 输出目录；空串取桌面 */
      outputDirectory?: string;
    }): Promise<GifBeginResult> {
      return invokeDomain<GifBeginResult>("native", "GifBegin", [
        JSON.stringify(options),
      ]);
    },

    /** 结束录制并保存（等同覆盖层上的「完成」按钮）；终态经 `gif.done` 回推 */
    async stop(): Promise<{ stopping: boolean }> {
      return invokeDomain<{ stopping: boolean }>("native", "GifStop");
    },

    /** 取消本次录制并删除半成品（等同「取消」按钮 / Esc）；终态同样经 `gif.done` 回推 */
    async cancel(): Promise<{ canceled: boolean }> {
      return invokeDomain<{ canceled: boolean }>("native", "GifCancel");
    },

    /**
     * 取当前会话快照。
     *
     * 用途：页面重新挂载时对齐界面（`gif.state` 是"尽力而为"的过程通知，
     * 挂载前的推送已经丢了）。没有会话时回 `phase: 'Idle'`。
     */
    async state(): Promise<GifStatePayload> {
      return invokeDomain<GifStatePayload>("native", "GifState");
    },

    /** 页面卸载时释放：只在"正在框选"阶段取消会话，录制中的会话让它跑完 */
    async reset(): Promise<{ canceled: boolean }> {
      return invokeDomain<{ canceled: boolean }>("native", "GifReset");
    },
  },

  /**
   * 屏幕录制（Recorder 页）—— 多屏选区覆盖层 + H264/MP4 落盘。
   *
   * 🔴 **为什么整条链路在宿主**：屏幕捕获、多屏置顶覆盖层、选区拖拽、
   * H264 编码（ScreenRecorderLib → Windows Media Foundation），浏览器一件都做不到；
   * 而且产物是**本地 mp4**，天然属于宿主。页面只负责"配 25 项参数 + 发起 + 收结果"。
   *
   * ⚠️ **交互形态是"一次发起 + 消息回推"**：`start` 立刻返回、绝不等待录制结束
   * （用户要在覆盖层上先框选、再自己决定何时暂停/结束，同步等待会占住调用很久）。
   * 过程状态看 `recorder.state`、终态看 `recorder.done`。
   *
   * ⚠️ **会话是应用级的**：覆盖层独占屏幕，同一时刻只允许一个会话；页面卸载不影响录制。
   */
  recorder: {
    /**
     * 页面初始化：设备清单 + 25 项默认值 + 当前会话状态（一次往返给齐）。
     *
     * 设备枚举在宿主侧做了兜底，取不到（如无声卡）就回空列表。
     */
    async devices(): Promise<RecorderDevicesPayload> {
      return invokeDomain<RecorderDevicesPayload>("native", "RecorderState");
    },

    /**
     * 开始一次录屏：最小化宿主窗口 → 每屏弹出选区覆盖层。
     *
     * 失败时抛 `HostCallError`：
     * `Busy` 已有会话在跑 / `NoSavePath` 没选保存路径 /
     * `InvalidFramerate` / `InvalidBitrate` 参数越界 / `InvalidOptions` JSON 坏。
     */
    async start(options: RecorderStartOptions): Promise<RecorderStartResult> {
      return invokeDomain<RecorderStartResult>("native", "RecorderStart", [
        JSON.stringify(options),
      ]);
    },

    /** 暂停 / 恢复 / 结束（`action`: `'pause' | 'resume' | 'stop'`）；终态经 `recorder.done` 回推 */
    async control(
      action: "pause" | "resume" | "stop",
    ): Promise<{ action: string; ok: boolean }> {
      return invokeDomain<{ action: string; ok: boolean }>(
        "native",
        "RecorderControl",
        [action],
      );
    },

    /** 取消本次录制并删除半成品；终态同样经 `recorder.done` 回推（`canceled: true`） */
    async cancel(): Promise<{ canceled: boolean }> {
      return invokeDomain<{ canceled: boolean }>("native", "RecorderCancel");
    },

    /** 取当前会话状态快照（页面挂载时对齐界面用）；无会话时回 `phase: 'idle'` */
    async state(): Promise<RecorderStatePayload> {
      return invokeDomain<RecorderStatePayload>("native", "RecorderStatePull");
    },
  },

  /**
   * 音乐播放器（MusicPage）—— 播放引擎 + 队列 + 桌面歌词全在宿主。
   *
   * 🔴 **为什么队列在宿主**：桌面歌词窗是原生窗口、灵动岛也订阅同一份状态，
   * 页面卸载后播放不能断。前端只发命令 + 收 `music.state` 推送。
   * 状态推送是"尽力而为"：重挂载时用 `state()` 对齐。
   */
  music: {
    /** 当前播放快照 */
    async state(): Promise<MusicStatePayload> {
      return invokeDomain<MusicStatePayload>("native", "MusicState");
    },

    /** 整库查询 */
    async library(): Promise<{ songs: MusicSongPayload[] }> {
      return invokeDomain<{ songs: MusicSongPayload[] }>(
        "native",
        "MusicLibrary",
      );
    },

    /** 双击行 / 行内播放：在播就停，否则开播 */
    async playOrStop(songId: number): Promise<MusicStatePayload> {
      return invokeDomain<MusicStatePayload>("native", "MusicPlayOrStop", [
        String(songId),
      ]);
    },

    /** 继续 / 暂停 */
    async togglePlay(): Promise<MusicStatePayload> {
      return invokeDomain<MusicStatePayload>("native", "MusicTogglePlay");
    },

    /** 返回上一个。 */
    async previous(): Promise<MusicStatePayload> {
      return invokeDomain<MusicStatePayload>("native", "MusicPrevious");
    },

    /** 返回下一个。 */
    async next(): Promise<MusicStatePayload> {
      return invokeDomain<MusicStatePayload>("native", "MusicNext");
    },

    /** 跳转进度（秒） */
    async seek(seconds: number): Promise<MusicStatePayload> {
      return invokeDomain<MusicStatePayload>("native", "MusicSeek", [
        String(seconds),
      ]);
    },

    /** 设置音量（0~1） */
    async setVolume(volume: number): Promise<MusicStatePayload> {
      return invokeDomain<MusicStatePayload>("native", "MusicSetVolume", [
        String(volume),
      ]);
    },

    /** 静音 / 还原 */
    async toggleMute(): Promise<MusicStatePayload> {
      return invokeDomain<MusicStatePayload>("native", "MusicToggleMute");
    },

    /** 播放模式循环切换：列表循环 → 单曲循环 → 随机 → 顺序 */
    async cycleMode(): Promise<MusicStatePayload> {
      return invokeDomain<MusicStatePayload>("native", "MusicCycleMode");
    },

    /** 播放全部：按 Id 序列重建队列并从第一首开播 */
    async playAll(songIds: number[]): Promise<MusicStatePayload> {
      return invokeDomain<MusicStatePayload>("native", "MusicPlayAll", [
        JSON.stringify(songIds),
      ]);
    },

    /** 把一首歌加入待播放列表 */
    async enqueue(songId: number): Promise<MusicStatePayload> {
      return invokeDomain<MusicStatePayload>("native", "MusicEnqueue", [
        String(songId),
      ]);
    },

    /** 从待播放列表移除 */
    async removeFromQueue(songId: number): Promise<MusicStatePayload> {
      return invokeDomain<MusicStatePayload>("native", "MusicRemoveFromQueue", [
        String(songId),
      ]);
    },

    /** 队列内容（"待播放列表"抽屉用） */
    async queue(): Promise<{ songs: MusicSongPayload[] }> {
      return invokeDomain<{ songs: MusicSongPayload[] }>(
        "native",
        "MusicQueue",
      );
    },

    /** 切换收藏，返回新的 IsLike */
    async toggleLike(songId: number): Promise<{ isLike: boolean }> {
      return invokeDomain<{ isLike: boolean }>("native", "MusicToggleLike", [
        String(songId),
      ]);
    },

    /** 从歌库删除（若删的是当前歌会先停播） */
    async deleteSong(songId: number): Promise<MusicStatePayload> {
      return invokeDomain<MusicStatePayload>("native", "MusicDeleteSong", [
        String(songId),
      ]);
    },

    /** 从歌库批量删除（左侧菜单右键清空分类用；删到当前歌会先停播） */
    async deleteSongs(songIds: number[]): Promise<MusicStatePayload> {
      return invokeDomain<MusicStatePayload>("native", "MusicDeleteSongs", [
        JSON.stringify(songIds),
      ]);
    },

    /** 导入本地音频文件；逐文件错误回在 errors 里 */
    async importLocal(
      paths: string[],
    ): Promise<{ added: MusicSongPayload[]; errors: string[] }> {
      return invokeDomain<{ added: MusicSongPayload[]; errors: string[] }>(
        "native",
        "MusicImportLocal",
        [JSON.stringify(paths)],
      );
    },

    /** 添加一个音频地址到歌库（宿主下载后入库，歌名/歌手/歌词/封面地址可选；歌词地址失败回 lyricWarning*） */
    async addByUrl(options: {
      url: string;
      name?: string;
      author?: string;
      lyricUrl?: string;
      /** 封面图地址（可选）：宿主下载进 `cache/covers`，界面上立即能看到封面 */
      coverUrl?: string;
    }): Promise<{
      song: MusicSongPayload;
      /** 歌词拉取失败的词条键（界面用它渲染当前语言的提示）。 */
      lyricWarningKey?: string | null;
      /** 词条占位符参数。 */
      lyricWarningParams?: Record<string, string> | null;
      /** 诊断原文（仅数据，词条缺位时兜底）。 */
      lyricWarning?: string | null;
    }> {
      return invokeDomain<{
        song: MusicSongPayload;
        lyricWarningKey?: string | null;
        lyricWarningParams?: Record<string, string> | null;
        lyricWarning?: string | null;
      }>("native", "MusicAddByUrl", [JSON.stringify(options)]);
    },

    /** 保存歌词（手动粘贴 LRC；保存当前歌时桌面歌词立即生效） */
    async setLyric(options: {
      songId: number;
      lyric: string;
    }): Promise<MusicStatePayload> {
      return invokeDomain<MusicStatePayload>("native", "MusicSetLyric", [
        JSON.stringify(options),
      ]);
    },

    /**
     * 设置 / 更换 / 移除封面（操作列的「封面」入口）。
     *
     * 三种用法：传 `coverPath`（本地图片，宿主复制进 `cache/covers`）> 传 `coverUrl`
     * （宿主下载进缓存并记下远程地址）> 两者都不传 = **移除封面**。
     */
    async setCover(options: {
      songId: number;
      coverUrl?: string;
      coverPath?: string;
    }): Promise<MusicStatePayload> {
      return invokeDomain<MusicStatePayload>("native", "MusicSetCover", [
        JSON.stringify(options),
      ]);
    },

    /** 显示/隐藏桌面歌词 */
    async toggleLyric(): Promise<MusicStatePayload> {
      return invokeDomain<MusicStatePayload>("native", "MusicToggleLyric");
    },

    /** 页面挂载：同步一次播放状态（不动任何窗口） */
    async pageMounted(): Promise<MusicStatePayload> {
      return invokeDomain<MusicStatePayload>("native", "MusicPageMounted");
    },

    /** 页面卸载：保存播放状态（宿主落盘） */
    async pageUnmounted(): Promise<{ saved: boolean }> {
      return invokeDomain<{ saved: boolean }>("native", "MusicPageUnmounted");
    },

    /** 显式保存播放状态（切歌/调音量后可节流调用） */
    async saveState(): Promise<MusicStatePayload> {
      return invokeDomain<MusicStatePayload>("native", "MusicSaveState");
    },

    /**
     * 云音乐：配置状态（页面据此决定显示搜索区还是"去设置"引导）。
     *
     * 接口地址在设置页「云音乐」卡片写入 `appsettings.json` 的 `Music:CloudApiBaseUrl`，
     * 指向用户自建的搜索服务（如 `http://localhost:5050`）。
     */
    async cloudStatus(): Promise<{ configured: boolean; baseUrl: string }> {
      return invokeDomain<{ configured: boolean; baseUrl: string }>(
        "native",
        "MusicCloudStatus",
      );
    },

    /**
     * 云音乐：按关键字搜索（歌名 / 歌手 / 专辑），**分页**。
     *
     * 🔴 服务端每页固定 10 条（`perPage`/`limit` 传了也被忽略，改不了），所以翻页只能靠 `page`
     * —— 而 `page` 是**必传**的，漏了服务端回 400 + 空 body。导航范围以返回的 `totalPages` 为准。
     * 🔴 越界页服务端**不报错**，而是把 `totalPages` 压成 1 并回空列表，所以调用方必须先夹页码
     * （见 `MusicView.onCloudSearch`），否则页码会变成 "4 / 1"、翻页器直接废掉。
     * 超时给到 60s：服务端要跨网抓第三方站点的结果，慢关键字会比默认 15s 久。
     */
    async cloudSearch(options: {
      keywords: string;
      page?: number;
    }): Promise<MusicCloudSearchPayload> {
      return invokeDomain<MusicCloudSearchPayload>(
        "native",
        "MusicCloudSearch",
        [JSON.stringify(options)],
        60_000,
      );
    },

    /**
     * 云音乐：播放/加入待播一首搜索结果 —— **只缓存到本地，不加入「本地音乐」列表**。
     *
     * 🔴 传的是搜索结果里的**直链本身**（该接口不给歌曲 Id，直链与歌词随搜索一次给全）。
     * 宿主链路：下载到 `cache/songs` → **直接播**（不写 `Music_Info`）；已入库且文件还在、
     * 或同一首歌的缓存文件还在时都是**零网络**（按歌名+歌手去重，不按直链 —— 直链带时效片段）。
     * 想让这首歌进「本地音乐」必须显式调 {@link cloudDownload}。
     * 超时给到 5 分钟：整首下载完才开始播（引擎只吃本地文件）。
     *
     * `song.id` 为**负数**表示「仅缓存」的瞬态歌曲（库内主键恒为正），别拿它去本地库里找。
     */
    async cloudPlay(options: {
      url: string;
      name: string;
      artist?: string;
      lyric?: string;
      /** 封面地址（搜索结果里的 `coverUrl`）；宿主会下载到 `cache/covers` 供界面显示 */
      coverUrl?: string;
      enqueue?: boolean;
    }): Promise<{
      song: MusicSongPayload;
      state: MusicStatePayload;
      /** 本次是否真的下载了缓存文件（false = 命中歌库或已有缓存） */
      fetched: boolean;
      /** 这首歌是否已在本地歌库（界面据此把「下载」显示成「已在本地」） */
      inLibrary: boolean;
      lyricLoaded: boolean;
    }> {
      return invokeDomain<{
        song: MusicSongPayload;
        state: MusicStatePayload;
        fetched: boolean;
        inLibrary: boolean;
        lyricLoaded: boolean;
      }>("native", "MusicCloudPlay", [JSON.stringify(options)], 300_000);
    },

    /**
     * 云音乐：**下载并加入本地歌库**（用户显式点「下载」）—— 从此出现在「本地音乐」里。
     *
     * 与 {@link cloudPlay} 的分工是本页的核心语义：播放只缓存，这条才入库。
     * 🔴 已经在缓存里的文件会**直接复用、不重新下载**（仅缓存播放过的话第二次点就是纯插行）。
     * 已在歌库的歌幂等返回（`added=false`），库里没歌词会顺手补上。
     */
    async cloudDownload(options: {
      url: string;
      name: string;
      artist?: string;
      lyric?: string;
      /** 封面地址（搜索结果里的 `coverUrl`）；入库时一并缓存到本地 */
      coverUrl?: string;
    }): Promise<{
      song: MusicSongPayload;
      /** 本次是否新插了歌库行（false = 之前就已经在本地音乐里） */
      added: boolean;
      /** 本次是否真的下载了文件（false = 复用了缓存/已有文件） */
      downloaded: boolean;
      lyricLoaded: boolean;
    }> {
      return invokeDomain<{
        song: MusicSongPayload;
        added: boolean;
        downloaded: boolean;
        lyricLoaded: boolean;
      }>("native", "MusicCloudDownload", [JSON.stringify(options)], 300_000);
    },

    /**
     * 云音乐：**「播放全部」** —— 把一整页搜索结果加入待播列表并从第一首开始播。
     *
     * 🔴 与 {@link cloudPlay} 同一语义：未入库的歌**只缓存、不入库**
     * —— 「播放全部」不该把整页歌塞进「本地音乐」。
     * 🔴 **重建**队列（不是追加），与本地歌单的「播放全部」同口径 —— 否则连点两次会塞两遍。
     * 单条失败不打断整批：无直链记 `skipped`、下载失败记 `failed`（前端据此如实提示）。
     * 超时给到 5 分钟：一页 10 首都要先下到缓存。
     */
    async cloudPlayAll(
      songs: { url: string; name: string; artist?: string; lyric?: string; coverUrl?: string }[],
    ): Promise<{
      songs: MusicSongPayload[];
      queuedCount: number;
      /** 没有可播地址而被跳过的条数 */
      skipped: number;
      /** 下载/探测失败而被跳过的条数 */
      failed: number;
      state: MusicStatePayload;
    }> {
      return invokeDomain<{
        songs: MusicSongPayload[];
        queuedCount: number;
        skipped: number;
        failed: number;
        state: MusicStatePayload;
      }>("native", "MusicCloudPlayAll", [JSON.stringify(songs)], 300_000);
    },
  },

  /**
   * 文本转语音（TextToSpeechPage）—— Edge TTS 在线合成在宿主（WebSocket + SSML），
   * 音色清单读内嵌 voices_list.json；播放（NAudio）与批量编排也在宿主。
   * 状态推送 `tts.state`：{ playing, batchRunning, progress }。
   */
  tts: {
    /** 音色清单（322 条；前端做 性别→语言→人物 三级联动） */
    async getVoices(): Promise<TtsVoicePayload[]> {
      const res = await invokeDomain<{ voices: TtsVoicePayload[] }>(
        "native",
        "TtsGetVoices",
      );
      return res.voices;
    },

    /**
     * 合成并播放（音量按旧口径 ×0.1；savePath 非空则同时落盘）。
     * 未选语言/人物时抛可读错误"请先选择语言、人物"。
     */
    async play(options: {
      text: string;
      shortName: string;
      rate: number;
      volume: number;
      savePath?: string;
    }): Promise<TtsStatePayload> {
      return invokeDomain<TtsStatePayload>(
        "native",
        "TtsPlay",
        [JSON.stringify(options)],
        300_000,
      );
    },

    /** 停止合成/播放/批量（共用令牌，幂等） */
    async stop(): Promise<TtsStatePayload> {
      return invokeDomain<TtsStatePayload>("native", "TtsStop");
    },

    /** 把上一次合成的音频写到指定路径（没合成过抛"请先试听…"） */
    async downloadAudio(path: string): Promise<{ saved: boolean }> {
      return invokeDomain<{ saved: boolean }>("native", "TtsDownloadAudio", [
        JSON.stringify({ path }),
      ]);
    },

    /** 批量转换：递归枚举 dir 下 *.txt，输出 {dir}/{文件名}.mp3；进度走 tts.state 推送 */
    async batchStart(options: {
      dir: string;
      shortName: string;
      rate: number;
      volume: number;
    }): Promise<TtsStatePayload> {
      return invokeDomain<TtsStatePayload>(
        "native",
        "TtsBatchStart",
        [JSON.stringify(options)],
        600_000,
      );
    },

    /** 停止批量执行 */
    async batchStop(): Promise<TtsStatePayload> {
      return invokeDomain<TtsStatePayload>("native", "TtsBatchStop");
    },
  },

  /**
   * ADB 工具（AdbToolPage）—— 设备管理 / 应用管理 / 文件传输 / 截屏 / logcat。
   * 编排在宿主 AdbSession（转录旧 AdbToolPageViewModel）；
   * 推送 `adb.state`（按钮态）/ `adb.output`（输出日志整段）/ `adb.logcat`（logcat 整段）。
   * "友情提示"类拦截以 `AdbWarning` 失败码返回（invokeDomain 抛错，message 即旧 toast 文案）。
   */
  adb: {
    /** 页面初始快照（状态 + 设备 + 已装应用 + 输出日志 + logcat） */
    async getSnapshot(): Promise<{
      adbPath: string;
      isOperationInProgress: boolean;
      isOpenLog: boolean;
      installRunning: boolean;
      connectButtonAppearance: string;
      /** 当前是否有设备正在录屏 */
      isScreenRecording?: boolean;
      /** 正在录屏的设备序列号；空串表示没有录屏 */
      screenRecordDeviceId?: string;
      devices: AdbDevicePayload[];
      installedApps: AdbApkPayload[];
      /** 输出日志（宿主只回词条键/参数或原文，文案由前端渲染） */
      logEntries: AdbLogEntryPayload[];
      logContent: string;
    }> {
      return invokeDomain("native", "AdbGetSnapshot");
    },

    /** 刷新设备列表（慢：adb devices + 逐设备详情） */
    async refreshDevices(): Promise<{ devices: AdbDevicePayload[] }> {
      return invokeDomain<{ devices: AdbDevicePayload[] }>(
        "native",
        "AdbRefreshDevices",
        undefined,
        180_000,
      );
    },

    /** 检查环境（Java/PlatformTools/Emulator/镜像/AVD 目录/模拟器） */
    async checkEnvironment(): Promise<AdbEnvCheckPayload> {
      return invokeDomain<AdbEnvCheckPayload>(
        "native",
        "AdbCheckEnvironment",
        undefined,
        300_000,
      );
    },

    /** 安装环境开关：首次 installing，再次 canceled；进度走 adb.output */
    async installEnvironment(): Promise<{
      installing?: boolean;
      canceled?: boolean;
    }> {
      return invokeDomain("native", "AdbInstallEnvironment", undefined, 60_000);
    },

    /** 启动设备（模拟器）；isTablet=页面级"平板启动"复选框；失败抛"没有启动成功" */
    async startDevice(
      deviceId: string,
      isTablet: boolean,
    ): Promise<{ device: AdbDevicePayload }> {
      return invokeDomain(
        "native",
        "AdbStartDevice",
        [JSON.stringify({ deviceId, isTablet })],
        300_000,
      );
    },

    /** 停止设备 */
    async stopDevice(deviceId: string): Promise<void> {
      await invokeDomain(
        "native",
        "AdbStopDevice",
        [JSON.stringify({ deviceId })],
        120_000,
      );
    },

    /** 启动 Scrcpy 投屏 */
    async scrcpy(deviceId: string): Promise<void> {
      await invokeDomain(
        "native",
        "AdbScrcpy",
        [JSON.stringify({ deviceId })],
        60_000,
      );
    },

    /** 重启设备 */
    async reboot(deviceId: string): Promise<void> {
      await invokeDomain(
        "native",
        "AdbReboot",
        [JSON.stringify({ deviceId })],
        60_000,
      );
    },

    /** 重启到 Recovery 模式 */
    async rebootRecovery(deviceId: string): Promise<void> {
      await invokeDomain(
        "native",
        "AdbRebootRecovery",
        [JSON.stringify({ deviceId })],
        60_000,
      );
    },

    /** 点亮/熄灭屏幕（on=true KEYCODE_POWER / on=false keyevent 26） */
    async inputKeyguard(deviceId: string, on: boolean): Promise<void> {
      await invokeDomain(
        "native",
        "AdbInputKeyguard",
        [JSON.stringify({ deviceId, on })],
        60_000,
      );
    },

    /** 连接或断开设备（按当前状态翻转；宿主完成后自动刷新设备列表） */
    async connect(deviceId: string): Promise<void> {
      await invokeDomain(
        "native",
        "AdbConnect",
        [JSON.stringify({ deviceId })],
        120_000,
      );
    },

    /** 查看/停止查看日志（开关式；内容走 adb.logcat 推送） */
    async toggleLog(deviceId: string): Promise<void> {
      await invokeDomain("native", "AdbToggleLog", [
        JSON.stringify({ deviceId }),
      ]);
    },

    /** 截取设备屏幕；成功返回 PNG base64 */
    async captureScreen(deviceId: string): Promise<{ base64: string }> {
      return invokeDomain<{ base64: string }>(
        "native",
        "AdbCaptureScreen",
        [JSON.stringify({ deviceId })],
        120_000,
      );
    },

    /** 执行 Shell 命令（输出进输出日志） */
    async executeShell(deviceId: string, command: string): Promise<void> {
      await invokeDomain(
        "native",
        "AdbExecuteShell",
        [JSON.stringify({ deviceId, command })],
        120_000,
      );
    },

    /** 推送文件到设备 */
    async push(
      deviceId: string,
      pcPath: string,
      phonePath: string,
    ): Promise<void> {
      await invokeDomain(
        "native",
        "AdbPush",
        [JSON.stringify({ deviceId, pcPath, phonePath })],
        600_000,
      );
    },

    /** 从设备拉取文件 */
    async pull(
      deviceId: string,
      pcPath: string,
      phonePath: string,
    ): Promise<void> {
      await invokeDomain(
        "native",
        "AdbPull",
        [JSON.stringify({ deviceId, pcPath, phonePath })],
        600_000,
      );
    },

    /** 刷新应用列表（逐包 aapt 解析，很慢） */
    async refreshApps(
      deviceId: string,
      showSystemApps: boolean,
    ): Promise<{ apps: AdbApkPayload[] }> {
      return invokeDomain<{ apps: AdbApkPayload[] }>(
        "native",
        "AdbRefreshApps",
        [JSON.stringify({ deviceId, showSystemApps })],
        600_000,
      );
    },

    /** 安装 APK（宿主先 kill-server，旧口径） */
    async installApk(
      deviceId: string,
      apkPath: string,
      reinstall: boolean,
    ): Promise<void> {
      await invokeDomain(
        "native",
        "AdbInstallApk",
        [JSON.stringify({ deviceId, apkPath, reinstall })],
        600_000,
      );
    },

    /**
     * 卸载应用。apkFileNameForLog：卸载日志打的"选择的 APK 文件名"，
     * 传所选 APK 路径的文件名即可（没有就传空串）。
     */
    async uninstallApk(
      deviceId: string,
      packageName: string,
      apkFileNameForLog = "",
    ): Promise<void> {
      await invokeDomain(
        "native",
        "AdbUninstallApk",
        [JSON.stringify({ deviceId, packageName, apkFileNameForLog })],
        300_000,
      );
    },

    /** 应用操作：start / stop / clear */
    async appAction(
      deviceId: string,
      packageName: string,
      action: "start" | "stop" | "clear",
    ): Promise<void> {
      await invokeDomain(
        "native",
        "AdbAppAction",
        [JSON.stringify({ deviceId, packageName, action })],
        300_000,
      );
    },

    /** 获取 ADB 版本信息（结果进输出日志） */
    async getVersion(): Promise<void> {
      await invokeDomain("native", "AdbGetVersion", undefined, 60_000);
    },

    /** 启动 ADB 服务（宿主完成后自动刷新设备列表） */
    async startServer(): Promise<void> {
      await invokeDomain("native", "AdbStartServer", undefined, 120_000);
    },

    /** 关闭 ADB 服务 */
    async killServer(): Promise<void> {
      await invokeDomain("native", "AdbKillServer", undefined, 60_000);
    },

    /** 发送单个系统按键（电源/音量/返回/主页/最近任务） */
    async inputKey(deviceId: string, keyCode: string): Promise<void> {
      await invokeDomain(
        "native",
        "AdbInputKey",
        [JSON.stringify({ deviceId, keyCode })],
        60_000,
      );
    },

    /** 开始录屏（timeLimitSeconds 由宿主钳制在 5-180 秒） */
    async startScreenRecord(
      deviceId: string,
      timeLimitSeconds = 180,
    ): Promise<void> {
      await invokeDomain(
        "native",
        "AdbStartScreenRecord",
        [JSON.stringify({ deviceId, timeLimitSeconds })],
        60_000,
      );
    },

    /** 停止录屏并拉取到电脑，返回录屏文件保存路径 */
    async stopScreenRecord(
      deviceId: string,
      savePath = "",
    ): Promise<AdbRecordStopPayload> {
      return invokeDomain<AdbRecordStopPayload>(
        "native",
        "AdbStopScreenRecord",
        [JSON.stringify({ deviceId, savePath })],
        300_000,
      );
    },

    /** 列出设备目录（文件管理页） */
    async listFiles(
      deviceId: string,
      path = "/sdcard",
    ): Promise<AdbFileListPayload> {
      return invokeDomain<AdbFileListPayload>(
        "native",
        "AdbListFiles",
        [JSON.stringify({ deviceId, path })],
        60_000,
      );
    },

    /** 在设备上新建目录 */
    async createFolder(deviceId: string, path: string): Promise<void> {
      await invokeDomain(
        "native",
        "AdbCreateFolder",
        [JSON.stringify({ deviceId, path })],
        60_000,
      );
    },

    /** 删除设备上的文件或目录 */
    async deletePath(deviceId: string, path: string): Promise<void> {
      await invokeDomain(
        "native",
        "AdbDeletePath",
        [JSON.stringify({ deviceId, path })],
        60_000,
      );
    },

    /** 重命名设备上的文件或目录 */
    async renamePath(
      deviceId: string,
      path: string,
      newPath: string,
    ): Promise<void> {
      await invokeDomain(
        "native",
        "AdbRenamePath",
        [JSON.stringify({ deviceId, path, newPath })],
        60_000,
      );
    },
  },

  /**
   * 「概览」页导航卡片（依旧走 `native` 域，README §6.60）
   * 卡片数据在远程 TiDB、组合键换算与全局热键注册在宿主，页面只负责画。
   */
  home: {
    /**
     * 取卡片墙数据（启用中的卡片，按主键序）。
     *
     * 一次往返给齐前端要画的全部东西（路由、字形码位、快捷键、热键注册状态）。
     */
    async cards(): Promise<HomeCardsResult> {
      return invokeDomain<HomeCardsResult>("native", "HomeCards");
    },

    /**
     * 描述一段快捷键 → 键名 / 文本 / 有效性。
     *
     * @param input 两种形态都吃：① 前端 `keydown` 上报的 `ShortcutKeyPress`；
     *              ② 库里 `Shortcut` 列的**原始 JSON 文本**（如
     *              `{"Win":false,"Ctrl":true,"Alt":false,"Shift":false,"Code":68,"Key":""}`）。
     *              宿主侧 `HotkeyCode.Parse` 大小写不敏感，两种写法同一条路径。
     */
    async describeShortcut(
      input: ShortcutKeyPress | string,
    ): Promise<HomeShortcutDescription> {
      return invokeDomain<HomeShortcutDescription>(
        "native",
        "HomeDescribeShortcut",
        [typeof input === "string" ? input : JSON.stringify(input)],
      );
    },

    /**
     * 保存某张卡片的快捷键（宿主做重复校验 + 只更新三列 + 重建全局热键）。
     *
     * 传 `{}` 表示清空该卡片的快捷键。
     */
    async setShortcut(
      id: number,
      press: ShortcutKeyPress | Record<string, never>,
    ): Promise<HomeSetShortcutResult> {
      return invokeDomain<HomeSetShortcutResult>("native", "HomeSetShortcut", [
        String(id),
        JSON.stringify(press),
      ]);
    },

    /**
     * 取**当前页**的收藏状态（页头星标画什么、点了做什么）。
     *
     * @param route 当前前端路由 path（如 `/utility/adb`）。
     * @param title 当前页标题（前端按 `route.meta.titleKey` 解析出的当前语言文案）
     *   —— 未迁移路由以路由路径为收藏键时用作卡片标题。
     *
     * 所有真实页面都返回 `known:true`；未迁移路由的收藏键是路由路径本身，
     * 标题取前端传入值。前端只对「常用」子菜单 / 概览 / 404 隐藏星标。
     */
    async pageState(route: string, title = ""): Promise<HomePageStateResult> {
      return invokeDomain<HomePageStateResult>("native", "HomePageState", [
        route,
        title,
      ]);
    },

    /**
     * 切换当前页的收藏（页头「加入收藏」按钮）。
     *
     * 已收藏 → 删行；未收藏 → 插入卡片行（`Status=true / IsFollow=true / Shortcut={}`）。
     * 已迁移页收藏键 = 旧页面类名；未迁移页收藏键 = 路由路径（标题用 `title`）。
     * 系统页（Node 组）会被宿主以 `SystemPage` 拒绝 —— 前端本就隐藏按钮。
     */
    async toggleFavorite(
      route: string,
      title = "",
    ): Promise<HomeToggleFavoriteResult> {
      return invokeDomain<HomeToggleFavoriteResult>(
        "native",
        "HomeToggleFavorite",
        [route, title],
      );
    },
  },

  /**
   * 截图标注（旧 ScreenCut 页，README §6.61）
   * 全屏覆盖层 / 冻结快照 / 按选区抓屏 / 剪贴板全在宿主；页面只负责发起与收结果。
   * 过程（框选 + 标注）耗时不可控 → 与 GIF 录制同一形态：发起立即返回，终态走
   * `screencut.done` 消息回推。
   */
  screenCut: {
    /** 开始一次截图会话（最小化宿主窗口 → 弹全屏覆盖层）。**不等待**用户完成 */
    async begin(): Promise<void> {
      await invokeDomain("native", "ScreenCutBegin", undefined, 30_000);
    },

    /** 取消当前会话（等同覆盖层上的 Esc / 右键 / 「退出」） */
    async cancel(): Promise<void> {
      await invokeDomain("native", "ScreenCutCancel", undefined, 15_000);
    },

    /** 查询会话是否活着（页面重挂时对齐） */
    async state(): Promise<ScreenCutStateResult> {
      return invokeDomain<ScreenCutStateResult>("native", "ScreenCutState");
    },

    /** 页面卸载时放弃会话（截图没有"必须让它跑完"的后台工作，直接收尾） */
    async reset(): Promise<void> {
      await invokeDomain("native", "ScreenCutReset", undefined, 15_000);
    },
  },

  /**
   * 媒体格式转换（旧 FFConverter 页）
   * 转码是「起 ffmpeg.exe 子进程 + 解析进度流 + 写本地文件 + 进程级并行」，
   * 全在宿主。一批文件可能转几分钟 → 同 GIF/截图：发起立即返回，逐行进度与终态
   * 走 `ffconverter.progress` / `ffconverter.done` 消息回推。
   */
  ffConverter: {
    /** 探测 ffmpeg.exe 是否可用（页面挂载时调；不可用则禁用「开始转换」） */
    async probe(): Promise<FFConverterProbeResult> {
      return invokeDomain<FFConverterProbeResult>("native", "FFConverterProbe");
    },

    /** 取支持的目标格式列表（页面下拉用） */
    async formats(): Promise<FFConverterFormatsResult> {
      return invokeDomain<FFConverterFormatsResult>(
        "native",
        "FFConverterFormats",
      );
    },

    /** 启动一批转换；校验失败会 reject（`HostCallError` 携带宿主 message 原文） */
    async start(input: FFConverterStartInput): Promise<FFConverterStartResult> {
      return invokeDomain<FFConverterStartResult>(
        "native",
        "FFConverterStart",
        [JSON.stringify(input)],
      );
    },

    /** 停止全部在跑的转换（被掐掉的任务会各回推一条 `ffconverter.done`） */
    async cancel(): Promise<void> {
      await invokeDomain("native", "FFConverterCancel", undefined, 15_000);
    },

    /** 页面卸载时掐掉所有进程 */
    async reset(): Promise<void> {
      await invokeDomain("native", "FFConverterReset", undefined, 15_000);
    },
  },

  /**
   * HTML 转视频（HtmlVideo 页）
   * 起独立无头浏览器 → CDP 逐帧收图 → ffmpeg 编码，全在宿主。
   * 录制是实时的（4 分钟内容就得跑 4 分钟），提交后逐行进度走
   * `htmlvideo.progress`、逐行终态走 `htmlvideo.done`。
   */
  htmlVideo: {
    /** 探测浏览器与 ffmpeg 环境（页面挂载时调；缺任一则禁用「开始全部」） */
    async probe(): Promise<HtmlVideoProbeResult> {
      return invokeDomain<HtmlVideoProbeResult>("native", "HtmlVideoProbe");
    },

    /** 提交一批任务；上一批还在跑时会 reject（携带 Busy 词条） */
    async start(input: HtmlVideoStartInput): Promise<HtmlVideoStartResult> {
      return invokeDomain<HtmlVideoStartResult>(
        "native",
        "HtmlVideoStart",
        [JSON.stringify(input)],
        60_000,
      );
    },

    /** 停止全部任务（被结束的任务会各回推一条 `htmlvideo.done`） */
    async cancel(): Promise<void> {
      await invokeDomain("native", "HtmlVideoCancel", undefined, 15_000);
    },

    /** 清空已结束的任务行 */
    async removeFinished(): Promise<void> {
      await invokeDomain("native", "HtmlVideoRemoveFinished", undefined, 15_000);
    },

    /** 页面卸载时掐掉所有进程 */
    async reset(): Promise<void> {
      await invokeDomain("native", "HtmlVideoReset", undefined, 15_000);
    },
  },

  /**
   * 字幕转语音（SubtitleTts 页）—— 解析 SRT → Edge TTS 逐句合成 → 实测时长 →
   * 超长句 atempo 变速 → 按起始时间拼接垫轨 → 编码成品，全在宿主。
   * 进度/终态走 `subtitletts.progress` / `subtitletts.done` 回推。
   */
  subtitleTts: {
    /** 启动一次转换（异步执行，立即返回预期输出路径；已有任务在跑会 reject） */
    async start(
      input: SubtitleTtsStartInput,
    ): Promise<SubtitleTtsStartResult> {
      return invokeDomain<SubtitleTtsStartResult>(
        "native",
        "SubtitleTtsStart",
        [JSON.stringify(input)],
        60_000,
      );
    },

    /** 取消当前任务（幂等） */
    async cancel(): Promise<{ canceled: boolean }> {
      return invokeDomain<{ canceled: boolean }>(
        "native",
        "SubtitleTtsCancel",
        undefined,
        15_000,
      );
    },
  },

  /**
   * 视频文案提取（VideoTranscript 页）
   * ffmpeg 抽音 + Whisper.net 进程内离线转写，全在宿主。长视频转几分钟 →
   * 发起立即返回，进度/终态走 `videoTranscript.progress` / `videoTranscript.done` 回推；
   * 模型下载同通道（taskId 为 `model:<id>`）。
   */
  videoTranscript: {
    /** 探测 ffmpeg 与模型落盘状态（页面挂载时调） */
    async probe(): Promise<VideoTranscriptProbeResult> {
      return invokeDomain<VideoTranscriptProbeResult>(
        "native",
        "VideoTranscriptProbe",
      );
    },

    /** 启动一次转写（校验失败 / 已有任务在跑会 reject） */
    async start(
      input: VideoTranscriptStartInput,
    ): Promise<VideoTranscriptStartResult> {
      return invokeDomain<VideoTranscriptStartResult>(
        "native",
        "VideoTranscriptStart",
        [JSON.stringify(input)],
      );
    },

    /** 下载（断点续传）一个 Whisper 模型；进度/完成走消息回推 */
    async downloadModel(modelId: string): Promise<{ started: boolean }> {
      return invokeDomain<{ started: boolean }>(
        "native",
        "VideoTranscriptDownloadModel",
        [JSON.stringify({ modelId })],
      );
    },

    /** 删除已下载的模型文件 */
    async deleteModel(modelId: string): Promise<{ deleted: boolean }> {
      return invokeDomain<{ deleted: boolean }>(
        "native",
        "VideoTranscriptDeleteModel",
        [JSON.stringify({ modelId })],
      );
    },

    /** 取消当前转写任务 */
    async cancel(): Promise<void> {
      await invokeDomain("native", "VideoTranscriptCancel", undefined, 15_000);
    },

    /** 页面卸载时取消并丢弃会话 */
    async reset(): Promise<void> {
      await invokeDomain("native", "VideoTranscriptReset", undefined, 15_000);
    },
  },

  /**
   * Word/PDF/图片互转 —— 宿主只承担 Word→PDF 渲染（LibreOffice headless），
   * 其余方向在页面内用 pdf.js / pdf-lib / docx 完成。
   */
  document: {
    /** 探测 LibreOffice 引擎（路径 + 版本） */
    async probe(): Promise<DocumentEngineDto> {
      return invokeDomain<DocumentEngineDto>("native", "DocumentProbe");
    },

    /** 把 Word 文档转成 PDF（单文件，阻塞到转换结束；取消走 stopWordToPdf） */
    async wordToPdf(inputPath: string, outputDir?: string): Promise<DocumentWordToPdfResult> {
      return invokeDomain<DocumentWordToPdfResult>(
        "native",
        "DocumentWordToPdf",
        [JSON.stringify({ inputPath, outputDir })],
        NO_TIMEOUT,
      );
    },

    /** 取消当前 Word→PDF 转换（杀 soffice 进程树） */
    async stopWordToPdf(): Promise<{ cancelled: boolean }> {
      return invokeDomain("native", "DocumentWordToPdfStop", [], 10_000);
    },
  },

  /**
   * 一键前端开发环境部署（旧 FrontEnvDev 页）
   * 建目录 / 装 pnpm / 配源 / 写机器级环境变量与系统 Path，全在宿主（都要管理员）。
   * 步骤耗时长且要逐行展示输出 → 发起立即返回，日志/进度/终态走
   * `frontenvdev.log` / `frontenvdev.progress` / `frontenvdev.done`。
   */
  frontEnvDev: {
    /** 取页面初始状态：固定盘、默认根、是否管理员、步骤列表 */
    async state(): Promise<FrontEnvDevStateResult> {
      return invokeDomain<FrontEnvDevStateResult>("native", "FrontEnvDevState");
    },

    /** 探测当前是否管理员 */
    async isAdmin(): Promise<FrontEnvDevIsAdminResult> {
      return invokeDomain<FrontEnvDevIsAdminResult>(
        "native",
        "FrontEnvDevIsAdmin",
      );
    },

    /** 启动部署；未勾选任何步骤 / 根目录为空会 reject */
    async start(input: FrontEnvDevStartInput): Promise<void> {
      await invokeDomain(
        "native",
        "FrontEnvDevStart",
        [JSON.stringify(input)],
        20_000,
      );
    },

    /** 取消进行中的部署 */
    async cancel(): Promise<void> {
      await invokeDomain("native", "FrontEnvDevCancel", undefined, 15_000);
    },

    /** 页面卸载时释放（等同取消） */
    async reset(): Promise<void> {
      await invokeDomain("native", "FrontEnvDevReset", undefined, 15_000);
    },
  },
};

/** 当前环境是否可用宿主桥接（以 shell 域为准） */
export function isHostAvailable(): boolean {
  return isDomainAvailable("shell");
}

// 便捷转发：调用方从本模块即可拿到通道能力与错误类型，无需再引 `@/api/bridge`
export {
  HostUnavailableError,
  HostTimeoutError,
  HostProtocolError,
  HostCallError,
  isDomainAvailable,
  onHostEvent,
  postToHost,
} from "@/api/bridge";

export type { HostInfo };

/* ============ Windows 服务 / 计划任务（NativeBridge.Services.cs） ============ */

export const winServices = {
  /** 列出全部 Windows 服务 */
  async list(): Promise<{ services: WinServiceItem[] }> {
    return invokeDomain("native", "ServiceList", [], 30_000);
  },

  /** 服务控制：start / stop / restart */
  async action(
    name: string,
    action: "start" | "stop" | "restart",
  ): Promise<WinActionOkResult> {
    return invokeDomain("native", "ServiceAction", [name, action], 60_000);
  },

  /** 修改服务的启动类型（auto / delayed-auto / manual / disabled） */
  async setStartMode(
    name: string,
    mode: WinServiceStartMode,
  ): Promise<WinActionOkResult & { startType?: string }> {
    return invokeDomain("native", "ServiceSetStartMode", [name, mode], 30_000);
  },

  /** 新建一个 Windows 服务 */
  async create(
    options: WinServiceCreateOptions,
  ): Promise<WinActionOkResult & { name?: string }> {
    return invokeDomain(
      "native",
      "ServiceCreate",
      [JSON.stringify(options)],
      30_000,
    );
  },

  /** 修改服务的显示名 / 描述 / 启动类型 */
  async update(options: {
    name: string;
    displayName?: string;
    description?: string;
    startMode?: WinServiceStartMode;
  }): Promise<WinActionOkResult & { startType?: string }> {
    return invokeDomain(
      "native",
      "ServiceUpdate",
      [JSON.stringify(options)],
      30_000,
    );
  },

  /** 删除一个 Windows 服务 */
  async remove(name: string): Promise<WinActionOkResult> {
    return invokeDomain("native", "ServiceDelete", [name], 30_000);
  },

  /** 列出全部计划任务（schtasks CSV） */
  async taskList(): Promise<{ tasks: WinTaskItem[] }> {
    return invokeDomain("native", "TaskList", [], 30_000);
  },

  /** 计划任务控制：run / end / enable / disable / delete */
  async taskAction(
    name: string,
    action: "run" | "end" | "enable" | "disable" | "delete",
  ): Promise<WinActionOkResult> {
    return invokeDomain("native", "TaskAction", [name, action], 30_000);
  },
};

/* ============ Whois 查询（NativeBridge.Whois.cs） ============ */

/** 查域名/IP 的 Whois 原文（宿主 TCP 43 直连，先问 IANA 拿权威服务器） */
export async function whoisQuery(query: string): Promise<WhoisResult> {
  return invokeDomain("native", "WhoisQuery", [query], 40_000);
}

/* ============ 网站压力测试（NativeBridge.Stress.cs） ============ */

export const stressTest = {
  /** 启动一轮压测（立即返回任务 ID） */
  async start(params: {
    url: string;
    method: string;
    concurrency: number;
    durationSeconds: number;
    timeoutMs: number;
    headers: string;
    body: string;
  }): Promise<{ taskId: string }> {
    return invokeDomain(
      "native",
      "StressStart",
      [
        params.url,
        params.method,
        String(params.concurrency),
        String(params.durationSeconds),
        String(params.timeoutMs),
        params.headers,
        params.body,
      ],
      30_000,
    );
  },

  /** 查询状态：运行中给快照，结束后给完整报告 */
  async status(taskId: string): Promise<{
    running: boolean;
    snapshot?: StressSnapshot;
    report?: StressReport | null;
  }> {
    return invokeDomain("native", "StressStatus", [taskId], 15_000);
  },

  /** 停止当前压测 */
  async stop(taskId: string): Promise<{ stopped: boolean; taskId: string }> {
    return invokeDomain("native", "StressStop", [taskId], 15_000);
  },
};

/* ============ SSH / SFTP（NativeBridge.Ssh.cs） ============ */

/** 数据库只读浏览（DatabaseBrowse 页）：宿主 SqlSugar + 只读闸门 */
export const dbBrowse = {
  /** 连接（自动识别类型并测试连通性） */
  connect(connectionString: string): Promise<{
    sessionId: string;
    databaseType: string;
    serverVersion: string;
    tableCount: number;
  }> {
    return invokeDomain(
      "native",
      "DbBrowseConnect",
      [connectionString],
      30_000,
    );
  },

  /** 断开连接。 */
  disconnect(sessionId: string): Promise<{ ok: boolean }> {
    return invokeDomain("native", "DbBrowseDisconnect", [sessionId]);
  },

  /** 返回数据表。 */
  tables(sessionId: string): Promise<{ tables: TableBrief[] }> {
    return invokeDomain("native", "DbBrowseTables", [sessionId], 60_000);
  },

  /** 返回列。 */
  columns(
    sessionId: string,
    table: string,
  ): Promise<{ table: string; columns: ColumnBrief[] }> {
    return invokeDomain(
      "native",
      "DbBrowseColumns",
      [sessionId, table],
      60_000,
    );
  },

  /** 查询。 */
  query(
    sessionId: string,
    sql: string,
    maxRows: number,
    allowWrite = false,
  ): Promise<DbQueryResult> {
    return invokeDomain(
      "native",
      "DbBrowseQuery",
      [sessionId, sql, String(maxRows), allowWrite ? "1" : "0"],
      120_000,
    );
  },

  /** 返回预览图。 */
  preview(
    sessionId: string,
    table: string,
    skip: number,
    take: number,
  ): Promise<{ sql: string; result: DbQueryResult }> {
    return invokeDomain(
      "native",
      "DbBrowsePreview",
      [sessionId, table, String(skip), String(take)],
      120_000,
    );
  },
};

export const ssh = {
  /** 建立连接（首次/指纹变化需先由用户确认再 forceTrust 重试） */
  async connect(params: {
    host: string;
    port: number;
    user: string;
    password: string;
    privateKeyPath: string;
    passphrase: string;
    trustNewHost: boolean;
    forceTrust: boolean;
  }): Promise<SshConnectResult> {
    return invokeDomain(
      "native",
      "SshConnect",
      [
        params.host,
        String(params.port),
        params.user,
        params.password,
        params.privateKeyPath,
        params.passphrase,
        String(params.trustNewHost),
        String(params.forceTrust),
      ],
      40_000,
    );
  },

  /** 打开交互终端 */
  async openShell(
    sessionId: string,
    columns: number,
    rows: number,
    terminalType = "xterm-256color",
  ): Promise<{ ok: boolean }> {
    return invokeDomain(
      "native",
      "SshOpenShell",
      [sessionId, String(columns), String(rows), terminalType],
      30_000,
    );
  },

  /** 读终端新输出（轮询） */
  async readShell(sessionId: string): Promise<{ data: string; seq: number }> {
    return invokeDomain("native", "SshReadShell", [sessionId], 15_000);
  },

  /** 写终端按键 */
  async writeShell(sessionId: string, data: string): Promise<{ ok: boolean }> {
    return invokeDomain("native", "SshWriteShell", [sessionId, data], 15_000);
  },

  /** 列远端目录 */
  async list(sessionId: string, path: string): Promise<SshListResult> {
    return invokeDomain("native", "SshList", [sessionId, path], 60_000);
  },

  /** 下载文件 */
  async download(
    sessionId: string,
    remotePath: string,
    localPath: string,
  ): Promise<SshTransferResult> {
    return invokeDomain(
      "native",
      "SshDownload",
      [sessionId, remotePath, localPath],
      1_800_000,
    );
  },

  /** 上传文件 */
  async upload(
    sessionId: string,
    localPath: string,
    remotePath: string,
  ): Promise<SshTransferResult> {
    return invokeDomain(
      "native",
      "SshUpload",
      [sessionId, localPath, remotePath],
      1_800_000,
    );
  },

  /** 删除文件或空目录 */
  async remove(
    sessionId: string,
    remotePath: string,
    isDirectory: boolean,
  ): Promise<{ ok: boolean }> {
    return invokeDomain(
      "native",
      "SshDelete",
      [sessionId, remotePath, String(isDirectory)],
      60_000,
    );
  },

  /** 新建目录 */
  async mkdir(sessionId: string, remotePath: string): Promise<{ ok: boolean }> {
    return invokeDomain("native", "SshMkdir", [sessionId, remotePath], 60_000);
  },

  /** 断开单个会话 */
  async disconnect(sessionId: string): Promise<{ ok: boolean }> {
    return invokeDomain("native", "SshDisconnect", [sessionId], 15_000);
  },

  /** 断开全部会话（页面卸载） */
  async disconnectAll(): Promise<{ ok: boolean }> {
    return invokeDomain("native", "SshDisconnectAll", [], 30_000);
  },

  /** 活动会话列表 */
  async sessions(): Promise<{ sessions: SshSessionInfo[] }> {
    return invokeDomain("native", "SshSessions", [], 15_000);
  },
};

/* ============ Vite 项目一键搭建（NativeBridge.ViteScaffold.cs，P8 #60） ============ */

export const viteScaffold = {
  /** 探测本机 Node 与可用包管理器（首次调用会起两三个短进程，放宽超时） */
  async detect(): Promise<ViteScaffoldEnvResult> {
    return invokeDomain("native", "ViteScaffoldDetect", [], 30_000);
  },

  /**
   * 启动搭建：参数校验在同步路径上，非法参数会 reject（带 messageKey）。
   * 成功返回 taskId，后续日志与终态经消息通道回推。
   */
  async start(request: ViteScaffoldRequestDto): Promise<ViteScaffoldStartedDto> {
    return invokeDomain(
      "native",
      "ViteScaffoldStart",
      [JSON.stringify(request)],
      20_000,
    );
  },

  /** 取消进行中的搭建（宿主会结束子进程树并回滚目录） */
  async cancel(): Promise<{ ok: boolean }> {
    return invokeDomain("native", "ViteScaffoldCancel", [], 15_000);
  },
};

/* ============ 外部依赖统一探测与安装引导（NativeBridge.Dependency.cs，B3 #12） ============ */

export const dependency = {
  /**
   * 探测依赖（可传 id 子集；不传 = 全量）。
   * 每个命中的依赖会起一个短版本命令（单条 8s 上限），子集探测控制在 30s 内。
   */
  async probe(ids?: string[]): Promise<DependencyProbeResultDto> {
    return invokeDomain(
      "native",
      "DependencyProbe",
      [ids && ids.length > 0 ? JSON.stringify(ids) : ""],
      60_000,
    );
  },

  /**
   * 发起 winget 一键安装：**必须由用户在引导弹窗里明确点击后才调用**。
   * 成功返回 taskId，日志与终态经消息通道回推（`dependency.log` / `dependency.done`）。
   */
  async install(id: string): Promise<DependencyStartedDto> {
    return invokeDomain("native", "DependencyInstall", [id], 20_000);
  },

  /** 取消进行中的安装（杀 winget 进程树；taskId 传空串 = 当前任务） */
  async installCancel(taskId = ""): Promise<{ ok: boolean }> {
    return invokeDomain("native", "DependencyInstallCancel", [taskId], 15_000);
  },

  /** 打开某依赖的官网下载页（默认浏览器） */
  async openDownload(id: string): Promise<{ ok: boolean }> {
    return invokeDomain("native", "DependencyOpenDownload", [id], 15_000);
  },
};

/* ============ Git 代码审查（NativeBridge.GitReview.cs，B4 #10） ============ */

export const gitReview = {
  /** 引导：已登记仓库 + 活动仓库（活动仓库存在时宿主会初始化会话与 watcher） */
  async bootstrap(): Promise<GitReviewBootstrapDto> {
    return invokeDomain("native", "GitReviewBootstrap", [], 30_000);
  },

  /** 登记并打开仓库（目录须为 git 仓库根或其子目录） */
  async addRepo(path: string): Promise<{ repoRoot: string; name: string }> {
    return invokeDomain("native", "GitReviewAddRepo", [path], 30_000);
  },

  /** 切换活动仓库 */
  async selectRepo(path: string): Promise<{ repoRoot: string }> {
    return invokeDomain("native", "GitReviewSelectRepo", [path], 30_000);
  },

  /** 移除已登记仓库（不删文件） */
  async removeRepo(path: string): Promise<{ removed: boolean }> {
    return invokeDomain("native", "GitReviewRemoveRepo", [path], 15_000);
  },

  /** 列出「HEAD → 工作区」未提交改动，并缓存为当前变更集 */
  async listChanges(): Promise<GitReviewListChangesDto> {
    return invokeDomain("native", "GitReviewListChanges", [], 120_000);
  },

  /** 列出全部已跟踪文件（「显示未改动文件」模式用） */
  async listAllFiles(): Promise<{ files: string[] }> {
    return invokeDomain("native", "GitReviewListAllFiles", [], 60_000);
  },

  /** 最近 50 条提交历史 */
  async listCommits(): Promise<{ commits: GitReviewCommitDto[] }> {
    return invokeDomain("native", "GitReviewListCommits", [], 30_000);
  },

  /** 查看某提交 → 工作区的变更集（提交历史模式） */
  async getCommitDiff(sha: string): Promise<{ changeSet: GitReviewChangeSetDto }> {
    return invokeDomain("native", "GitReviewGetCommitDiff", [sha], 120_000);
  },

  /** 取文件两侧内容（diff 与编辑共用） */
  async getFileContent(path: string): Promise<GitReviewFileContentDto> {
    return invokeDomain("native", "GitReviewGetFileContent", [path], 60_000);
  },

  /** 保存编辑（宿主按探测到的原编码写回，原子替换） */
  async saveFile(path: string, content: string): Promise<{ saved: boolean; encoding: string }> {
    return invokeDomain("native", "GitReviewSaveFile", [path, content], 30_000);
  },

  /** 删除变更条目对应的文件（目录递归；二次确认在前端） */
  async deleteFile(path: string): Promise<{ deleted: boolean }> {
    return invokeDomain("native", "GitReviewDeleteFile", [path], 15_000);
  },
};

/* ============ 视频直链解析（NativeBridge.Video.cs，B5 #8 方案 C） ============ */

export const video = {
  /** 解析视频链接全部可用直链（yt-dlp --dump-json，只读元数据不下载）；被取消返回 {canceled:true} */
  async parse(url: string, ytDlpPath?: string): Promise<VideoLinkInfoDto | VideoParseCanceledDto> {
    return invokeDomain<VideoLinkInfoDto | VideoParseCanceledDto>(
      "native",
      "VideoParse",
      [JSON.stringify({ url, ytDlpPath: ytDlpPath || null })],
      180_000,
    );
  },

  /** 停止当前解析（杀 yt-dlp 进程树） */
  async stop(): Promise<{ cancelled: boolean }> {
    return invokeDomain("native", "VideoParseStop", [], 10_000);
  },

  /**
   * 下载一条直链到「下载」目录（操作列「下载」）。发起立即返回，
   * 进度/终态走 `videoLink.downloadProgress` / `videoLink.downloadDone` 回推。
   */
  async download(input: VideoDownloadStartInput): Promise<VideoDownloadStartResult> {
    return invokeDomain<VideoDownloadStartResult>(
      "native",
      "VideoDownloadStart",
      [JSON.stringify(input)],
      20_000,
    );
  },

  /** 取消当前下载（.part 半成品保留，同一直链再点下载会续传） */
  async downloadStop(): Promise<{ cancelled: boolean }> {
    return invokeDomain("native", "VideoDownloadStop", [], 10_000);
  },
};

/* ============ 桌面日历挂件（NativeBridge.Widget.cs + Widgets/CalendarWidgetManager.cs） ============ */

/**
 * 桌面日历挂件：把日历钉在桌面上独立小窗里。
 *
 * 🔴 走的是 `native` 域（宿主侧挂在 NativeBridge 的 partial 文件里）：
 *    挂件本质是窗口级系统能力，与 `native.createWindow` 同级，
 *    单独开一个域只会让前端多一套"域是否可用"的探测分支。
 * 🔴 挂件界面是宿主侧纯 XAML（2026-11-14 起不再用 WebView2 渲染），
 *    档位与「启动时显示」既可在挂件右键菜单设置，也可由本模块从系统设置页设置。
 */
export const calendarWidget = {
  /** 显示挂件 */
  async show(): Promise<CalendarWidgetState> {
    return invokeDomain<CalendarWidgetState>("native", "CalendarWidgetShow");
  },

  /** 隐藏挂件（窗口保留，再次显示是瞬时的） */
  async hide(): Promise<CalendarWidgetState> {
    return invokeDomain<CalendarWidgetState>("native", "CalendarWidgetHide");
  },

  /** 切换显示状态（设置页「在桌面显示挂件」开关） */
  async toggle(): Promise<CalendarWidgetState> {
    return invokeDomain<CalendarWidgetState>("native", "CalendarWidgetToggle");
  },

  /** 读取当前状态（页面挂载 / 重新获得焦点时对齐开关态与档位） */
  async state(): Promise<CalendarWidgetState> {
    return invokeDomain<CalendarWidgetState>("native", "CalendarWidgetState");
  },

  /** 设置尺寸档位（紧凑 / 标准 / 完整）；挂件未显示时也会记住，下次显示生效 */
  async setPreset(preset: CalendarWidgetPreset): Promise<CalendarWidgetState> {
    return invokeDomain<CalendarWidgetState>("native", "CalendarWidgetSetPreset", [preset]);
  },

  /** 设置是否随宿主启动自动显示（默认关，需用户显式开启） */
  async setAutoShow(autoShow: boolean): Promise<CalendarWidgetState> {
    return invokeDomain<CalendarWidgetState>("native", "CalendarWidgetSetAutoShow", [
      autoShow ? "true" : "false",
    ]);
  },

  /** 设置挂件是否显示天气条（设置页开关与挂件右键菜单共用一个设置） */
  async setWeather(enabled: boolean): Promise<CalendarWidgetState> {
    return invokeDomain<CalendarWidgetState>("native", "CalendarWidgetSetWeather", [
      enabled ? "true" : "false",
    ]);
  },

  /**
   * 设置天气城市。
   *
   * 🔴 优先带经纬度（前端搜索结果自带准确坐标，宿主直接用，不再二次地理编码）；
   *    不带坐标时宿主才按城市名自行解析（可能命中同名村级点）。
   */
  async setWeatherCity(options: {
    city: string;
    latitude?: number;
    longitude?: number;
  }): Promise<CalendarWidgetState> {
    return invokeDomain<CalendarWidgetState>("native", "CalendarWidgetSetWeatherCity", [
      JSON.stringify(options),
    ]);
  },
};

/* ============ 灵动岛（NativeBridge.Island.cs + DynamicIsland/DynamicIslandManager.cs） ============ */

/**
 * 灵动岛：吸附在屏幕边缘的悬浮胶囊，悬停展开成场景卡片（音乐播放器为默认场景）。
 *
 * 🔴 走 `native` 域（与日历挂件同款口径）；岛本体是宿主侧纯 XAML 窗口，
 *    前端只控制 启用/吸附位置，并推送番茄钟状态与工具索引两个数据源。
 */
export const dynamicIsland = {
  /** 显示岛（需已启用） */
  async show(): Promise<DynamicIslandState> {
    return invokeDomain<DynamicIslandState>("native", "DynamicIslandShow");
  },

  /** 隐藏岛（窗口保留，再次显示是瞬时的） */
  async hide(): Promise<DynamicIslandState> {
    return invokeDomain<DynamicIslandState>("native", "DynamicIslandHide");
  },

  /** 切换显示状态 */
  async toggle(): Promise<DynamicIslandState> {
    return invokeDomain<DynamicIslandState>("native", "DynamicIslandToggle");
  },

  /** 读取当前状态（设置页挂载时对齐开关与吸附位置） */
  async state(): Promise<DynamicIslandState> {
    return invokeDomain<DynamicIslandState>("native", "DynamicIslandState");
  },

  /** 设置是否启用灵动岛（开启立即显示，关闭隐藏且不再自动恢复） */
  async setEnabled(enabled: boolean): Promise<DynamicIslandState> {
    return invokeDomain<DynamicIslandState>("native", "DynamicIslandSetEnabled", [
      enabled ? "true" : "false",
    ]);
  },

  /** 设置吸附位置（上/下/左/右；与岛内设置场景共用同一份偏好） */
  async setAnchor(anchor: DynamicIslandAnchor): Promise<DynamicIslandState> {
    return invokeDomain<DynamicIslandState>("native", "DynamicIslandSetAnchor", [anchor]);
  },

  /** 推送番茄钟状态（番茄页每秒推一次；卸载/停止时推 active=false） */
  async setPomodoro(state: DynamicIslandPomodoroInput): Promise<{ ok: boolean }> {
    return invokeDomain<{ ok: boolean }>("native", "DynamicIslandSetPomodoro", [
      JSON.stringify(state),
    ]);
  },

  /** 推送工具索引（快速搜索数据源；全量覆盖） */
  async setTools(tools: DynamicIslandToolEntry[]): Promise<{ ok: boolean; count: number }> {
    return invokeDomain<{ ok: boolean; count: number }>("native", "DynamicIslandSetTools", [
      JSON.stringify(tools),
    ]);
  },
};
