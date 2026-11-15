import type {
  FFmpegJobStatus,
  GifRecorderPhaseName,
  HtmlVideoPhase,
  HtmlVideoStatus,
  RecorderPhaseName,
} from "@/types/host";

/**
 * 桥接消息名常量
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
  /** 宿主回推：HTML 转视频日志一行。payload: `HtmlVideoLogPayload` */
  HtmlVideoLog: "htmlvideo.log",
  /** 宿主回推：HTML 转视频单任务进度快照。payload: `HtmlVideoProgressPayload` */
  HtmlVideoProgress: "htmlvideo.progress",
  /** 宿主回推：HTML 转视频单任务终态（完成/取消/失败，只发一次）。payload: `HtmlVideoDonePayload` */
  HtmlVideoDone: "htmlvideo.done",
  /** 宿主回推：字幕转语音过程进度。payload: `SubtitleTtsProgressPayload` */
  SubtitleTtsProgress: "subtitletts.progress",
  /** 宿主回推：字幕转语音终态（只发一次）。payload: `SubtitleTtsDonePayload` */
  SubtitleTtsDone: "subtitletts.done",
  /** 宿主回推：VideoTranscript 转写/模型下载进度。payload: `VideoTranscriptProgressPayload` */
  VideoTranscriptProgress: "videoTranscript.progress",
  /** 宿主回推：VideoTranscript 终态（只发一次）。payload: `VideoTranscriptDonePayload` */
  VideoTranscriptDone: "videoTranscript.done",
  /** 宿主回推：视频直链下载进度。payload: `VideoLinkDownloadProgressPayload` */
  VideoLinkDownloadProgress: "videoLink.downloadProgress",
  /** 宿主回推：视频直链下载终态（只发一次）。payload: `VideoLinkDownloadDonePayload` */
  VideoLinkDownloadDone: "videoLink.downloadDone",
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
  /**
   * 宿主回推：文件搜索的**一批**命中。payload: `{ taskId, items: FileSearchHit[] }`
   *
   * 🔴 批量而非逐条：整盘搜索命中上万条时，逐条消息 + 逐条响应式数组 push
   * 会触发上万次 el-table 重排，主线程被占死（搜索时切页面卡到无响应）。
   */
  FileSearchResults: "filesearch.results",
  /** 宿主回推：文件搜索的当前遍历目录（进度）。payload: `{ taskId, dir }` */
  FileSearchProgress: "filesearch.progress",
  /** 宿主回推：文件搜索完成。payload: `{ taskId, count }` */
  FileSearchDone: "filesearch.done",
  /** 宿主回推：垃圾清理进度。payload: `{ taskId, phase, status, message, messageKey, currentKey, currentIndex, total, percentage }` */
  JunkCleanerProgress: "junkcleaner.progress",
  /** 宿主回推：重复文件扫描进度。payload: `{ phase, currentDir, scannedFiles, candidates, groups, elapsedMs }` */
  DuplicateScanProgress: "duplicate.scan-progress",
  /** 宿主回推：磁盘用量扫描进度。payload: `{ phase, currentPath, filesScanned, percent }` */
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
   * payload: `MusicStatePayload`。桌面歌词窗由会话直接驱动，不走本通道。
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
  /**
   * 宿主回推：应用信息后台补全结果（整段应用列表）。
   * payload: `{ apps }` —— 名称/版本/图标补全后前端直接替换列表。
   */
  AdbApps: "adb.apps",
  /**
   * 宿主回推：灵动岛快速搜索请求打开某工具（回车命中）。
   * payload: `IslandOpenToolPayload` —— App.vue 收到后唤路由。
   */
  IslandOpenTool: "island.openTool",
  /**
   * 宿主回推：灵动岛番茄钟卡片上的控制按钮（暂停/跳过）。
   * payload: `IslandPomodoroCommandPayload` —— 番茄页收到后执行。
   */
  IslandPomodoroCommand: "island.pomodoroCommand",
} as const;

export type HostMessageName =
  (typeof HostMessageNames)[keyof typeof HostMessageNames];

/** `route.changed` 的负载 */
export interface RouteChangedPayload {
  /** 当前前端路由路径（如 `/utility/adb`），宿主据此同步原生导航选中态 */
  path: string;
}

/** `island.openTool` 的负载 —— 灵动岛快速搜索命中后请求打开某工具 */
export interface IslandOpenToolPayload {
  /** 工具的前端路由（如 `/dataformat/json`） */
  path: string;
}

/** `island.pomodoroCommand` 的负载 —— 灵动岛番茄钟卡片按钮 */
export interface IslandPomodoroCommandPayload {
  /** 动作：`pause`（暂停/继续切换）或 `skip`（跳过当前阶段） */
  action: "pause" | "skip" | string;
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
  /** 已同步给原生导航的路由路径；`matched === false` 时该路径没有对应卡片 */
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
  /** 是否被取消（右键 / Esc / 宿主侧收尾）；true 时页面只收状态、不展示成品 */
  canceled: boolean;
  /** 「保存」按钮的落盘路径；非保存路径为空串 */
  savedPath: string;
  /** 成品 PNG Base64；取消 / 落盘时为空串 */
  base64: string;
  /** 成品宽度（像素，已按截图缩放系数换算回屏幕像素） */
  width: number;
  /** 成品高度（像素，已按截图缩放系数换算回屏幕像素） */
  height: number;
  /** 是否已复制到系统剪贴板（「复制」按钮走这条路径，成品不回传 Base64） */
  clipboardCopied: boolean;
  /** 提示文案词条键后缀（页面拼 `pages.screenCut.<key>`；宿主只回标识） */
  noticeKey?: string | null;
  /** 提示文案词条的占位符参数（如尺寸、路径），与 `noticeKey` 成对使用 */
  noticeParams?: Record<string, unknown> | null;
}

