import type {
  FFmpegJobStatus,
  GifRecorderPhaseName,
  RecorderPhaseName,
} from "@/types/host";

/**
 * 桥接消息名常量
 * ----------------------------------------------------------------------------
 * 与 C# 侧 `Yuandl.DevTools/Bridge/WebMessages.cs` 一一对应，改动必须成对。
 *
 * ⚠️ 消息名是**字符串契约**：拼错不会编译报错，只会静默收不到 ——
 * 这是本方案里最容易踩、也最难排查的暗坑。
 */

export const HostMessageNames = {
  /** 前端上报：前端路由已变化。payload: `{ path }` */
  RouteChanged: "route.changed",
  /**
   * 前端请求：把随消息附带的拖拽文件解析为绝对路径。
   * payload: `{ requestId }`；文件本身走 `postMessageWithAdditionalObjects` 侧信道。
   */
  DropPathsRequest: "drop.paths.request",
  /**
   * 前端请求：打开 WebView2 开发者工具（F11 / F12 / Ctrl+Shift+I）。
   * 无负载。宿主侧只在 Debug 构建响应 —— Release 包不给终端用户开调试入口。
   * 🔴 为什么由前端转发：焦点在网页内容里时按键被 WebView2 子窗口吞掉，
   *    WPF 的 KeyDown/PreviewKeyDown 收不到，前端 keydown 是唯一必经之路。
   */
  DevToolsRequest: "devtools.request",
  /**
   * 前端请求：整页刷新（F5 / Ctrl+F5 / Ctrl+Shift+R / 右键「刷新页面」）。
   * 无负载。宿主侧清缓存后 `Reload()`，等价于硬刷新。
   * 🔴 为什么不直接 `location.reload()`：WebView2 有独立 HTTP 缓存，
   *    模块图失效（动态 import 404）时普通 reload 只会复现同一个坏状态。
   */
  ReloadRequest: "app.reload",
  /** 宿主回推：拖拽文件路径解析完成。payload: `{ requestId, paths[] }` */
  DropPathsResolved: "drop.paths",
  /** 宿主回推：路由已同步到原生导航。payload: `{ path, matched }` */
  RouteSynced: "route.synced",
  /** 宿主回推：全局热键被按下。payload: `{ name, display }` */
  HotkeyPressed: "hotkey.pressed",
  /**
   * 宿主回推：**导航卡片**的全局热键被按下。payload: `HomeHotkeyPayload`
   *
   * 与 `hotkey.pressed` 刻意分成两条：这条是「跳页」（带解析好的 `route`），
   * 那条只是「唤起窗口」。合并会让消费方必须做二次判定。
   */
  HomeHotkey: "home.hotkey",
  /** 宿主回推：截图会话终态（ScreenCut 页，§6.61）。payload: `ScreenCutDonePayload` */
  ScreenCutDone: "screencut.done",
  /** 宿主回推：发现新版本（启动自动检查命中，24h 节流）。payload: `UpdateAvailablePayload` */
  UpdateAvailable: "update.available",
  /** 宿主回推：FFConverter 日志一行。payload: `FFConverterLogPayload` */
  FFConverterLog: "ffconverter.log",
  /** 宿主回推：FFConverter 单任务进度快照。payload: `FFConverterProgressPayload` */
  FFConverterProgress: "ffconverter.progress",
  /** 宿主回推：FFConverter 单任务终态（完成/取消/失败）。payload: `FFConverterDonePayload` */
  FFConverterDone: "ffconverter.done",
  /** 宿主回推：一键环境部署日志一行。payload: `FrontEnvDevLogPayload` */
  FrontEnvDevLog: "frontenvdev.log",
  /** 宿主回推：一键环境部署进度。payload: `FrontEnvDevProgressPayload` */
  FrontEnvDevProgress: "frontenvdev.progress",
  /**
   * 宿主回推：一键环境部署终态。payload: `FrontEnvDevDonePayload`
   */
  FrontEnvDevDone: "frontenvdev.done",
  /**
   * 宿主回推：Vite 项目搭建日志一行。payload: `ViteScaffoldLogPayload`
   *
   * 两种来源：自家步骤带 `messageKey`（前端渲染词条），
   * 包管理器 / git 的原始输出带 `detail`（不翻译）。
   */
  ViteScaffoldLog: "vitescaffold.log",
  /** 宿主回推：Vite 项目搭建终态。payload: `ViteScaffoldDonePayload` */
  ViteScaffoldDone: "vitescaffold.done",
  /** 宿主回推：依赖安装日志一行（#12）。payload: `DependencyLogPayload` */
  DependencyLog: "dependency.log",
  /** 宿主回推：依赖安装终态（#12）。payload: `DependencyDonePayload` */
  DependencyDone: "dependency.done",
  /** 宿主回推：Git 代码审查的工作区变化（#10）。payload: `{ repoRoot, count }` */
  GitReviewTreeChanged: "gitreview.treeChanged",
  /** 宿主回推：Git 代码审查的 HEAD 变化（#10）。payload: `{ repoRoot, headSha }` */
  GitReviewHeadChanged: "gitreview.headChanged",
  /**
   * 前端上报：主题已切换。payload: `ThemeChangedPayload`
   *
   * 原生区域（标题栏 / 窗口按钮 / 骨架屏 / 错误兜底页）的画笔在 `App.xaml` 里，
   * 前端改 `data-yd-theme` 影响不到它们 —— 必须走这条消息请宿主一起换色。
   */
  ThemeChanged: "theme.changed",
  /** 宿主回推：窗口状态变化（最大化 / 还原 / 最小化）。payload: `{ isMaximized, state }` */
  WindowState: "window.state",
  /** 宿主回推：批量替换进度。payload: `{ taskId, progress, currentPath }` */
  TextReplaceProgress: "textreplace.progress",
  /** 宿主回推：批量替换完成。payload: `{ taskId, files, count, elapsedMs, canceled }` */
  TextReplaceDone: "textreplace.done",
  /** 宿主回推：ping 输出一行。payload: `{ taskId, line }` */
  PingOutput: "ping.output",
  /** 宿主回推：ping 完成。payload: `{ taskId, exitCode }` */
  PingDone: "ping.done",
  /** 宿主回推：注册表扫描到一个匹配。payload: `{ taskId, address, valueName, valueData }` */
  RegistryScanResult: "registryscan.result",
  /** 宿主回推：注册表扫描完成。payload: `{ taskId, count }` */
  RegistryScanDone: "registryscan.done",
  /** 宿主回推：文件搜索到一个匹配。payload: `{ taskId, isDirectory, fileName, filePath, fileSize, lastModified }` */
  FileSearchResult: "filesearch.result",
  /** 宿主回推：文件搜索完成。payload: `{ taskId, count }` */
  FileSearchDone: "filesearch.done",
  /** 宿主回推：垃圾清理进度。payload: `{ taskId, phase, status, message, messageKey, currentKey, currentIndex, total, percentage }` */
  JunkCleanerProgress: "junkcleaner.progress",
  /** 宿主回推：重复文件扫描进度。payload: `{ phase, currentDir, scannedFiles, candidates, groups, elapsedMs }` */
  DuplicateScanProgress: "duplicate.scan-progress",
  DiskUsageProgress: "diskusage.progress",
  /** 宿主回推：扫描到一个有结果的清理类别。payload: `{ taskId, index, name, size, details[] }` */
  JunkCleanerItem: "junkcleaner.item",
  /** 宿主回推：扫描/清理完成。payload: `{ taskId, phase, canceled, totalSize, successItems, failedItems, cancelledItems }` */
  JunkCleanerDone: "junkcleaner.done",
  /** 宿主回推：Socket 调试日志一行。payload: `{ source, level, message, time }` */
  SocketLog: "socket.log",
  /** 宿主回推：Socket 服务端开关状态。payload: `{ running, text }` */
  SocketServerState: "socket.server.state",
  /** 宿主回推：Socket 服务端客户端列表变化。payload: `{ clients: [{ connId, ip, port }] }` */
  SocketServerClients: "socket.server.clients",
  /** 宿主回推：Socket 客户端状态。payload: `{ on, text, connected, connId }` */
  SocketClientState: "socket.client.state",
  /** 宿主回推：MQTT 调试日志一行。payload: `{ source, level, message, time }` */
  MqttLog: "mqtt.log",
  /** 宿主回推：MQTT broker 开关状态。payload: `{ running, text }` */
  MqttServerState: "mqtt.server.state",
  /** 宿主回推：MQTT broker 已连接客户端列表。payload: `{ clients: [{ clientId, endpoint }] }` */
  MqttServerClients: "mqtt.server.clients",
  /** 宿主回推：MQTT 客户端状态。payload: `{ running, text }` */
  MqttClientState: "mqtt.client.state",
  /** 宿主回推：串口状态。payload: `{ open, portText, ports[], rxCount, txCount, paused }` */
  SerialState: "serial.state",
  /** 宿主回推：串口接收区文本。payload: `{ text, append }`（append=false 表示整体替换） */
  SerialRx: "serial.rx",
  /** 宿主回推：数据库同步进度。payload: `{ taskId, taskName, totalTables, completedTables, overallProgress, status, currentTableName, elapsedSeconds, estimatedRemainingSeconds, message, totalRows, syncedRows }` */
  DbSyncProgress: "dbsync.progress",
  /** 宿主回推：数据库同步任务结束。payload: `{ taskId, taskName, status, message, isComple }` */
  DbSyncCompleted: "dbsync.completed",
  /** 宿主回推：端口转发日志一行。payload: `{ id, message }`（时间戳前缀由页面拼） */
  PortProxyLog: "portproxy.log",
  /**
   * 宿主回推：一次 API 请求结束（含网络层失败与用户取消）。
   * payload: `ApiClientResponsePayload`
   */
  ApiClientResponse: "apiclient.response",
  /**
   * 宿主回推：WebSocket 会话事件（连接/收消息/断开/出错）。
   * payload: `ApiClientWsPayload`
   */
  ApiClientWs: "apiclient.ws",
  /**
   * 宿主回推：取色进行中，光标下的颜色变了。
   * payload: `ColorPickerColorPayload`（`done` 用同一形状）
   */
  ColorPickerColor: "colorpicker.color",
  /** 宿主回推：左键点选，取色完成。payload: `ColorPickerColorPayload` */
  ColorPickerDone: "colorpicker.done",
  /** 宿主回推：取色被取消（右键 / 宿主侧收尾）。无 payload */
  ColorPickerCancel: "colorpicker.cancel",
  /** 宿主回推：AI 助手流式对话的一段增量正文。payload: `ChatDeltaPayload` */
  ChatDelta: "chat.delta",
  /** 宿主回推：AI 助手一次流式对话结束（含错误与取消）。payload: `ChatDonePayload` */
  ChatDone: "chat.done",
  /** 宿主回推：AI 工具（审查/正则/诊断/SQL/解释）回复的一段增量。payload: `AiStreamPayload` */
  AiStream: "ai.stream",
  /** 宿主回推：AI 工具一次调用正常收尾（含取消）。payload: `AiDonePayload` */
  AiDone: "ai.done",
  /** 宿主回推：AI 工具一次调用失败。payload: `AiFailedPayload` */
  AiFailed: "ai.failed",
  /**
   * 宿主回推：摄像头实时预览的一帧。payload: `BarcodeCameraFramePayload`
   * （`base64` 是 **JPEG**，不是 PNG —— 预览帧走 JPEG 的理由见 C# `BarcodeImageCodec.ToJpegBase64`）。
   */
  BarcodeCameraFrame: "barcode.camera.frame",
  /**
   * 宿主回推：GIF 录制会话的状态变化。payload: `GifStatePayload`
   * （"框选了多大一块""开始录了""暂停了""录到第几帧"这些**过程**事实）
   */
  GifState: "gif.state",
  /**
   * 宿主回推：GIF 录制会话收尾（完成 / 取消 / 失败），**只发一次**。
   * payload: `GifDonePayload`
   */
  GifDone: "gif.done",
  /**
   * 宿主回推：屏幕录制会话的状态变化。payload: `RecorderStatePayload`
   * （"框选阶段""开始录了""暂停了""录了多久""选区多大"这些**过程**事实）
   */
  RecorderState: "recorder.state",
  /**
   * 宿主回推：屏幕录制会话收尾（完成 / 取消 / 失败），**只发一次**。
   * payload: `RecorderDonePayload`
   */
  RecorderDone: "recorder.done",
  /**
   * 宿主回推：键鼠回放进度。payload: `MouseKeyProgressPayload`
   *
   * 倒计时阶段每秒一条（`loop = 0`），正式回放阶段每轮开头一条（`remainSeconds = 0`）。
   * 属于**过程**通知，页面未挂载时丢弃无害。
   */
  MouseKeyProgress: "mousekey.progress",
  /**
   * 宿主回推：键鼠回放结束。payload: `MouseKeyDonePayload`
   *
   * 🔴 **只发一次**，且**用户主动取消时不发** —— 页面自己收掉"执行中"状态。
   */
  MouseKeyDone: "mousekey.done",
  /**
   * 宿主回推：键鼠录制「开始/停止」全局热键命中。payload: `MouseKeyHotkeyPayload`
   *
   * 录制时窗口已最小化，页面收不到按键 —— 这条消息是"录到一半停下来"的唯一通道。
   */
  MouseKeyHotkey: "mousekey.hotkey",
  /**
   * 宿主回推：音乐播放状态（播放中每秒一条 + 每次状态变化立即一条）。
   * payload: `MusicStatePayload`。小窗口与桌面歌词窗由会话直接驱动，不走本通道。
   */
  MusicState: "music.state",
  /**
   * 宿主回推：歌库变更（导入 / 云添加 / 收藏 / 删除）。
   * payload: `{ changed: true }`，页面收到后重拉 `music.library`。
   */
  MusicLibrary: "music.library",
  /**
   * 宿主回推：文本转语音合成/批量状态。
   * payload: `{ playing, batchRunning, progress }` —— 播放/批量按钮状态机 + 批量进度文案。
   */
  TtsState: "tts.state",
  /**
   * 宿主回推：ADB 页面状态（按钮/进度类字段）。
   * payload: `{ isOperationInProgress, isOpenLog, installRunning, adbPath, connectButtonAppearance }`
   */
  AdbState: "adb.state",
  /**
   * 宿主回推：ADB 输出日志**整段**（旧 VM 每次赋值 OutputLog，非增量）。
   * payload: `{ output }` —— 含时间戳前缀与 300 行截断。
   */
  AdbOutput: "adb.output",
  /**
   * 宿主回推：logcat 内容（最后 100 行整段）。
   * payload: `{ content }`
   */
  AdbLogcat: "adb.logcat",
} as const;