/** `ffconverter.log` 的负载 —— 转换日志一行（`taskId` 为空表示会话级日志） */
export interface FFConverterLogPayload {
  /** 所属任务 Id；`null` 表示会话级日志（打开页面、扫描队列等不属于单个任务的信息） */
  taskId: string | null;
  /** 宿主自产日志的词条键；为空表示原始工具输出（见 `detail`） */
  messageKey?: string | null;
  /** 词条占位符参数（键与词条占位符一一对应） */
  messageParams?: Record<string, string | number> | null;
  /** 原始输出（ffmpeg stderr 等，属数据） */
  detail?: string | null;
}

/** `ffconverter.progress` 的负载 —— 单任务进度快照 */
export interface FFConverterProgressPayload {
  /** 任务 Id（与 `ffconverter.done` 配对） */
  taskId: string;
  /** `Pending` / `Running` / `Completed` / `Canceled` / `Failed` */
  status: FFmpegJobStatus;
  /** 0-100 */
  progress: number;
  /** 源媒体总时长文本，如 `00:01:23` */
  totalDuration: string;
  /** 当前编码帧率（ffmpeg 输出的原始文本，如 `25.0`；未知为空串） */
  fps: string;
  /** 已编码帧数（ffmpeg 原始文本；未知为空串） */
  frame: string;
  /** 当前码率（ffmpeg 原始文本，如 `1234.5kbits/s`；未知为空串） */
  bitrate: string;
  /** 已产出的输出文件字节数；尚未落盘时为 0 */
  outputSizeBytes: number;
  /** 失败原因原文；空串表示没有异常（状态仍可能因取消而是 `Canceled`） */
  error: string;
}

/** `ffconverter.done` 的负载 —— 单任务终态 */
export interface FFConverterDonePayload {
  /** 任务 Id（与进度消息配对） */
  taskId: string;
  /** 终态：`Completed` / `Canceled` / `Failed`（正常收尾不会仍是 `Running`） */
  status: FFmpegJobStatus;
  /** 失败原因原文；成功或取消时为空串 */
  error: string;
  /** 收尾时的进度百分比（0-100，便于页面把进度条补到 100） */
  progress: number;
  /** 产物文件字节数（取消/失败时为 0） */
  outputSizeBytes: number;
  /** 输出文件绝对路径 */
  outputPath: string;
}

/** `htmlvideo.log` 的负载 —— 导出日志一行（`taskId` 为空表示会话级日志） */
export interface HtmlVideoLogPayload {
  /** 所属任务 Id；`null` 表示会话级日志 */
  taskId: string | null;
  /** 宿主自产日志的词条键；为空表示原始工具输出（见 `detail`） */
  messageKey?: string | null;
  /** 词条占位符参数 */
  messageParams?: Record<string, string | number> | null;
  /** 原始输出（浏览器 / ffmpeg 的 stderr，属数据） */
  detail?: string | null;
}

/** `htmlvideo.progress` 的负载 —— 单任务进度快照 */
export interface HtmlVideoProgressPayload {
  /** 任务 Id（与 `htmlvideo.done` 配对） */
  taskId: string;
  /** 当前状态 */
  status: HtmlVideoStatus;
  /** 当前阶段：render（浏览器录制）/ encode（ffmpeg 编码）/ done */
  phase: HtmlVideoPhase;
  /** 总进度 0-100（渲染占 0~70，编码占 70~100） */
  progress: number;
  /** 已抓帧数 */
  renderedFrames: number;
  /** 预期总帧数 */
  totalFrames: number;
  /** 实测帧率（编码时采用的值） */
  realFps: number;
  /** 已耗时（秒） */
  elapsedSeconds: number;
  /** 成品字节数（编码中尚无值时为 0） */
  outputSizeBytes: number;
}

/** `htmlvideo.done` 的负载 —— 单任务终态 */
export interface HtmlVideoDonePayload {
  /** 任务 Id */
  taskId: string;
  /** 终态：Completed / Canceled / Failed */
  status: HtmlVideoStatus;
  /** 失败原因原文；成功或取消时为空串 */
  error: string;
  /** 收尾时的总进度 */
  progress: number;
  /** 实测帧率 */
  realFps: number;
  /** 实际抓到的帧数 */
  frames: number;
  /** 渲染耗时（秒） */
  elapsedSeconds: number;
  /** 成品绝对路径（仅 Completed 时有效） */
  outputPath: string;
  /** 成品字节数 */
  outputSizeBytes: number;
}

/** `subtitletts.progress` 的负载 —— 字幕转语音过程进度 */
export interface SubtitleTtsProgressPayload {
  /** 当前阶段：synth（逐句合成）/ fit（超长句变速）/ encode（拼接与编码） */
  phase: "synth" | "fit" | "encode";
  /** 当前句序号（1 起） */
  currentIndex: number;
  /** 总句数 */
  total: number;
  /** 总进度 0-100 */
  progress: number;
  /** 已耗时（秒） */
  elapsedSeconds: number;
  /** 补充说明（如「第 12 句压缩 1.21x」） */
  detail: string | null;
}

/** `subtitletts.done` 的负载 —— 字幕转语音终态（只发一次） */
export interface SubtitleTtsDonePayload {
  /** 终态：Completed / Canceled / Failed */
  status: "Completed" | "Canceled" | "Failed";
  /** 成品音频绝对路径（仅 Completed 时有效） */
  outputPath: string;
  /** 失败原因原文；成功或取消时为空串 */
  error: string;
  /** 字幕句数 */
  cueCount: number;
  /** 被变速压缩的句数 */
  speedAdjusted: number;
  /** 成品音频时长（秒） */
  audioSeconds: number;
}

/** `videoTranscript.progress` 的负载 —— 转写 / 模型下载过程进度 */
export interface VideoTranscriptProgressPayload {
  /** 任务 Id（模型下载为 `model:<id>`） */
  taskId: string;
  /** extract（ffmpeg 抽音）/ transcribe（Whisper 转写）/ download（模型下载） */
  phase: "extract" | "transcribe" | "download";
  /** 0~99（终态由 done 表达） */
  percent: number;
  /** 转写阶段：当前分段序号（1 起） */
  segmentIndex?: number;
  /** 转写阶段：当前分段文本（实时滚动展示） */
  text?: string;
  /** 下载阶段：已下字节 */
  bytesDone?: number;
  /** 下载阶段：总字节（可能为 0 = 未知） */
  bytesTotal?: number;
}

/** `videoTranscript.done` 的负载 —— 终态（只发一次） */
export interface VideoTranscriptDonePayload {
  /** 任务 Id（与进度消息配对；模型下载为 `model:<id>`） */
  taskId: string;
  /** 终态：Completed / Canceled / Failed */
  status: "Completed" | "Canceled" | "Failed";
  /** 转写完成：全部分段（时间戳秒） */
  segments?: VideoTranscriptSegmentDto[];
  /** 转写完成：去时间戳合并的纯文案 */
  plainText?: string;
  /** 转写完成：媒体总时长（秒） */
  durationSeconds?: number;
  /** 失败：词条键（前端按当前语言渲染） */
  messageKey?: string;
  /** 失败：原始错误信息（仅展示） */
  error?: string;
}

/** 单个转写分段（时间戳秒） */
export interface VideoTranscriptSegmentDto {
  start: number;
  end: number;
  text: string;
}

/** `videoLink.downloadProgress` 的负载 —— 视频直链下载过程进度 */
export interface VideoLinkDownloadProgressPayload {
  /** 任务 Id（与 `video.download` 返回值配对） */
  taskId: string;
  /** 0~99（yt-dlp 路径来自 [download] 行解析；直链路径按字节比） */
  percent: number;
  /** 已下字节（yt-dlp 路径为 0 = 未知） */
  bytesDone: number;
  /** 总字节（-1 = 未知） */
  bytesTotal: number;
  /** 字节 / 秒（未知为 0） */
  speedBytesPerSec: number;
}

/** `videoLink.downloadDone` 的负载 —— 下载终态（只发一次） */
export interface VideoLinkDownloadDonePayload {
  /** 任务 Id（与进度消息配对） */
  taskId: string;
  /** 终态：Completed / Canceled / Failed */
  status: "Completed" | "Canceled" | "Failed";
  /** 完成：最终文件绝对路径（yt-dlp 合并后扩展名可能与预期不同） */
  filePath?: string;
  /** 失败：原始错误信息（仅展示） */
  error?: string;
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
  /** 部署是否成功（`canceled` 或被用户中断时为 false） */
  success: boolean;
  /** 是否被用户取消（与「失败」区分：取消不报错、不展示失败原因） */
  canceled: boolean;
  /** 失败原因词条键（成功/取消时为空） */
  messageKey?: string | null;
  /** 失败原因词条参数 */
  messageParams?: Record<string, string> | null;
}

/** `textreplace.progress` 的负载 */
export interface TextReplaceProgressPayload {
  /** 任务 Id（与 `textreplace.done` 配对，用于丢弃上一轮迟到的进度） */
  taskId: string;
  /** 0-100 */
  progress: number;
  /** 当前正在处理的文件夹 */
  currentPath: string;
}

/** `textreplace.done` 的负载 */
export interface TextReplaceDonePayload {
  /** 任务 Id（与 `textreplace.progress` 配对） */
  taskId: string;
  /** 内容被改写的文件绝对路径清单（未改动的文件不出现） */
  files: string[];
  /** 被改写的文件数量（= `files.length`，宿主已算好免得前端再取长度） */
  count: number;
  /** 总耗时（毫秒） */
  elapsedMs: number;
  /** 是否被「停止」中断（true 时 `files` 只含已处理完的部分） */
  canceled: boolean;
}

/** `ping.output` 的负载 */
export interface PingOutputPayload {
  /** 任务 Id（与 `ping.done` 配对，用于丢弃迟到的行） */
  taskId: string;
  /** 工具输出的一行（已去行尾换行，含时间戳等原始内容） */
  line: string;
}