export type HostMessageName =
  (typeof HostMessageNames)[keyof typeof HostMessageNames];

/** `route.changed` 的负载 */
export interface RouteChangedPayload {
  path: string;
}

/** `drop.paths.request` 的负载 */
export interface DropPathsRequestPayload {
  /** 前端生成的请求 ID，宿主原样回填，用于把应答与请求配对 */
  requestId: string;
}

/** `theme.changed` 的负载 */
export interface ThemeChangedPayload {
  /** 生效主题名（`auto` 已被解析掉，不会出现在这里） */
  theme: "light" | "dark" | "custom" | "jinqiu";
}

/** `window.state` 的负载 */
export interface WindowStatePayload {
  /** 是否已最大化（决定标题栏画「最大化」还是「还原」字形） */
  isMaximized: boolean;
  /** WPF 的 WindowState 枚举名：`Normal` / `Minimized` / `Maximized` */
  state: string;
}

/** `drop.paths` 的负载 */
export interface DropPathsResolvedPayload {
  /** 与请求一一对应的 ID */
  requestId: string;
  /** 拖入文件的绝对路径；为空表示宿主拿不到（运行时过旧 / 非文件拖拽） */
  paths: string[];
}

/** `route.synced` 的负载 */
export interface RouteSyncedPayload {
  path: string;
}