/** `ping.done` 的负载 */
export interface PingDonePayload {
  /** 任务 Id（与 `ping.output` 配对） */
  taskId: string;
  /** 进程退出码；被中断杀掉的进程通常是非 0（Windows 为 -1 / 1） */
  exitCode: number;
  /** 是否被「停止」中断（true = 被提前杀掉，不是自然跑完） */
  cancelled?: boolean;
}

/** `registryscan.result` 的负载 */
export interface RegistryScanResultPayload {
  /** 任务 Id（与 `registryscan.done` 配对，用于丢弃上一轮迟到的结果） */
  taskId: string;
  /** 注册表项完整路径，如 `HKEY_LOCAL_MACHINE\SOFTWARE\...\Key` */
  address: string;
  /** 值名称（项下的值名；`(默认)` 为默认值） */
  valueName: string;
  /** 值数据（宿主已转成字符串，二进制值取展示用的十六进制文本） */
  valueData: string;
}

/** `registryscan.done` 的负载 */
export interface RegistryScanDonePayload {
  /** 任务 Id（与 `registryscan.result` 配对） */
  taskId: string;
  /** 本轮命中的结果总数（等于此前收到的 result 条数） */
  count: number;
  /** 是否被「停止」中断（true = 提前结束，count 为已扫到的部分结果） */
  cancelled?: boolean;
}

/** 一条文件搜索命中（`filesearch.results` 数组元素） */
export interface FileSearchHit {
  /** 命中的是目录还是文件（决定前端图标与「打开位置」按钮行为） */
  isDirectory: boolean;
  /** 名称（不含路径，含扩展名） */
  fileName: string;
  /** 绝对路径（宿主导出，可直接用于打开/定位） */
  filePath: string;
  /** 文件体积的展示文本（如 `12.3 KB`）——宿主已格式化，非字节数 */
  fileSize: string;
  /** 最后修改时间的展示文本（如 `2026-10-12 15:04:05`） */
  lastModified: string;
}

/** `filesearch.results` 的负载 */
export interface FileSearchResultsPayload {
  /** 任务 Id（与 `filesearch.done` 配对，用于丢弃上一轮迟到的结果） */
  taskId: string;
  /** 本批命中（宿主攒批后整批下发，见 HostMessageNames.FileSearchResults） */
  items: FileSearchHit[];
}

/** `filesearch.progress` 的负载 */
export interface FileSearchProgressPayload {
  /** 任务 Id（与 `filesearch.done` 配对） */
  taskId: string;
  /** 当前遍历到的目录绝对路径 */
  dir: string;
}

/** `filesearch.done` 的负载 */
export interface FileSearchDonePayload {
  /** 任务 Id（与 `filesearch.result` 配对） */
  taskId: string;
  /** 本轮命中的结果总数（等于此前收到的 result 条数） */
  count: number;
}

/** `junkcleaner.progress` 的负载 */
export interface JunkCleanerProgressPayload {
  /** 任务 Id（与 `junkcleaner.done` 配对，用于丢弃上一轮迟到的进度） */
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
  /** 当前处理到第几个类别（0 起；`currentKey` 对应的下标） */
  currentIndex: number;
  /** 本次任务的类别总数（进度条分母） */
  total: number;
  /** 0-100 */
  percentage: number;
}

/** `junkcleaner.item` 的负载 */
export interface JunkCleanerItemPayload {
  /** 任务 Id（与 `junkcleaner.done` 配对，用于丢弃上一轮迟到的类别） */
  taskId: string;
  /** 类别在完整清单中的下标；-1 表示宿主侧已定位不到 */
  index: number;
  /** 稳定标识（英文 camelCase）——前端按它查词条 */
  key?: string;
  /** 分组标识（`browser`/`dev`/`app`/`report`/`cache`/`misc`/`registry`） */
  group?: string;
  /** 该类别可清理的总体积（字节） */
  size: number;
  /** 明细项（每条的路径与体积）；前端在结果表里逐条展示 */
  details: Array<{
    /** 展示名称（文件/项目名，通常是路径末段或条目描述） */
    name: string;
    /** 名称词条键（特殊项）；有它时前端优先渲染词条 */
    nameKey?: string | null;
    /** 明细项完整路径（或注册表项路径） */
    fullPath: string;
    /** 该明细项的体积（字节） */
    size: number;
    /** 条目类型（如 `File` / `Folder` / `Registry`），决定图标 */
    itemType: string;
    /** 文件类型（扩展名分类，如 `log` / `cache`），用于归类展示 */
    fileType: string;
  }>;
}

/** `junkcleaner.done` 的负载 */
export interface JunkCleanerDonePayload {
  /** 任务 Id（与 `junkcleaner.progress` 配对） */
  taskId: string;
  /** `scan` 扫描阶段 / `clean` 清理阶段（决定结果页展示"可清理"还是"已清理"） */
  phase: "scan" | "clean";
  /** 是否被用户取消（true 时统计值只含已处理的部分） */
  canceled: boolean;
  /** 命中/释放的总体积（字节） */
  totalSize: number;
  /** 成功处理的明细数量 */
  successItems: number;
  /** 处理失败的明细数量（失败项仍留在列表里，前端标红） */
  failedItems: number;
  /** 因取消而未处理的明细数量 */
  cancelledItems: number;
}