/** `hotkey.pressed` 的负载 */
export interface HotkeyPressedPayload {
  /** 用途标识，如 `activate-window` */
  name: string;
  /** 展示文本，如 `Ctrl + Alt + Y` */
  display: string;
}

/** `update.available` 的负载 —— 宿主发现新版本 */
export interface UpdateAvailablePayload {
  /** 最新版本号（不带 v 前缀，如 `0.1.37`） */
  version: string;
  /** Gitee Release 页地址 */
  url: string;
  /** Release 描述节选（已截断的纯文本，可直接展示） */
  notes: string;
  /** 附件（zip 绿色包）直链；没有附件时为空串 */
  downloadUrl: string;
}

/** `home.hotkey` 的负载 —— 导航卡片热键被按下 */
export interface HomeHotkeyPayload {
  /** 卡片主键（`NavigationCard.Id`） */
  id: number;
  /** 旧页面类名（`NavigationCard.Name`），对账用 */
  name: string;
  /** 卡片标题的**词条 key**（如 `pages.routeTitles.utilityAdb`），文案归前端解析 */
  titleKey?: string | null;
  /** 已解析好的前端路由；宿主**只会为有落点的页注册热键**，故实际非空 */
  route: string | null;
  /** 组合键展示文本，如 `Ctrl + D` */
  display: string;
}

/** `screencut.done` 的负载 —— 截图会话终态（字段说明见 C# `ScreenCutResult`） */
export interface ScreenCutDonePayload {
  canceled: boolean;
  /** 「保存」按钮的落盘路径；非保存路径为空串 */
  savedPath: string;
  /** 成品 PNG Base64；取消 / 落盘时为空串 */
  base64: string;
  width: number;
  height: number;
  clipboardCopied: boolean;
  /** 提示文案词条键后缀（页面拼 `pages.screenCut.<key>`；宿主只回标识） */
  noticeKey?: string | null;
  noticeParams?: Record<string, unknown> | null;
}

/** `ffconverter.log` 的负载 —— 转换日志一行（`taskId` 为空表示会话级日志） */
export interface FFConverterLogPayload {
  taskId: string | null;
  /** 宿主自产日志的词条键；为空表示原始工具输出（见 `detail`） */
  messageKey?: string | null;
  messageParams?: Record<string, string | number> | null;
  /** 原始输出（ffmpeg stderr 等，属数据） */
  detail?: string | null;
}

/** `ffconverter.progress` 的负载 —— 单任务进度快照 */
export interface FFConverterProgressPayload {
  taskId: string;
  /** `Pending` / `Running` / `Completed` / `Canceled` / `Failed` */
  status: FFmpegJobStatus;
  /** 0-100 */
  progress: number;
  /** 源媒体总时长文本，如 `00:01:23` */
  totalDuration: string;
  fps: string;
  frame: string;
  bitrate: string;
  outputSizeBytes: number;
  error: string;
}

/** `ffconverter.done` 的负载 —— 单任务终态 */
export interface FFConverterDonePayload {
  taskId: string;
  status: FFmpegJobStatus;
  error: string;
  progress: number;
  outputSizeBytes: number;
  /** 输出文件绝对路径 */
  outputPath: string;
}

/** `frontenvdev.log` 的负载 */
export interface FrontEnvDevLogPayload {
  /** 模板日志的词条键（有它时按当前语言渲染） */
  messageKey?: string;
  /** 词条占位符参数（`stepId` 由前端换成步骤名） */
  messageParams?: Record<string, string>;
  /** 工具原始输出（豁免翻译，原样展示） */
  detail?: string;
}

/** `frontenvdev.progress` 的负载 */
export interface FrontEnvDevProgressPayload {
  /** 0-100（新版按步骤权重加权） */
  percent: number;
  /** 当前步骤 Id（受控标识符，文案由前端词条渲染） */
  stepId: string;
  /** 当前步骤序号（1 起） */
  stepIndex: number;
  /** 步骤总数 */
  stepTotal: number;
}

/** `frontenvdev.done` 的负载 */
export interface FrontEnvDevDonePayload {
  success: boolean;
  canceled: boolean;
  /** 失败原因词条键（成功/取消时为空） */
  messageKey?: string | null;
  /** 失败原因词条参数 */
  messageParams?: Record<string, string> | null;
}

/** `textreplace.progress` 的负载 */
export interface TextReplaceProgressPayload {
  taskId: string;
  /** 0-100 */
  progress: number;
  /** 当前正在处理的文件夹 */
  currentPath: string;
}

/** `textreplace.done` 的负载 */
export interface TextReplaceDonePayload {
  taskId: string;
  files: string[];
  count: number;
  elapsedMs: number;
  canceled: boolean;
}

/** `ping.output` 的负载 */
export interface PingOutputPayload {
  taskId: string;
  line: string;
}

/** `ping.done` 的负载 */
export interface PingDonePayload {
  taskId: string;
  exitCode: number;
  /** 是否被「停止」中断（true = 被提前杀掉，不是自然跑完） */
  cancelled?: boolean;
}

/** `registryscan.result` 的负载 */
export interface RegistryScanResultPayload {
  taskId: string;
  address: string;
  valueName: string;
  valueData: string;
}

/** `registryscan.done` 的负载 */
export interface RegistryScanDonePayload {
  taskId: string;
  count: number;
  /** 是否被「停止」中断（true = 提前结束，count 为已扫到的部分结果） */
  cancelled?: boolean;
}

/** `filesearch.result` 的负载 */
export interface FileSearchResultPayload {
  taskId: string;
  isDirectory: boolean;
  fileName: string;
  filePath: string;
  fileSize: string;
  lastModified: string;
}

/** `filesearch.done` 的负载 */
export interface FileSearchDonePayload {
  taskId: string;
  count: number;
}

/** `junkcleaner.progress` 的负载 */
export interface JunkCleanerProgressPayload {
  taskId: string;
  /** `scan` 扫描阶段 / `clean` 清理阶段 */
  phase: "scan" | "clean";
  /** C# `CleanupStatus` 名称：Scanning/Completed/Failed/Cleaning… */
  status: string;
  /** 宿主兜底文案（宿主已不产生界面文案，通常为空；仅词条缺失时兜底） */
  message: string;
  /** 日志词条完整路径（如 `pages.junkCleaner.log.scanDone`） */
  messageKey?: string;
  /** 模板的原始细节（如异常信息），前端直接填入 `{detail}`，不翻译 */
  detail?: string;
  /** 当前类别的稳定标识（用于查词条） */
  currentKey?: string;
  /** 当前类别的明细项数 */
  itemCount?: number;
  /** 当前类别的体积（字节） */
  sizeBytes?: number;
  /** 本次实际删除成功的明细数量（仅 `clean` 阶段） */
  deletedCount?: number;
  /** 本次删除失败的明细数量（失败项仍留在列表里，前端标红） */
  failedCount?: number;
  /** 本次实际释放的字节数（只含成功项，仅 `clean` 阶段） */
  freedBytes?: number;
  /** 失败明细（路径 + 原因原文），前端在结果表中标红展示 */
  failures?: Array<{ fullPath: string; detail: string }>;
  /** 注册表清理的 .reg 备份目录（文件清理为空串） */
  backupPath?: string;
  currentIndex: number;
  total: number;
  /** 0-100 */
  percentage: number;
}

/** `junkcleaner.item` 的负载 */
export interface JunkCleanerItemPayload {
  taskId: string;
  /** 类别在完整清单中的下标；-1 表示宿主侧已定位不到 */
  index: number;
  /** 稳定标识（英文 camelCase）——前端按它查词条 */
  key?: string;
  /** 分组标识（`browser`/`dev`/`app`/`report`/`cache`/`misc`/`registry`） */
  group?: string;
  size: number;
  details: Array<{
    name: string;
    /** 名称词条键（特殊项）；有它时前端优先渲染词条 */
    nameKey?: string | null;
    fullPath: string;
    size: number;
    itemType: string;
    fileType: string;
  }>;
}

/** `junkcleaner.done` 的负载 */
export interface JunkCleanerDonePayload {
  taskId: string;
  phase: "scan" | "clean";
  canceled: boolean;
  totalSize: number;
  successItems: number;
  failedItems: number;
  cancelledItems: number;
}

/** 日志级别：`info` 普通输出（白色）/ `error` 错误输出（红色） */
export type DebugLogLevel = "info" | "error";

/** 日志来源：`server` 服务端（broker）/ `client` 客户端 */
export type DebugLogSource = "server" | "client";

/** `socket.log` / `mqtt.log` 的负载 */
export interface DebugLogPayload {
  source: DebugLogSource;
  level: DebugLogLevel;
  /** 正文；可能含换行（多行块） */
  message: string;
  /** 词条键（宿主有限模板走 key + 参数；无键时原样显示 message） */
  messageKey?: string;
  /** 词条插值参数（键与词条占位符一致） */
  messageParams?: Record<string, unknown>;
  /** 时间戳格式 `HH:mm:ss`；渲染为 `{time} > {message}` */
  time: string;
}

/** `socket.server.state` 的负载 */
export interface SocketServerStatePayload {
  running: boolean;
}

/** `socket.server.clients` 的负载 */
export interface SocketServerClientsPayload {
  clients: Array<{ connId: string; ip: string; port: number }>;
}

/** `socket.client.state` 的负载 */
export interface SocketClientStatePayload {
  /** 按钮是否处于开启态 */
  on: boolean;
  /** 底层 socket 是否真的已连接（连接中为 false） */
  connected: boolean;
  connId?: string;
}

/** `mqtt.server.state` 的负载 */
export interface MqttServerStatePayload {
  running: boolean;
}

/** `mqtt.server.clients` 的负载 */
export interface MqttServerClientsPayload {
  clients: Array<{ clientId: string; endpoint: string }>;
}