/** 日志级别：`info` 普通输出（白色）/ `error` 错误输出（红色） */
export type DebugLogLevel = "info" | "error";

/** 日志来源：`server` 服务端（broker）/ `client` 客户端 */
export type DebugLogSource = "server" | "client";

/** `socket.log` / `mqtt.log` 的负载 */
export interface DebugLogPayload {
  /** 日志归属：`server` 服务端（broker）/ `client` 客户端 —— 页面据此分栏 */
  source: DebugLogSource;
  /** 日志级别：决定正文颜色与是否计入错误计数 */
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
  /** 服务端是否处于运行态（决定开关按钮外观与「停止/启动」文案） */
  running: boolean;
}

/** `socket.server.clients` 的负载 */
export interface SocketServerClientsPayload {
  /** 当前已接入的客户端快照（每次变化整表下发，页面直接替换） */
  clients: Array<{
    /** 连接 Id（宿主生成，用于断开指定客户端） */
    connId: string;
    /** 对端 IP */
    ip: string;
    /** 对端端口 */
    port: number;
  }>;
}

/** `socket.client.state` 的负载 */
export interface SocketClientStatePayload {
  /** 按钮是否处于开启态 */
  on: boolean;
  /** 底层 socket 是否真的已连接（连接中为 false） */
  connected: boolean;
  /** 已建立连接的连接 Id；未连接时为空 */
  connId?: string;
}

/** `mqtt.server.state` 的负载 */
export interface MqttServerStatePayload {
  /** broker 是否处于运行态（决定开关按钮外观与「停止/启动」文案） */
  running: boolean;
}

/** `mqtt.server.clients` 的负载 */
export interface MqttServerClientsPayload {
  /** 当前已接入的客户端快照（每次变化整表下发，页面直接替换） */
  clients: Array<{
    /** MQTT 客户端标识（CONNECT 报文里的 clientId） */
    clientId: string;
    /** 对端接入地址（`ip:port`） */
    endpoint: string;
  }>;
}

/** `mqtt.client.state` 的负载 */
export interface MqttClientStatePayload {
  /** 客户端是否处于连接态（含连接中，宿主按会话整体状态给值） */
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
  /** true = 追加到接收区末尾；false = 整体替换现有内容（十六进制切换 / 取消暂停） */
  append: boolean;
}

/** `dbsync.progress` 的负载（C# `SyncTaskProgress`） */
export interface DbSyncProgressPayload {
  /** 宿主分配的任务 ID */
  taskId: number;
  /** 任务名称（用户建的同步任务名，用于多任务并行时区分） */
  taskName: string;
  /** 本次任务需要同步的表总数 */
  totalTables: number;
  /** 已完成同步的表数量（进度分子） */
  completedTables: number;
  /** 0-100 */
  overallProgress: number;
  /** 与 C# `SyncStatusEnum` 数值一致：0 等待 / 1 同步中 / 2 完成 / 3 失败 / 4 已取消 */
  status: number;
  /** 当前正在同步的表名；空闲/收尾时为空 */
  currentTableName?: string;
  /** 已耗时（秒） */
  elapsedSeconds: number;
  /** 预估剩余时间（秒）；无法估算时为 -1 或 0，页面按"未知"处理 */
  estimatedRemainingSeconds: number;
  /** 仅异常原文（模板化文案走 `messageKey`） */
  message: string;
  /** 界面文案词条 key：`pages.databaseSync.progress.*` */
  messageKey?: string | null;
  /** 界面文案词条的占位符参数（如表名、行数） */
  messageParams?: Record<string, string> | null;
  /** 本次任务需同步的总行数（未知时为 0） */
  totalRows: number;
  /** 已同步完成的行数（进度条按行数走时用它） */
  syncedRows: number;
}