/** `mqtt.client.state` 的负载 */
export interface MqttClientStatePayload {
  running: boolean;
}

/** `serial.state` 的负载 */
export interface SerialStatePayload {
  /** 串口是否已打开 */
  open: boolean;
  /** 串口状态文本 `{PortName},{BaudRate},{Parity},{DataBits},{StopBits}`；未打开时为空串 */
  portText: string;
  /** 当前可用串口名（宿主侧 `GetPortNames()` 后 `Array.Sort`，字典序） */
  ports: string[];
  /** 累计接收字节数 */
  rxCount: number;
  /** 累计发送字节数 */
  txCount: number;
  /** 是否暂停显示 */
  paused: boolean;
}

/** `serial.rx` 的负载 */
export interface SerialRxPayload {
  /**
   * 接收区文本。
   *
   * `append === true` 时是**一段追加内容**（已含时间戳前缀与结尾换行）；
   * `append === false` 时是**完整缓冲**，用于十六进制切换 / 取消暂停后的整体替换。
   */
  text: string;
  append: boolean;
}

/** `dbsync.progress` 的负载（C# `SyncTaskProgress`） */
export interface DbSyncProgressPayload {
  /** 宿主分配的任务 ID */
  taskId: number;
  taskName: string;
  totalTables: number;
  completedTables: number;
  /** 0-100 */
  overallProgress: number;
  /** 与 C# `SyncStatusEnum` 数值一致：0 等待 / 1 同步中 / 2 完成 / 3 失败 / 4 已取消 */
  status: number;
  currentTableName?: string;
  elapsedSeconds: number;
  estimatedRemainingSeconds: number;
  /** 仅异常原文（模板化文案走 `messageKey`） */
  message: string;
  /** 界面文案词条 key：`pages.databaseSync.progress.*` */
  messageKey?: string | null;
  messageParams?: Record<string, string> | null;
  totalRows: number;
  syncedRows: number;
}

/** `dbsync.completed` 的负载（C# `SyncEventArgs`） */
export interface DbSyncCompletedPayload {
  taskId: number;
  taskName: string;
  /** 与 C# `SyncStatusEnum` 数值一致 */
  status: number;
  /** 仅异常原文（模板化文案走 `messageKey`） */
  message: string;
  /** 界面文案词条 key：`pages.databaseSync.progress.*` */
  messageKey?: string | null;
  messageParams?: Record<string, string> | null;
  /**
   * 是否为"整个任务结束"。
   *
   * 一轮同步结束推一次（`false`，带该轮最终状态），
   * 整个任务（含定时循环）退出时再推一次（`true`）。
   * 字段名沿用了 C# 侧的拼写 `IsComple`。
   */
  isComple: boolean;
}

/**
 * `portproxy.log` 的负载。
 *
 * 宿主只回「规则 ID + 词条键/参数」，时间戳前缀（
 * `[HH:mm:ss.fff] [id] `）属展示格式，由页面拼。
 */
export interface PortProxyLogPayload {
  /** 规则主键 */
  id: number;
  /** 原始正文（异常原文等数据；有词条时仅作兜底） */
  message: string;
  /** 词条键（宿主有限模板走 key + 参数；无键时原样显示 message） */
  messageKey?: string;
  /** 词条插值参数（值可能是另一条词条的键，如传输方向） */
  messageParams?: Record<string, string>;
}

/**
 * `apiclient.response` 的负载。
 *
 * 宿主把「网络层失败」也当作一种正常结论回推（`response.ok === false` 且带 `errorCode`），
 * 因此页面只需处理这一条分支即可同时呈现成功、失败与取消三种结果。
 */
export interface ApiClientResponsePayload {
  taskId: string;
  /** 宿主侧 `ApiHttpResult`（字段与 `Yuandl.DevTools/Services/Http/ApiClientModels.cs` 一一对应） */
  response: import("@/types/host").ApiHttpResponse;
}

/**
 * `apiclient.ws` 的负载。
 *
 * WebSocket 是长连接，没有「一次调用回一个结果」的语义 —— 连接、收消息、断开、出错
 * 全走这一条消息，页面按 `kind` 分派（与 Socket / MQTT 页的日志回推同一思路）。
 */
export interface ApiClientWsPayload {
  sessionId: string;
  /** `open` 已连接 / `message` 收到消息 / `close` 已关闭或对端关闭 / `error` 出错 */
  kind: "open" | "message" | "close" | "error";
  /**
   * 数据文本：`message` 时是消息正文（二进制帧为 Base64），
   * `error` 时是异常原文；界面文案走 `messageKey`，此处可为空。
   */
  text?: string | null;
  /** 界面文案词条键（宿主只回 key + 参数，文案归前端） */
  messageKey?: string | null;
  /** 词条命名参数（如 `{ detail }`） */
  messageParams?: Record<string, unknown> | null;
  /** 累计发送条数 */
  sent: number;
  /** 累计接收条数 */
  received: number;
  /** `message` 时携带 `{ binary, length }` */
  extra?: { binary: boolean; length: number } | null;
}

/**
 * `colorpicker.color` / `colorpicker.done` 的负载。
 *
 * 就是"哪一个像素"这一个事实：32 位 ARGB（屏幕采样，`a` 恒为 255）
 * 加上物理屏幕坐标。文本表示（HEX / 色名）不在这里 —— 由前端算，
 * 见 `utils/colorFormats.ts`。
 */
export interface ColorPickerColorPayload {
  a: number;
  r: number;
  g: number;
  b: number;
  /** 物理屏幕像素 X（多屏可为负） */
  x: number;
  /** 物理屏幕像素 Y */
  y: number;
}

/**
 * `chat.delta` 的负载（C# `ChatDeltaPayload`）。
 *
 * 宿主已过滤空帧（`content` 不会为空串），且**一帧一条消息** ——
 * 页面直接追加即可，不必自己去重。
 */
export interface ChatDeltaPayload {
  /** 任务 Id（与 `chat.done` 配对，用于丢弃迟到的增量） */
  taskId: string;
  /** 本次增量正文 */
  content: string;
}

/**
 * `chat.done` 的负载（C# `ChatDonePayload`）。
 *
 * 三个标志位决定「正文要不要被覆盖」与「角色要不要改成 system」：
 * - `errorMessage` 非空 → **整段替换**已流出的正文；
 * - `failed` → 角色改成 `system`；
 * - `canceled` 只用于提示，不额外改变落库内容。
 *
 * 🔴 `canceled` 与 `failed` **不等价**：用户点「停止」大多是"循环条件退出"（不抛异常）那条路径，
 * 此时 `failed === false`、角色保持 `assistant`，只有真异常（畸形帧 / 网络中断）才落到 `system`。
 */