/** `dbsync.completed` 的负载（C# `SyncEventArgs`） */
export interface DbSyncCompletedPayload {
  /** 宿主分配的任务 ID */
  taskId: number;
  /** 任务名称（与进度消息同一份） */
  taskName: string;
  /** 与 C# `SyncStatusEnum` 数值一致 */
  status: number;
  /** 仅异常原文（模板化文案走 `messageKey`） */
  message: string;
  /** 界面文案词条 key：`pages.databaseSync.progress.*` */
  messageKey?: string | null;
  /** 词条占位符取值（如 `{name}`、`{count}`），值为纯数据不翻译 */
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
  /** 请求 Id（由前端 `apiclient.request` 生成并回填，用于把应答放回对应的请求卡片） */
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
  /** WebSocket 会话 Id（宿主建连时生成，页面按它把事件归到对应连接） */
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
  /** 透明度（屏幕采样恒为 255，前端展示时忽略） */
  a: number;
  /** 红通道 0-255 */
  r: number;
  /** 绿通道 0-255 */
  g: number;
  /** 蓝通道 0-255 */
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
  /** 任务 Id（与 `chat.delta` 配对，用于丢弃上一轮迟到的增量） */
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
  /** 任务 Id（与 `ai.stream` 配对，用于丢弃上一轮迟到的增量） */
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
  /** 任务 Id（与 `ai.stream` 配对，用于关掉对应请求的"生成中"状态） */
  taskId: string;
  /** `ai.notConfigured` / `ai.rateLimited` / `ai.contentTooLong` / `ai.upstreamError` / `ai.invalidPayload` */
  code: string;
  /** 该码对应的词条键 */
  messageKey: string;
  /** 上游错误原文或本地说明，可能为空 */
  detail: string;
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
  /** 当前阶段（`selecting` / `starting` / `recording` / `paused` 等），决定按钮可用性 */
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
  /** 是否被取消（true 时无成品，只有失败/取消提示可展示） */
  canceled: boolean;
  /** 成品 GIF 的绝对路径；取消时为空串 */
  filePath: string;
  /** 成品文件名（含扩展名，不含目录），用于列表展示 */
  fileName: string;
  /** 成品包含的帧数（按录制帧率折算而来的实际采集帧） */
  frameCount: number;
  /** 成品文件字节数；取消/失败时为 0 */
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
  /** 当前阶段（`selecting` / `starting` / `recording` / `paused` 等），决定按钮可用性 */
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
  /** 是否被取消（true 时无成品，宿主已删除半成品文件） */
  canceled: boolean;
  /** 成品 MP4 的绝对路径；取消或失败时为空串 */
  savedPath: string;
  /** 失败原因；`null` 表示成功或正常取消（C# 侧 null 不序列化 → 键可能整个缺失） */
  error?: string | null;
  /** 录制区域（物理像素，虚拟桌面坐标系） */
  region: {
    /** 左上角 X */
    x: number;
    /** 左上角 Y */
    y: number;
    /** 区域宽度 */
    width: number;
    /** 区域高度 */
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
  /** 回放是否正常跑完（false 时看 `message`；用户取消不会走到这里） */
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
  /** 输出文件保存目录（宿主侧默认值，取自配置） */
  saveFilePath: string;
  /** 录制日志文件路径（`isLogEnabled` 为 true 时 FFmpeg 写这里） */
  logFilePath: string;
  /** 帧率（FPS），如 `30` / `60` */
  framerate: number;
  /** 目标码率（kbps），如 `8000` */
  bitrate: number;
  /** 是否启用分片 MP4（录制异常中断后仍可播放已写入部分） */
  isFragmentedMp4Enabled: boolean;
  /** 是否固定帧率（关掉则按实际采集节奏写入可变帧率） */
  isFixedFramerate: boolean;
  /** 是否强制按 1080P 输出（超出屏幕分辨率的兜底缩放） */
  isOutScreen1080P: boolean;
  /** 是否录制音频总开关（关掉则输入/输出设备都不采） */
  isAudioEnabled: boolean;
  /** 是否录制麦克风（输入设备） */
  isInputDeviceEnabled: boolean;
  /** 是否录制系统声音（输出设备） */
  isOutputDeviceEnabled: boolean;
  /** 是否检测鼠标点击（命中后在成品里叠加点击高亮） */
  isMouseClicksDetected: boolean;
  /** 是否写 FFmpeg 日志文件（排障用） */
  isLogEnabled: boolean;
  /** 是否叠加鼠标光标 */
  isCaptureCam: boolean;
  /** 锚点位置（0-8，九宫格编号，决定录制区域从哪个角对齐） */
  anchorPoint: number;
  /** 左键点击高亮颜色（`#RRGGBB` 十六进制文本） */
  mouseLeftClickDetectionColor: string;
  /** 右键点击高亮颜色（`#RRGGBB` 十六进制文本） */
  mouseRightClickDetectionColor: string;
  /** 麦克风音量 0-100 */
  inputVolume: number;
  /** 系统声音音量 0-100 */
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
  /** 显示器序号（0 起，与 `RecorderOptions` 里的 display 索引一致） */
  index: number;
  /** 给用户看的显示器名（含分辨率等信息） */
  friendlyName: string;
}

/** 摄像头（C# `RecordingCamera` 的 camelCase 投影）。 */
export interface RecorderCameraPayload {
  /** 系统设备 ID（拿去 `RecorderOptions` 用） */
  deviceName: string;
  /** 给人看的名字 */
  friendlyName: string;
}

/**
 * `native RecorderState` 的返回值 —— 页面初始化**一次往返**要拿的全部东西。
 *
 * 刻意的"胖聚合"（与 `HomeCards` 同思路）：设备枚举在宿主侧是同步的系统调用，
 * 分成 4 个方法只会让页面多 3 次往返、且中途可能因设备拔插而不一致。
 */
export interface RecorderDevicesPayload {
  /** 25 项配置的初始值（页面首次进入时填表，未改过的项保持它） */
  defaults: RecorderDefaultsPayload;
  /** 可用的麦克风（输入）设备清单 */
  audioInputDevices: RecorderAudioDevicePayload[];
  /** 可用的扬声器（输出）设备清单 */
  audioOutputDevices: RecorderAudioDevicePayload[];
  /** 可录制的显示器清单（序号与 `displayIndex` 对应） */
  displays: RecorderDisplayPayload[];
  /** 可用的摄像头清单（`isCaptureCam` 打开时用） */
  cameras: RecorderCameraPayload[];
  /** 默认选中的麦克风（第一台）；无设备时为 null（C# null 不序列化 → 键可能缺失） */
  defaultAudioInputDevice?: string | null;
  /** 默认选中的扬声器（第一台）；无设备时为 null */
  defaultAudioOutputDevice?: string | null;
  /** 当前是否有活跃会话 */
  active: boolean;
  /** 当前阶段（`idle` / `selecting` / `starting` / `recording` / `paused`），页面据此恢复按钮状态 */
  phase: RecorderPhaseName;
}

/** `native RecorderStart` 的返回值 */
export interface RecorderStartResult {
  /** 录制是否真的启动了（false 通常表示已有会话在跑或参数不合法） */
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
  /** 当前歌曲名（无则空串） */
  songName: string;
  /** 当前歌曲歌手（无则空串） */
  author: string;
  /** 音量 0.0~1.0 */
  volume: number;
  /** 播放模式名，与 C# `PlayModelEnum` 成员逐字一致 */
  mode: "ListLoop" | "SimpleLoop" | "RandomPlay" | "OrderPlay";
  /** 当前播放队列长度（列表循环/随机时用作"第几首"的分母） */
  queueCount: number;
  /** 当前歌词行（桌面歌词窗与页面共用） */
  lyricLine: string;
  /** 当前歌曲是否有带时间戳的歌词 */
  hasLyric: boolean;
  /** 桌面歌词窗是否显示 */
  lyricVisible: boolean;
  /**
   * 封面：本地缓存文件的绝对路径优先，云端歌未缓存图时给远程地址；无封面为空串。
   *
   * 🔴 本地路径要经宿主虚拟主机 `https://covers.yuandl/<文件名>` 加载
   * （WebView2 不能直接读 `file://`），远程地址可直接使用。
   */
  coverImage: string;
  /**
   * 封面本地文件的版本戳（写入时刻 Ticks，无本地图时为空串）。
   *
   * 🔴 封面文件名按稳定键生成，换封面后文件名不变 —— 不拼版本戳的话
   * WebView2 会命中图片缓存，"换了封面却还是旧图"。
   */
  coverVersion?: string;
}

/** `music.library`（及 `music.library` 查询结果）里的一首歌 —— C# `Music_Info` 的 camelCase 投影。 */
export interface MusicSongPayload {
  /**
   * 歌库主键。
   * 🔴 **负数 = 「仅缓存」的云歌曲**（点播只缓存、未入库，见 `hostApi.music.cloudPlay`）——
   * 库内主键恒为正，所以它不会和本地任何一行撞号。别拿负数 Id 去 `library` 里找。
   */
  id: number;
  /** 远程音频直链（云歌曲才有；本地曲目为空） */
  songUrl?: string;
  /** 本地音频绝对路径（已入库/已缓存时才有，优先于 `songUrl` 播放） */
  localSongUrl?: string;
  /** 远程封面地址（云歌曲才有） */
  picUrl?: string;
  /** 本地封面绝对路径（已缓存时才有，优先于 `picUrl`） */
  localPicUrl?: string;
  /** 歌曲名（列表主标题） */
  songName: string;
  /** LRC 歌词全文（无歌词时为空/缺失） */
  lyric?: string;
  /** 歌手（列表副标题） */
  author?: string;
  /** 音乐时长（秒） */
  songTime: number;
  /** 格式化时长（如 "03:45"） */
  formatSongTime?: string;
  /** 是否已收藏（决定爱心图标状态） */
  isLike: boolean;
  /** 入库/创建时间（宿主给的文本，如 `2026-10-12 15:04:05`） */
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
  /** 本页歌曲列表（越界页为空数组） */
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
  /** 当前是否有设备正在录屏 */
  isScreenRecording?: boolean;
  /** 正在录屏的设备序列号；空串表示没有录屏 */
  screenRecordDeviceId?: string;
  /** 全量设备（设备状态可能被宿主侧动作就地改写） */
  devices: AdbDevicePayload[];
}

/** `adb.output` 的负载 —— 输出日志整段（只含词条键/参数或原文，文案由前端渲染） */
export interface AdbLogEntryPayload {
  /** 时间戳（HH:mm:ss.fff，由宿主生成） */
  time: string;
  /** 词条键；为空表示原始工具输出（见 detail） */
  messageKey?: string | null;
  /** 词条占位符参数（键与词条占位符一致） */
  messageParams?: Record<string, string> | null;
  /** 原始文本（adb / 环境服务的自由输出，属数据） */
  detail?: string | null;
}

/** ADB 设备 —— C# `DeviceInfo` 的 camelCase 投影（`ipAddress` 已转字符串）。 */
export interface AdbDevicePayload {
  /** 设备唯一标识（ADB 侧的 device id / 序列号） */
  id: string;
  /** 设备名（用户可读，用于卡片标题） */
  name: string;
  /** 型号（`ro.product.model`） */
  model: string;
  /** 厂商（`ro.product.manufacturer`） */
  manufacturer: string;
  /** Android 版本号（如 `13`） */
  version: string;
  /** 无线调试用的 IP 地址；未连接无线设备时为缺失 */
  ipAddress?: string;
  /** MAC 地址（部分设备/系统版本下为空串） */
  macAddress: string;
  /** C# `DeviceType`：0 未知 / 1 模拟器 / 2 手机 / 3 平板 / 4 电视 / 5 穿戴 */
  type: number;
  /** C# `DeviceState`：0 未知 / 1 离线 / 2 在线 / 3 未授权 / 4 加载中 */
  state: number;
  /** ADB 序列号（`adb devices` 输出里的那一列） */
  serialNumber: string;
  /** 分辨率文本（如 `1080x2340`） */
  resolution: string;
  /** 屏幕密度（dpi） */
  density: number;
  /** Android API Level（如 34；取不到为 0） */
  apiLevel?: number;
  /** 电池电量百分比（0-100） */
  batteryLevel?: number;
  /** 电池充电状态（Charging / Discharging / NotCharging / Full / Unknown） */
  batteryStatus?: string;
  /** 是否正在查看该设备的日志（决定日志面板挂在哪台设备上） */
  isOpenLog: boolean;
  /** 总内存（字节） */
  totalMemory: number;
  /** 可用内存（字节） */
  availableMemory: number;
  /** CPU 核心数 */
  cpuCores: number;
  /** CPU 型号文本 */
  cpuModel: string;
  /** 存储总容量（字节） */
  totalStorage: number;
  /** 已用存储（字节） */
  usedStorage: number;
  /** 可用存储（字节） */
  availableStorage: number;
  /** AVD 镜像目录（模拟器才有；真机为空串） */
  avdPath: string;
  /** Android 版本（`ro.build.version.release`，如 `13`） */
  androidVersion: string;
  /** 设备属性表（`getprop` 关键项，键值均为文本） */
  properties: Record<string, string>;
  /** 是否模拟器（决定"启动/关闭模拟器"类按钮是否可用） */
  isEmulator: boolean;
  /** 当前 ADB 连接是否正常（false 可能是离线/未授权） */
  isConnected: boolean;
  /** 是否为「可连接设备」（无线调试已配对但未连上时为 true） */
  isConnectDev: boolean;
  /** 展示用名称（宿主已按「厂商 型号」拼好，缺失时回落到设备名） */
  displayName: string;
}

/** 设备目录项 —— C# `AdbSession.DeviceFileEntry` 的 camelCase 投影。 */
export interface AdbDeviceFilePayload {
  /** 文件或目录名 */
  name: string;
  /** 是否为目录 */
  isDirectory: boolean;
  /** 字节数（目录为 0） */
  size: number;
  /** 修改时间文本（设备原始格式） */
  modified: string;
}

/** `adb.listFiles` 的结果 —— 设备目录内容。 */
export interface AdbFileListPayload {
  /** 实际列出的目录路径 */
  path: string;
  /** 目录项列表（目录在前） */
  entries: AdbDeviceFilePayload[];
}

/** `adb.stopScreenRecord` 的结果 —— 录屏文件在电脑上的保存路径。 */
export interface AdbRecordStopPayload {
  /** 录屏文件绝对路径 */
  savedPath: string;
}

/** 已安装应用 —— C# `ApkInfo` 的 camelCase 投影。 */
export interface AdbApkPayload {
  /** APK 文件绝对路径（安装时交给宿主） */
  filePath: string;
  /** 包名（如 `com.android.settings`） */
  packageName: string;
  /** 版本名（`versionName`，如 `1.2.3`） */
  versionName: string;
  /** 版本号（`versionCode`，单调递增整数） */
  versionCode: number;
  /** 应用显示名（启动器里看到的名称） */
  appName: string;
  /** 支持的最低 SDK 版本 */
  minSdkVersion: number;
  /** 编译目标 SDK 版本 */
  targetSdkVersion: number;
  /** 安装包体积的展示文本（宿主已格式化，如 `12.3 MB`） */
  fileSize: string;
  /** 该包是否已安装在当前设备上 */
  isInstalled: boolean;
  /** 是否为系统应用（系统应用一般不允许直接卸载） */
  isSystem: boolean;
  /** 设备上已安装版本的版本名；未安装为空串 */
  installedVersion: string;
  /** PNG base64 或绝对路径（空则前端用兜底图） */
  icon?: string;
}

/** `adb.apps` 的负载 —— 应用信息后台补全后的全量列表。 */
export interface AdbAppsPayload {
  /** 最新应用列表（名称/版本/图标已补全） */
  apps: AdbApkPayload[];
}

/** 环境检查结果 —— C# `EnvironmentCheckResult` 的 camelCase 投影。 */
export interface AdbEnvCheckPayload {
  /** 是否检测到可用的 JDK（`java -version` 能跑通） */
  hasJava: boolean;
  /** 是否已安装 platform-tools（含 adb.exe） */
  hasPlatformTools: boolean;
  /** 是否已安装 emulator（模拟器主程序） */
  hasEmulator: boolean;
  /** 是否已下载系统镜像（创建 AVD 的前置条件） */
  hasSystemImages: boolean;
  /** 是否已安装 build-tools（字段名沿用了 C# 侧的小写 `b`） */
  hasbuildTools: boolean;
  /** 是否配置了 `ANDROID_AVD_HOME` 环境变量 */
  hasAvdHome: boolean;
  /** 是否检测到第三方模拟器（MuMu / 夜神等） */
  hasSimulator: boolean;
  /** 检测到的第三方模拟器名称列表（设备类型标识） */
  simulators: string[];
}