export interface ChatDonePayload {
  taskId: string;
  /** 是否被用户取消（「停止」按钮） */
  canceled: boolean;
  /** 是否发生了**异常**（**不含**用户主动停止） */
  failed: boolean;
  /** 平台返回的错误原文（旧 `IChatAIProvider.ErrorMsg`）；空串表示这一轮没有协议级错误 */
  errorMessage: string;
}

/**
 * `ai.stream` 的负载（C# `AiStreamPayload`）。
 *
 * 与 `chat.delta` 分开：这里拼的是一份**待解析的 JSON**，结束时的处理完全不同。
 */
export interface AiStreamPayload {
  /** 任务 Id（与 `ai.done` / `ai.failed` 配对，用于丢弃迟到的增量） */
  taskId: string;
  /** 本次增量正文 */
  content: string;
}

/**
 * `ai.done` 的负载（C# `AiDonePayload`）。
 *
 * 🔴 `content` 是**宿主累积的完整正文**，页面以它为准做解析与渲染（不是自己拼增量）。
 * `canceled` 时同样带已流出的部分 —— 取消不算失败。
 */
export interface AiDonePayload {
  taskId: string;
  /** 是否被用户取消（「停止」按钮） */
  canceled: boolean;
  /** 完整正文（模型原始输出，通常是 JSON 字符串） */
  content: string;
  /** 耗时（毫秒） */
  elapsedMs: number;
  /** 输入是否因超过软上限被截断 */
  truncated: boolean;
  /** 送进模型的字符数（提示词 + 历史 + 输入） */
  promptChars: number;
}

/**
 * `ai.failed` 的负载（C# `AiFailedPayload`）。
 *
 * 宿主只给稳定码 + 词条键，文案由前端按当前语言渲染；`detail` 是上游原文（属数据）。
 */
export interface AiFailedPayload {
  taskId: string;
  /** `ai.notConfigured` / `ai.rateLimited` / `ai.contentTooLong` / `ai.upstreamError` / `ai.invalidPayload` */
  code: string;
  /** 该码对应的词条键 */
  messageKey: string;
  /** 上游错误原文或本地说明，可能为空 */
  detail: string;
}

/**
 * `barcode.camera.frame` 的负载（C# `CameraFramePayload`）。
 *
 * 约 5 fps（帧间隔 200 ms）。
 * 页面直接拼成 `data:image/jpeg;base64,…` 塞进 `<img>` 即可。
 */
export interface BarcodeCameraFramePayload {
  /** **JPEG** 的 Base64（预览专用；生成/识别/落盘仍是 PNG） */
  base64: string;
  width: number;
  height: number;
}

/**
 * `gif.state` 的负载（C# `GifRecorderSnapshot`）。
 *
 * 宿主在阶段切换时立即推、录制中每 500ms 再刷一次计时。
 * 页面不在前台时丢掉无害 —— 重新挂载时用 `hostApi.gif.state()` 对齐。
 */
export interface GifStatePayload {
  /** 会话是否还没收尾（选区内 / 录制中 / 暂停中） */
  active: boolean;
  phase: GifRecorderPhaseName;
  /** 已写入帧数（还没开录时为 0） */
  frameCount: number;
  /** 会话已进行时长（含暂停，秒） */
  elapsedSeconds: number;
  /** 录制区域宽度（物理像素） */
  regionWidth: number;
  /** 录制区域高度（物理像素） */
  regionHeight: number;
}

/**
 * `gif.done` 的负载（C# `GifRecorderResult`）——**只发一次的终态**。
 *
 * 🔴 `canceled === true` 时 `filePath` 是空串：宿主已经把半成品删掉了，
 * 页面不要拿上次的路径去读图（会得到"文件不存在"，而不是干净的空状态）。
 */
export interface GifDonePayload {
  canceled: boolean;
  /** 成品 GIF 的绝对路径；取消时为空串 */
  filePath: string;
  fileName: string;
  frameCount: number;
  sizeBytes: number;
  /** 录制区域宽度（物理像素） */
  width: number;
  /** 录制区域高度（物理像素） */
  height: number;
  /** GIF 自身的总时长（各帧延迟之和，毫秒）—— 不含暂停 */
  durationMs: number;
  /** 失败原文（异常 / 工具输出）；空串表示成功或正常取消 */
  error: string;
  /** 失败原因词条键（有它时按当前语言渲染） */
  errorKey?: string;
  /** 失败原因词条参数 */
  errorParams?: Record<string, string> | null;
}

/**
 * `recorder.state` 的负载（C# `RecorderStateSnapshot`）。
 *
 * 宿主在阶段切换时立即推。页面不在前台时丢掉无害 —— 重新挂载时用
 * `hostApi.recorder.state()` 对齐。
 *
 * 🔴 与 GIF 的区别：录屏在**框选阶段**就已经有会话（`phase: 'selecting'`），
 * 此时 `regionWidth/Height` 还是 0（用户还没画完），别据此判断"没在录"。
 */
export interface RecorderStatePayload {
  /** 会话是否还没收尾（选区内 / 启动中 / 录制中 / 暂停中） */
  active: boolean;
  phase: RecorderPhaseName;
  /** 会话已进行时长（含暂停，秒） */
  elapsedSeconds: number;
  /** 录制区域宽度（物理像素）；框选阶段为 0 */
  regionWidth: number;
  /** 录制区域高度（物理像素）；框选阶段为 0 */
  regionHeight: number;
  /** 目标显示器序号；还没选定时为 -1 */
  displayIndex: number;
  /** 输出文件路径（就是用户配的保存路径） */
  outputPath?: string;
}

/**
 * `recorder.done` 的负载（C# `RecorderResult`）——**只发一次的终态**。
 *
 * 🔴 `canceled === true` 时 `savedPath` 是空串：宿主已经把半成品删掉了，
 * 页面不要拿上次的路径去播放（会得到"文件不存在"，而不是干净的空状态）。
 */
export interface RecorderDonePayload {
  canceled: boolean;
  /** 成品 MP4 的绝对路径；取消或失败时为空串 */
  savedPath: string;
  /** 失败原因；`null` 表示成功或正常取消（C# 侧 null 不序列化 → 键可能整个缺失） */
  error?: string | null;
  /** 录制区域（物理像素，虚拟桌面坐标系） */
  region: {
    x: number;
    y: number;
    width: number;
    height: number;
  };
  /** 目标显示器序号 */
  displayIndex: number;
}

/**
 * `mousekey.progress` 的负载（C# 匿名对象）—— 回放**过程**。
 */
export interface MouseKeyProgressPayload {
  /** 倒计时剩余秒数；已进入正式回放时为 0 */
  remainSeconds: number;
  /** 当前第几轮（从 1 起）；倒计时阶段为 0 */
  loop: number;
}

/**
 * `mousekey.done` 的负载（C# 匿名对象）—— **只发一次的终态**。
 *
 * 🔴 用户主动取消时**不发**这条（取消是常态路径，
 * `OperationCanceledException` 就地吞掉）。页面自己收掉"执行中"状态。
 */
export interface MouseKeyDonePayload {
  ok: boolean;
  /** 失败原因；成功时为 `null`（C# 侧 null 不序列化 → 键可能整个缺失） */
  message?: string | null;
}

/**
 * `mousekey.hotkey` 的负载（C# 匿名对象）—— 录制「开始/停止」全局热键命中。
 */
export interface MouseKeyHotkeyPayload {
  /** 命中的动作：`start` / `stop`（对应 `Keyboard_Info.ActionType`） */
  action: string;
  /** 组合键展示文本，如 `Win + Alt + F2` */
  display: string;
}

/**
 * `recorder.state` 的默认值块（C# 匿名对象 `defaults`）—— 25 项配置的初始值。
 *
 * 随 `RecorderDevicesPayload` 一起一次往返给齐。
 */
export interface RecorderDefaultsPayload {
  saveFilePath: string;
  logFilePath: string;
  framerate: number;
  bitrate: number;
  isFragmentedMp4Enabled: boolean;
  isFixedFramerate: boolean;
  isOutScreen1080P: boolean;
  isAudioEnabled: boolean;
  isInputDeviceEnabled: boolean;
  isOutputDeviceEnabled: boolean;
  isMouseClicksDetected: boolean;
  isLogEnabled: boolean;
  isCaptureCam: boolean;
  anchorPoint: number;
  mouseLeftClickDetectionColor: string;
  mouseRightClickDetectionColor: string;
  inputVolume: number;
  outputVolume: number;
}

/** 音频设备（C# `RecordingAudioDevice` 的 camelCase 投影）。 */
export interface RecorderAudioDevicePayload {
  /** 系统设备 ID（拿去 `RecorderOptions` 用） */
  deviceName: string;
  /** 给人看的名字 */
  friendlyName: string;
}

/** 显示器（C# `RecordingDisplay` 的 camelCase 投影）。 */
export interface RecorderDisplayPayload {
  index: number;
  friendlyName: string;
}

/** 摄像头（C# `RecordingCamera` 的 camelCase 投影）。 */
export interface RecorderCameraPayload {
  deviceName: string;
  friendlyName: string;
}

/**
 * `native RecorderState` 的返回值 —— 页面初始化**一次往返**要拿的全部东西。
 *
 * 刻意的"胖聚合"（与 `HomeCards` 同思路）：设备枚举在宿主侧是同步的系统调用，
 * 分成 4 个方法只会让页面多 3 次往返、且中途可能因设备拔插而不一致。
 */
export interface RecorderDevicesPayload {
  defaults: RecorderDefaultsPayload;
  audioInputDevices: RecorderAudioDevicePayload[];
  audioOutputDevices: RecorderAudioDevicePayload[];
  displays: RecorderDisplayPayload[];
  cameras: RecorderCameraPayload[];
  /** 默认选中的麦克风（第一台）；无设备时为 null（C# null 不序列化 → 键可能缺失） */
  defaultAudioInputDevice?: string | null;
  /** 默认选中的扬声器（第一台）；无设备时为 null */
  defaultAudioOutputDevice?: string | null;
  /** 当前是否有活跃会话 */
  active: boolean;
  phase: RecorderPhaseName;
}

/** `native RecorderStart` 的返回值 */
export interface RecorderStartResult {
  started: boolean;
}

/**
 * `music.state` 的负载（C# `MusicSnapshot`）。
 *
 * 宿主在播放中每秒推一条，任何状态变化（切歌/暂停/音量/模式/窗口开关）也会立即推。
 * 页面据此刷新控制条、进度与歌词；重挂载时用 `hostApi.music.state()` 对齐。
 */
export interface MusicStatePayload {
  /** 是否有当前歌曲（false 时页面只显示空态） */
  active: boolean;
  /** 是否正在播放（暂停为 false） */
  playing: boolean;
  /** 播放位置（秒） */
  positionSeconds: number;
  /** 总时长（秒） */
  totalSeconds: number;
  /** 当前歌曲 Id（无则 0） */
  songId: number;
  songName: string;
  author: string;
  /** 音量 0.0~1.0 */
  volume: number;
  /** 播放模式名，与 C# `PlayModelEnum` 成员逐字一致 */
  mode: "ListLoop" | "SimpleLoop" | "RandomPlay" | "OrderPlay";
  queueCount: number;
  /** 当前歌词行（桌面歌词窗与页面共用） */
  lyricLine: string;
  /** 当前歌曲是否有带时间戳的歌词 */
  hasLyric: boolean;
  /** 桌面歌词窗是否显示 */
  lyricVisible: boolean;
  /** 小窗口是否显示 */
  miniVisible: boolean;
}

/** `music.library`（及 `music.library` 查询结果）里的一首歌 —— C# `Music_Info` 的 camelCase 投影。 */
export interface MusicSongPayload {
  /**
   * 歌库主键。
   * 🔴 **负数 = 「仅缓存」的云歌曲**（点播只缓存、未入库，见 `hostApi.music.cloudPlay`）——
   * 库内主键恒为正，所以它不会和本地任何一行撞号。别拿负数 Id 去 `library` 里找。
   */
  id: number;
  songUrl?: string;
  localSongUrl?: string;
  picUrl?: string;
  localPicUrl?: string;
  songName: string;
  lyric?: string;
  author?: string;
  /** 音乐时长（秒） */
  songTime: number;
  /** 格式化时长（如 "03:45"） */
  formatSongTime?: string;
  isLike: boolean;
  createTime?: string;
}

/**
 * 云音乐搜索结果里的一条 —— C# `CloudSong` 的 camelCase 投影。
 *
 * 🔴 这个接口**不给歌曲 Id、也不给时长**：播放直链（`mp3Url`）与歌词（`lyric`）
 * 都在搜索结果里一次给全。所以点播时是把**直链本身**交给宿主下载，
 * 而不是回传 Id 让宿主再换一次地址。行的身份只能用「歌名 + 歌手」（或列表序号）。
 *
 * 🔴 **点播 = 仅缓存**（用户 2026-10-12 的语义）：播放不会让这首歌进「本地音乐」，
 * 想入库得显式调 `cloudDownload`。界面因此用「歌名 + 歌手」在本地库里判是否已下载过。
 */
export interface MusicCloudSongPayload {
  /** 歌名 */
  title: string;
  /** 歌手 */
  artist: string;
  /** 专辑名（可能为空串） */
  album: string;
  /** 封面地址（可能为空串） */
  coverUrl: string;
  /** 音频直链；空串表示这条结果不可播（界面要禁用播放） */
  mp3Url: string;
  /** LRC 歌词全文（可能为空串）；点播/下载时一并交给宿主 */
  lyric: string;
  /** 来源页地址（歌曲详情页，非音频） */
  pageUrl: string;
  /** 有没有直链（宿主按 `mp3Url` 判好一起给，免得前端各判一遍） */
  playable: boolean;
}

/** 云音乐搜索的一页结果 —— C# `CloudSearchPage` 的 camelCase 投影。 */
export interface MusicCloudSearchPayload {
  /** 本次实际用的关键字（回显，用来对齐"搜了什么"） */
  keywords: string;
  /** 当前页码（服务端回显） */
  page: number;
  /**
   * 总页数；分页导航以它为准。
   * 🔴 越界页服务端**不报错**，而是把本字段压成 1 并回空 `songs` —— 所以本字段只在
   * "本页真有歌"时才可信（`MusicView.onCloudSearch` 就是按这条写回状态的）。
   */
  totalPages: number;
  /** 每页条数（服务端固定 10，不可配） */
  perPage: number;
  /** 本页实际条数 */
  count: number;
  songs: MusicCloudSongPayload[];
}

/** `tts.state` —— 文本转语音合成/批量状态快照（C# `TtsSnapshot` 的 camelCase 投影）。 */
export interface TtsStatePayload {
  /** 正在合成/播放 */
  playing: boolean;
  /** 批量任务执行中 */
  batchRunning: boolean;
  /** 批量进度词条键后缀（页面拼 `pages.textToSpeech.batchProgress.<key>`） */
  progressKey?: string | null;
  /** 词条占位符参数（当前序号 / 总数 / 文件名等） */
  progressParams?: Record<string, unknown> | null;
}

/** `tts.getVoices` 里的一条音色 —— C# `VoiceInfo` 的 camelCase 投影（内嵌 voices_list.json，322 条）。 */
export interface TtsVoicePayload {
  /** 所属国家中文名（如 "南非"） */
  country: string;
  /** 语音全名（如 "Microsoft Server Speech Text to Speech Voice (af-ZA, AdriNeural)"） */
  name: string;
  /** 语音简名（如 "af-ZA-AdriNeural"）—— 选择值 */
  shortName: string;
  /** "Female" / "Male" */
  gender: string;
  /** 语言区域（如 "af-ZA"） */
  locale: string;
  /** 建议编码器（如 "audio-24khz-48kbitrate-mono-mp3"） */
  suggestedCodec: string;
  /** 友好名（如 "Microsoft Adri Online (Natural) - Afrikaans (South Africa)"） */
  friendlyName: string;
  /** "GA" 等 */
  status: string;
}

/** `adb.state` —— ADB 页面状态快照 + 全量设备（C# `AdbSession.StateJson` 的投影）。 */
export interface AdbStatePayload {
  /** 正在刷新设备列表 */
  isOperationInProgress: boolean;
  /** 是否有设备正在查看日志 */
  isOpenLog: boolean;
  /** 环境安装进行中（按钮显示"取消安装"） */
  installRunning: boolean;
  /** ADB 工具路径 */
  adbPath: string;
  /** 连接按钮外观（Primary/Warning） */
  connectButtonAppearance: string;
  /** 全量设备（设备状态可能被宿主侧动作就地改写） */
  devices: AdbDevicePayload[];
}

/** `adb.output` 的负载 —— 输出日志整段（只含词条键/参数或原文，文案由前端渲染） */
export interface AdbLogEntryPayload {
  /** 时间戳（HH:mm:ss.fff，由宿主生成） */
  time: string;
  /** 词条键；为空表示原始工具输出（见 detail） */
  messageKey?: string | null;
  messageParams?: Record<string, string> | null;
  /** 原始文本（adb / 环境服务的自由输出，属数据） */
  detail?: string | null;
}

/** ADB 设备 —— C# `DeviceInfo` 的 camelCase 投影（`ipAddress` 已转字符串）。 */
export interface AdbDevicePayload {
  id: string;
  name: string;
  model: string;
  manufacturer: string;
  version: string;
  ipAddress?: string;
  macAddress: string;
  /** C# `DeviceType`：0 未知 / 1 模拟器 / 2 手机 / 3 平板 / 4 电视 / 5 穿戴 */
  type: number;
  /** C# `DeviceState`：0 未知 / 1 离线 / 2 在线 / 3 未授权 / 4 加载中 */
  state: number;
  serialNumber: string;
  resolution: string;
  density: number;
  isOpenLog: boolean;
  totalMemory: number;
  availableMemory: number;
  cpuCores: number;
  cpuModel: string;
  totalStorage: number;
  usedStorage: number;
  availableStorage: number;
  avdPath: string;
  androidVersion: string;
  properties: Record<string, string>;
  isEmulator: boolean;
  isConnected: boolean;
  isConnectDev: boolean;
  displayName: string;
}

/** 已安装应用 —— C# `ApkInfo` 的 camelCase 投影。 */
export interface AdbApkPayload {
  filePath: string;
  packageName: string;
  versionName: string;
  versionCode: number;
  appName: string;
  minSdkVersion: number;
  targetSdkVersion: number;
  fileSize: string;
  isInstalled: boolean;
  isSystem: boolean;
  installedVersion: string;
  /** PNG base64 或绝对路径（空则前端用兜底图） */
  icon?: string;
}

/** 环境检查结果 —— C# `EnvironmentCheckResult` 的 camelCase 投影。 */
export interface AdbEnvCheckPayload {
  hasJava: boolean;
  hasPlatformTools: boolean;
  hasEmulator: boolean;
  hasSystemImages: boolean;
  hasbuildTools: boolean;
  hasAvdHome: boolean;
  hasSimulator: boolean;
  simulators: string[];
}
