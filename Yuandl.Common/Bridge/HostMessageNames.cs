// 【模块】Yuandl.Common/Bridge/HostMessageNames.cs
// 【性质】通用工具库（宿主与 Services 共用，无前端直连）
namespace Yuandl.Common.Bridge;

/// <summary>
/// 桥接消息名常量（宿主 ↔ 前端）。
/// </summary>
/// <remarks>
/// ⚠️ 前端有一份对应常量（<c>Yuandl.Web/src/api/messages.ts</c>），改这里必须同步改那边。
/// 消息名是**字符串契约**，拼错不会编译报错，只会静默收不到 —— 这是本方案里最容易踩的暗坑。
/// </remarks>
public static class HostMessageNames
{
    /// <summary>
    /// 前端上报：前端路由已变化。payload: <c>{ path }</c>
    /// </summary>
    public const string RouteChanged = "route.changed";

    /// <summary>
    /// 前端请求：把随消息附带的拖拽文件解析为绝对路径。
    /// payload: <c>{ requestId }</c>；文件本身走 <c>AdditionalObjects</c> 侧信道。
    /// </summary>
    public const string DropPathsRequest = "drop.paths.request";

    /// <summary>
    /// 宿主回推：拖拽文件路径解析完成。
    /// payload: <c>{ requestId, paths[] }</c>（<c>paths</c> 为空表示拿不到路径）。
    /// </summary>
    public const string DropPathsResolved = "drop.paths";

    /// <summary>
    /// 宿主回推：全局热键被按下。payload: <c>{ name, display }</c>
    /// </summary>
    public const string HotkeyPressed = "hotkey.pressed";

    /// <summary>
    /// 宿主回推：窗口状态变化（最大化 / 还原 / 最小化）。
    /// payload: <c>{ isMaximized, state }</c>。
    /// </summary>
    /// <remarks>
    /// 🔴 标题栏由前端绘制后，最大化状态必须由宿主推送：用户还能通过
    /// <c>Win+↑</c>、双击标题栏、系统菜单改变窗口状态，前端无从感知。
    /// </remarks>
    public const string WindowState = "window.state";

    /// <summary>
    /// 前端请求：打开 WebView2 开发者工具（F11/F12/Ctrl+Shift+I）。仅 Debug 构建响应。
    /// </summary>
    public const string DevToolsRequest = "devtools.request";

    /// <summary>
    /// 前端请求：整页刷新（F5 / Ctrl+F5 / Ctrl+Shift+R / 右键「刷新页面」）。
    /// 宿主清 HTTP 缓存后 <c>CoreWebView2.Reload()</c>，等价于硬刷新。
    /// </summary>
    /// <remarks>
    /// 🔴 为什么不让前端 <c>location.reload()</c>：WebView2 有独立 HTTP 缓存，
    /// 模块图失效（控制台报 <c>Failed to fetch dynamically imported module</c>）时
    /// 普通 reload 只会把同一批过期模块再拉一遍，问题原样复现。
    /// </remarks>
    public const string ReloadRequest = "app.reload";

    /// <summary>
    /// 宿主回推：路由已同步到原生导航。payload: <c>{ path, matched }</c>
    /// </summary>
    public const string RouteSynced = "route.synced";

    /// <summary>
    /// 宿主回推：请前端跳到指定路由（目前由桌面日历挂件的「回到日历页」使用）。
    /// payload: <c>{ path }</c>
    /// </summary>
    /// <remarks>
    /// 🔴 宿主不能直接改前端路由，只能"请"前端跳：路由表、页签状态都在前端，
    /// 宿主侧的窗口管理器只会把窗口带到前面，落点页由前端收到本消息后自己 push。
    /// </remarks>
    public const string WidgetOpenRoute = "widget.openRoute";

    /// <summary>
    /// 宿主回推：灵动岛快速搜索请求打开某工具。payload: <c>{ path }</c>
    /// </summary>
    public const string IslandOpenTool = "island.openTool";

    /// <summary>
    /// 宿主回推：灵动岛番茄钟卡片上的控制按钮（暂停/跳过）。payload: <c>{ action }</c>
    /// </summary>
    /// <remarks>
    /// 番茄计时状态在前端番茄页里，宿主只能"请"前端执行：页面收到后自己处理。
    /// </remarks>
    public const string IslandPomodoroCommand = "island.pomodoroCommand";

    /// <summary>
    /// 宿主回推：批量替换进度。payload: <c>{ taskId, progress, currentPath }</c>
    /// </summary>
    public const string TextReplaceProgress = "textreplace.progress";

    /// <summary>
    /// 宿主回推：批量替换完成。payload: <c>{ taskId, files, count, elapsedMs, canceled }</c>
    /// </summary>
    public const string TextReplaceDone = "textreplace.done";

    /// <summary>
    /// 宿主回推：ping 输出一行。payload: <c>{ taskId, line }</c>
    /// </summary>
    public const string PingOutput = "ping.output";

    /// <summary>
    /// 宿主回推：ping 完成。payload: <c>{ taskId, exitCode }</c>
    /// </summary>
    public const string PingDone = "ping.done";

    /// <summary>
    /// 宿主回推：注册表扫描到一个匹配。payload: <c>{ taskId, address, valueName, valueData }</c>
    /// </summary>
    public const string RegistryScanResult = "registryscan.result";

    /// <summary>
    /// 宿主回推：注册表扫描完成。payload: <c>{ taskId, count }</c>
    /// </summary>
    public const string RegistryScanDone = "registryscan.done";

    /// <summary>
    /// 宿主回推：文件搜索的**一批**命中。payload: <c>{ taskId, items: [{ isDirectory, fileName, filePath, fileSize, lastModified }] }</c>
    /// </summary>
    /// <remarks>
    /// 🔴 批量而非逐条：整盘搜索命中上万条时，逐条推送 = 上万次
    /// <c>PostWebMessageAsJson</c> + 前端上万次响应式数组 push（每次都触发 el-table 重排），
    /// 主线程会被彻底占死（用户反馈「搜索时切页面卡到无响应」）。宿主侧攒批，
    /// 满 200 条或距上次推送 ≥120ms 才发一次。
    /// </remarks>
    public const string FileSearchResults = "filesearch.results";

    /// <summary>
    /// 宿主回推：文件搜索的当前遍历目录（进度）。payload: <c>{ taskId, dir }</c>
    /// </summary>
    /// <remarks>
    /// 节流到 200ms 一条：整盘遍历每秒可能有上千个目录，逐目录推送同样是主线程灾难。
    /// </remarks>
    public const string FileSearchProgress = "filesearch.progress";

    /// <summary>
    /// 宿主回推：文件搜索完成。payload: <c>{ taskId, count }</c>
    /// </summary>
    public const string FileSearchDone = "filesearch.done";

    /// <summary>
    /// 宿主回推：垃圾清理进度。payload: <c>{ taskId, phase, status, message, currentName, currentIndex, total, percentage }</c>
    /// </summary>
    public const string JunkCleanerProgress = "junkcleaner.progress";

    /// <summary>
    /// 宿主回推：重复文件扫描进度。
    /// payload: <c>{ phase, currentDir, scannedFiles, candidates, groups, elapsedMs }</c>
    /// </summary>
    /// <remarks>
    /// 扫描是三层递进（元数据分组 → 首尾块哈希 → 全量 SHA-256），
    /// <c>phase</c> 取 <c>walk</c> / <c>block</c> / <c>full</c>，前端据此显示"正在扫描哪个阶段"。
    /// 每 200 个文件或每 150ms 推一次，节流避免刷爆消息通道。
    /// </remarks>
    public const string DuplicateScanProgress = "duplicate.scan-progress";

    /// <summary>
    /// 宿主回推：磁盘空间分析扫描进度。
    /// payload: <c>{ currentDir, scannedBytes, scannedFiles, scannedDirs, scannedEntries, totalBudget, percent, elapsedMs }</c>
    /// </summary>
    /// <remarks>
    /// 扫一张大目录（如 <c>C:\</c>）要几秒到几十秒，没有进度用户只会以为卡死。
    /// 每 400 个文件或每 120ms 推一次，节流避免刷爆消息通道。
    /// <c>percent</c> 按条目预算（40 万）推算，且上限 99 —— 剩下那 1% 留给真正完成。
    /// </remarks>
    public const string DiskUsageProgress = "diskusage.progress";

    /// <summary>
    /// 宿主回推：垃圾清理扫描到一个有结果的类别。payload: <c>{ taskId, index, name, size, details[] }</c>
    /// </summary>
    public const string JunkCleanerItem = "junkcleaner.item";

    /// <summary>
    /// 宿主回推：垃圾清理扫描/清理完成。payload: <c>{ taskId, phase, canceled, totalSize, successItems, failedItems, cancelledItems }</c>
    /// </summary>
    public const string JunkCleanerDone = "junkcleaner.done";

    /// <summary>
    /// 宿主回推：Socket 调试日志一行。payload: <c>{ source, level, message, time }</c>
    /// </summary>
    public const string SocketLog = "socket.log";

    /// <summary>
    /// 宿主回推：Socket 服务端开关状态。payload: <c>{ running, text }</c>
    /// </summary>
    public const string SocketServerState = "socket.server.state";

    /// <summary>
    /// 宿主回推：Socket 服务端客户端列表变化。payload: <c>{ clients: [{ connId, ip, port }] }</c>
    /// </summary>
    public const string SocketServerClients = "socket.server.clients";

    /// <summary>
    /// 宿主回推：Socket 客户端状态。payload: <c>{ on, text, connected, connId }</c>
    /// </summary>
    public const string SocketClientState = "socket.client.state";

    /// <summary>
    /// 宿主回推：MQTT 调试日志一行。payload: <c>{ source, level, message, time }</c>
    /// </summary>
    public const string MqttLog = "mqtt.log";

    /// <summary>
    /// 宿主回推：MQTT broker 开关状态。payload: <c>{ running, text }</c>
    /// </summary>
    public const string MqttServerState = "mqtt.server.state";

    /// <summary>
    /// 宿主回推：MQTT broker 已连接客户端列表。payload: <c>{ clients: [{ clientId, endpoint }] }</c>
    /// </summary>
    public const string MqttServerClients = "mqtt.server.clients";

    /// <summary>
    /// 宿主回推：MQTT 客户端状态。payload: <c>{ running, text }</c>
    /// </summary>
    public const string MqttClientState = "mqtt.client.state";

    /// <summary>
    /// 宿主回推：串口状态（开关 / 计数 / 状态文本 / 可用串口）。payload: <c>{ open, buttonText, portText, ports[], rxCount, txCount, paused }</c>
    /// </summary>
    public const string SerialState = "serial.state";

    /// <summary>
    /// 宿主回推：串口接收区文本。payload: <c>{ text, append }</c>（append=false 表示整体替换）
    /// </summary>
    public const string SerialRx = "serial.rx";

    /// <summary>
    /// 宿主回推：数据库同步进度。payload: <c>{ taskId, taskName, totalTables, completedTables, overallProgress, status, currentTableName, elapsedSeconds, estimatedRemainingSeconds, message, totalRows, syncedRows }</c>
    /// </summary>
    public const string DbSyncProgress = "dbsync.progress";

    /// <summary>
    /// 宿主回推：数据库同步任务结束。payload: <c>{ taskId, taskName, status, message, isComple }</c>
    /// </summary>
    public const string DbSyncCompleted = "dbsync.completed";

    /// <summary>
    /// 宿主回推：端口转发日志一行。payload: <c>{ id, message }</c>（时间戳前缀由页面拼）
    /// </summary>
    public const string PortProxyLog = "portproxy.log";

    /// <summary>
    /// 宿主回推：一次 API 请求结束（含网络层失败与用户取消）。
    /// payload: <c>{ taskId, response }</c>（<c>response</c> 形状见 <c>Services/Http/ApiHttpResult</c>）。
    /// </summary>
    public const string ApiClientResponse = "apiclient.response";

    /// <summary>
    /// 宿主回推：WebSocket 会话事件。
    /// payload: <c>{ sessionId, kind, text, sent, received, extra }</c>，
    /// <c>kind</c> 取 <c>open</c> / <c>message</c> / <c>close</c> / <c>error</c>。
    /// </summary>
    public const string ApiClientWs = "apiclient.ws";

    /// <summary>
    /// 宿主回推：屏幕取色进行中，光标下的颜色变了。
    /// payload: <c>{ a, r, g, b, x, y }</c>。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="ColorPickerDone"/> 的区别：这条是**过程**（鼠标每移到一个新颜色就报一次），
    /// 页面据此实时刷新浮窗文案与预览；页面若不在前台/未挂载，丢掉它没有任何副作用。
    /// </remarks>
    public const string ColorPickerColor = "colorpicker.color";

    /// <summary>
    /// 宿主回推：用户按下左键，取色完成。
    /// payload: <c>{ a, r, g, b, x, y }</c>。
    /// </summary>
    /// <remarks>
    /// 宿主只报"取到了哪个像素"这一事实。不带 <c>#</c>、不补前导零的 ARGB 十六进制小写串
    /// 形态的色名（如 <c>ff0000ff</c>）由前端 <c>drawingColorName()</c> 复现后调剪贴板桥接，
    /// 不在两处维护这份怪癖。
    /// </remarks>
    public const string ColorPickerDone = "colorpicker.done";

    /// <summary>
    /// 宿主回推：取色被取消（右键 / 会话异常收尾）。payload: 无。
    /// </summary>
    public const string ColorPickerCancel = "colorpicker.cancel";

    /// <summary>
    /// 宿主回推：AI 回复的**一段增量正文**。
    /// payload: <c>{ taskId, content }</c>。
    /// </summary>
    /// <remarks>
    /// 一次流式回复会产生很多条（每收到一个 SSE 帧就追加一次），
    /// 页面据此把文本逐片拼到待回复的气泡上（逐片追加）。
    /// 空增量不会发（追加空串是空操作）。
    /// </remarks>
    public const string ChatDelta = "chat.delta";

    /// <summary>
    /// 宿主回推：一次 AI 回复结束（正常结束 / HTTP 失败 / 异常 / 取消）。
    /// payload: <c>{ taskId, canceled, failed, errorMessage }</c>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 三种收尾页面必须能区分，故这里一次给全：
    /// <list type="bullet">
    ///   <item><c>errorMessage</c> 非空 → 页面把错误原文**整段替换**已流出的正文；</item>
    ///   <item><c>failed</c> / <c>canceled</c> → 页面把消息角色改成 <c>system</c>；</item>
    ///   <item>两者皆无 → 正常结束。</item>
    /// </list>
    /// 无论哪种，页面都要**把这条 AI 消息落库**。
    /// </para>
    /// </remarks>
    public const string ChatDone = "chat.done";

    /// <summary>
    /// 宿主回推：GIF 录制会话的状态变化。
    /// payload: <c>{ active, phase, frameCount, elapsedSeconds, regionWidth, regionHeight }</c>。
    /// </summary>
    /// <remarks>
    /// 覆盖「用户框选了多大一块」「开始录了」「暂停了」「录到第几帧」这些**过程**事实。
    /// 页面据此刷新按钮文案与计时；页面没挂载时丢弃无害。
    /// </remarks>
    public const string GifState = "gif.state";

    /// <summary>
    /// 宿主回推：GIF 录制会话收尾（完成 / 取消 / 失败）。
    /// payload: <c>{ canceled, filePath, fileName, frameCount, sizeBytes, width, height, durationMs, error }</c>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 与 <see cref="GifState"/> 的区别：这条是**终态并且只发一次**，页面以它为准决定要不要去读成品图。
    /// </para>
    /// <para>
    /// 🔴 <c>canceled == true</c> 时 <c>filePath</c> 恒为空串 —— 半成品文件已被宿主删除，
    /// 页面不要拿旧路径去读（会得到一个"文件不存在"的报错，而不是干净的空状态）。
    /// </para>
    /// </remarks>
    public const string GifDone = "gif.done";

    /// <summary>
    /// 宿主回推：音乐播放状态（播放中每秒一条 + 每次状态变化立即一条）。
    /// payload: <c>{ active, playing, positionSeconds, totalSeconds, songId, songName, author,
    /// volume, mode, queueCount, lyricLine, hasLyric, lyricVisible }</c>。
    /// </summary>
    /// <remarks>
    /// 页面据此刷新控制条/进度/歌词；桌面歌词窗由会话直接驱动，不经过本通道。
    /// 页面未挂载时丢弃无害（会话照常推）。
    /// </remarks>
    public const string MusicState = "music.state";

    /// <summary>
    /// 宿主回推：歌库变更（导入/云添加/收藏/删除）。
    /// payload: <c>{ changed: true }</c>，页面收到后重拉 <c>music.library</c>。
    /// </summary>
    public const string MusicLibrary = "music.library";

    /// <summary>
    /// 宿主回推：文本转语音合成/批量状态（TextToSpeech）。
    /// payload: <c>{ playing, batchRunning, progress }</c> —— 播放按钮/批量按钮的状态机
    /// 与批量进度文案（逐字对齐旧 ProgressValue）。
    /// </summary>
    public const string TtsState = "tts.state";

    /// <summary>
    /// 宿主回推：ADB 页面状态（AdbTool）。
    /// payload: <c>{ isOperationInProgress, isOpenLog, installRunning, adbPath,
    /// connectButtonText, connectButtonAppearance }</c>。
    /// </summary>
    public const string AdbState = "adb.state";

    /// <summary>
    /// 宿主回推：ADB 输出日志**整段**（非增量）。
    /// payload: <c>{ entries }</c> —— 每条含时间戳与词条键/参数（或外部原文），由前端渲染。
    /// </summary>
    public const string AdbOutput = "adb.output";

    /// <summary>
    /// 宿主回推：logcat 内容（最后 100 行整段）。
    /// payload: <c>{ content }</c>。
    /// </summary>
    public const string AdbLogcat = "adb.logcat";

    /// <summary>
    /// 宿主回推：应用信息后台补全结果（整段应用列表）。
    /// payload: <c>{ apps }</c> —— 名称/版本/图标补全后前端直接替换列表。
    /// </summary>
    public const string AdbApps = "adb.apps";

    /// <summary>
    /// 宿主回推：**导航卡片全局热键命中**（概览页）。
    /// payload: <c>{ id, name, title, route, display }</c> ——
    /// <c>route</c> 是宿主用 <c>LegacyPageRoutes</c> 把卡片旧页面类名翻出来的路由，
    /// 前端收到后直接 <c>router.push(route)</c>。
    /// 与 <see cref="HotkeyPressed"/>（固定「激活窗口」热键）是两条消息：
    /// 前者是**跳页**，后者只是**唤起窗口 + 自检展示**。
    /// </summary>
    public const string HomeHotkey = "home.hotkey";

    /// <summary>
    /// 宿主回推：截图会话终态（ScreenCut 页，§6.61）。
    /// payload: <c>{ canceled, savedPath, base64, width, height, clipboardCopied, notice }</c> ——
    /// <c>base64</c> 是 <b>PNG</b>（无损，前端直接塞 <c>&lt;img src="data:image/png;base64,…"&gt;</c>）；
    /// 走「保存」按钮时 <c>savedPath</c> 非空、<c>base64</c> 为空（保存路径不回填页面图片）；
    /// <c>notice</c> 是给用户的提示文案（前端负责展示）。
    /// </summary>
    public const string ScreenCutDone = "screencut.done";

    /// <summary>
    /// 宿主回推：FFConverter 日志一行。
    /// payload: <c>{ taskId, line }</c>（<c>taskId</c> 为空表示会话级日志，不归属具体文件）。
    /// </summary>
    public const string FFConverterLog = "ffconverter.log";

    /// <summary>
    /// 宿主回推：FFConverter 单个任务的进度快照。
    /// payload: <c>{ taskId, status, progress, totalDuration, fps, frame, bitrate, outputSizeBytes, error }</c>。
    /// </summary>
    /// <remarks>
    /// 这是**过程**通知（每个 progress 键都刷一次，一秒可能多条），页面按 <c>taskId</c> 对行更新；
    /// 页面未挂载时丢弃无害。
    /// </remarks>
    public const string FFConverterProgress = "ffconverter.progress";

    /// <summary>
    /// 宿主回推：FFConverter 单个任务终态（完成 / 取消 / 失败）。
    /// payload: <c>{ taskId, status, error, progress, outputSizeBytes, outputPath }</c>。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="FFConverterProgress"/> 的区别：这条**只发一次**，页面以它为准决定是否提示"是否打开输出目录"。
    /// </remarks>
    public const string FFConverterDone = "ffconverter.done";

    /// <summary>
    /// 宿主回推：HTML 转视频的日志一行。
    /// payload: <c>{ taskId?, messageKey?, messageParams?, detail? }</c>（<c>taskId</c> 为空表示会话级日志）。
    /// </summary>
    /// <remarks>
    /// 自家步骤走 <c>messageKey</c>（词条由前端渲染），浏览器/ffmpeg 的原始输出走 <c>detail</c>（不翻译）。
    /// </remarks>
    public const string HtmlVideoLog = "htmlvideo.log";

    /// <summary>
    /// 宿主回推：HTML 转视频单个任务的进度快照。
    /// payload: <c>{ taskId, status, phase, progress, renderedFrames, totalFrames, realFps, elapsedSeconds, outputSizeBytes }</c>。
    /// </summary>
    /// <remarks>
    /// <c>phase</c> 取 <c>render</c>（浏览器实时录制）/ <c>encode</c>（ffmpeg 编码）/ <c>done</c>。
    /// 录制阶段约 200ms 一条、编码阶段按 ffmpeg 的 <c>out_time_us</c> 触发，页面按 <c>taskId</c> 对行更新。
    /// </remarks>
    public const string HtmlVideoProgress = "htmlvideo.progress";

    /// <summary>
    /// 宿主回推：HTML 转视频单个任务的终态（完成 / 取消 / 失败），**只发一次**。
    /// payload: <c>{ taskId, status, error, progress, realFps, frames, elapsedSeconds, outputPath, outputSizeBytes }</c>。
    /// </summary>
    /// <remarks>
    /// 页面以这条为准决定是否提示「打开输出目录」；<c>status == "Completed"</c> 时
    /// <c>outputPath</c> 才指向真实存在的成品。
    /// </remarks>
    public const string HtmlVideoDone = "htmlvideo.done";

    /// <summary>
    /// 宿主回推：字幕转语音的过程进度。
    /// payload: <c>{ phase, currentIndex, total, progress, elapsedSeconds, detail }</c>。
    /// </summary>
    /// <remarks>
    /// <c>phase</c> 取 <c>synth</c>（逐句合成）/ <c>fit</c>（超长句变速）/ <c>encode</c>（拼接与编码）。
    /// </remarks>
    public const string SubtitleTtsProgress = "subtitletts.progress";

    /// <summary>
    /// 宿主回推：字幕转语音的终态（完成 / 取消 / 失败），**只发一次**。
    /// payload: <c>{ status, outputPath, error, cueCount, speedAdjusted, audioSeconds }</c>。
    /// </summary>
    /// <remarks>
    /// <c>status == "Completed"</c> 时 <c>outputPath</c> 才指向真实存在的成品音频。
    /// </remarks>
    public const string SubtitleTtsDone = "subtitletts.done";

    /// <summary>
    /// 宿主回推：VideoTranscript（视频文案提取）过程进度。
    /// payload: <c>{ taskId, phase, percent, segmentIndex?, text?, bytesDone?, bytesTotal? }</c>。
    /// </summary>
    /// <remarks>
    /// <c>phase</c>：<c>extract</c>（ffmpeg 抽音）/ <c>transcribe</c>（Whisper 转写）/ <c>download</c>（模型下载，
    /// 此时 taskId 为 <c>model:&lt;id&gt;</c>）。节流后约 300~400ms 一条，页面按 <c>taskId</c> 对行。
    /// </remarks>
    public const string VideoTranscriptProgress = "videoTranscript.progress";

    /// <summary>
    /// 宿主回推：VideoTranscript 终态（转写完成 / 取消 / 失败；模型下载完成）。
    /// payload: <c>{ taskId, status, segments?, plainText?, durationSeconds?, messageKey?, error? }</c>。
    /// </summary>
    /// <remarks>
    /// <c>segments</c> 为 <c>{ start, end, text }[]</c>（时间戳秒）；<c>plainText</c> 为去时间戳合并文案。
    /// 这条<b>只发一次</b>，页面以它为准收尾。
    /// </remarks>
    public const string VideoTranscriptDone = "videoTranscript.done";

    /// <summary>
    /// 宿主回推：视频直链下载进度（视频直链解析页的「下载」操作）。
    /// payload: <c>{ taskId, percent, bytesDone, bytesTotal, speedBytesPerSec }</c>。
    /// </summary>
    /// <remarks>
    /// <c>bytesTotal</c> 为 -1 表示总大小未知（yt-dlp 回落路径只有百分比）；节流后约 200ms 一条。
    /// </remarks>
    public const string VideoLinkDownloadProgress = "videoLink.downloadProgress";

    /// <summary>
    /// 宿主回推：视频直链下载终态（完成 / 取消 / 失败）。
    /// payload: <c>{ taskId, status, filePath?, error? }</c>。
    /// </summary>
    /// <remarks>
    /// 这条<b>只发一次</b>，页面以它为准收尾并清下载状态。
    /// </remarks>
    public const string VideoLinkDownloadDone = "videoLink.downloadDone";

    /// <summary>
    /// 宿主回推：一键环境部署日志一行（FrontEnvDev 页）。
    /// payload: <c>{ text }</c>（<c>text</c> 已含换行与 emoji 前缀，前端直接追加）。
    /// </summary>
    /// <remarks>
    /// 日志为整段文本**追加**（不做时间戳前缀、不做行数截断）。
    /// </remarks>
    public const string FrontEnvDevLog = "frontenvdev.log";

    /// <summary>
    /// 宿主回推：一键环境部署进度（FrontEnvDev 页）。
    /// payload: <c>{ percent, text, currentStep }</c>。
    /// </summary>
    /// <remarks>
    /// <c>percent</c> 按步骤<b>权重加权</b>计算。
    /// </remarks>
    public const string FrontEnvDevProgress = "frontenvdev.progress";

    /// <summary>
    /// 宿主回推：一键环境部署终态（FrontEnvDev 页）。
    /// payload: <c>{ success, canceled, message }</c>。
    /// </summary>
    public const string FrontEnvDevDone = "frontenvdev.done";

    /// <summary>
    /// 宿主回推：Vite 项目搭建日志一行（ViteScaffold 页）。
    /// payload: <c>{ taskId, messageKey?, messageParams?, detail?, level }</c>。
    /// </summary>
    /// <remarks>
    /// 两种来源：自家步骤走 <c>messageKey</c>（词条由前端渲染），
    /// 包管理器 / git 的原始输出走 <c>detail</c>（不翻译）。
    /// <c>level</c> 取 <c>info</c> / <c>warn</c> / <c>error</c>。
    /// </remarks>
    public const string ViteScaffoldLog = "vitescaffold.log";

    /// <summary>
    /// 宿主回推：Vite 项目搭建终态（ViteScaffold 页）。
    /// payload: <c>{ taskId, success, canceled, directory, messageKey?, messageParams? }</c>。
    /// </summary>
    public const string ViteScaffoldDone = "vitescaffold.done";

    /// <summary>
    /// 宿主回推：依赖安装日志（#12 依赖引导）。
    /// payload: <c>{ taskId, line, level }</c>，<c>level</c> 取 <c>info</c> / <c>error</c> / <c>done</c>。
    /// </summary>
    public const string DependencyLog = "dependency.log";

    /// <summary>
    /// 宿主回推：依赖安装终态（#12 依赖引导）。
    /// payload: <c>{ taskId, ok, canceled, status? }</c>（<c>status</c> 为安装后重新探测的结果，成功时带上）。
    /// </summary>
    public const string DependencyDone = "dependency.done";

    /// <summary>
    /// 宿主回推：Git 代码审查的工作区变化（#10 GitDiffReviewer 复刻）。
    /// payload: <c>{ repoRoot, count }</c>（count 为当前未提交改动条目数）。
    /// </summary>
    public const string GitReviewTreeChanged = "gitreview.treeChanged";

    /// <summary>
    /// 宿主回推：Git 代码审查的 HEAD 变化（#10 GitDiffReviewer 复刻）。
    /// payload: <c>{ repoRoot, headSha }</c>。
    /// </summary>
    public const string GitReviewHeadChanged = "gitreview.headChanged";

    /// <summary>
    /// 宿主回推：录屏会话的状态变化（Recorder 页，§6.65）。
    /// payload: <c>{ active, phase, elapsedSeconds, regionWidth, regionHeight, displayIndex, outputPath }</c>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>phase</c> 取 <c>idle</c> / <c>selecting</c> / <c>starting</c> / <c>recording</c> /
    /// <c>paused</c> / <c>stopping</c> / <c>stopped</c>（<c>RecorderPhase</c> 的 camelCase）。
    /// </para>
    /// <para>
    /// 🔴 <b>状态同步契约</b>：录制中界面在**原生覆盖层**上（工具条），覆盖层在宿主
    /// （选区必须原生做），但**状态同步回页面**，
    /// 用户即使切走页面再回来也能看到"正在录制"。
    /// </para>
    /// </remarks>
    public const string RecorderState = "recorder.state";

    /// <summary>
    /// 宿主回推：录屏会话终态（完成 / 取消 / 失败），**只发一次**。
    /// payload: <c>{ canceled, savedPath, error, region, displayIndex }</c>。
    /// </summary>
    /// <remarks>
    /// 🔴 <c>canceled == true</c> 时 <c>savedPath</c> 恒为空串 —— 宿主已删除半成品文件，
    /// 页面不要拿旧路径去读。
    /// </remarks>
    public const string RecorderDone = "recorder.done";

    /// <summary>
    /// 宿主回推：键鼠回放进度。payload: <c>{ remainSeconds, loop }</c>
    /// </summary>
    /// <remarks>
    /// 倒计时阶段每秒一条（<c>loop=0</c>），正式回放阶段每轮开头一条（<c>remainSeconds=0</c>）。
    /// 页面据此刷新"剩余 N 秒"与"第 N 轮"。与 <see cref="MouseKeyDone"/> 的区别：
    /// 这条是**过程**，页面未挂载时丢弃无害。
    /// </remarks>
    public const string MouseKeyProgress = "mousekey.progress";

    /// <summary>
    /// 宿主回推：键鼠回放结束。payload: <c>{ ok, message }</c>。
    /// </summary>
    /// <remarks>
    /// 🔴 **只发一次**，且**用户主动取消时不发**（取消按常态路径处理、
    /// 不视为失败）—— 页面自己收掉"执行中"状态。
    /// </remarks>
    public const string MouseKeyDone = "mousekey.done";

    /// <summary>
    /// 宿主回推：键鼠录制「开始/停止」全局热键命中。payload: <c>{ action, display }</c>。
    /// </summary>
    /// <remarks>
    /// <c>action</c> 取 <c>"start"</c> / <c>"stop"</c>（对应 <c>Keyboard_Info</c> 表的
    /// <c>ActionType</c>）。前端收到后做与点击按钮等价的 toggle（开始键在录制中同样停止）。
    /// 录制时窗口已最小化/隐藏，页面本身收不到按键 —— 只有宿主侧的系统级热键能触发，
    /// 所以这条消息是"录到一半停下来"的**唯一**通道。
    /// </remarks>
    public const string MouseKeyHotkey = "mousekey.hotkey";

    /// <summary>
    /// 前端上报：主题已切换。
    /// payload: <c>{ theme }</c>，取 <c>light</c> / <c>dark</c> / <c>custom</c>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>为什么必须有这条</b>：前端是三套主题（<c>_themes.scss</c> 的
    /// <c>:root</c> / <c>html.dark</c> / <c>html[data-yd-theme='custom']</c>），
    /// 而原生区域（标题栏 / 窗口按钮 / 骨架屏 / 错误兜底页）的画笔在 <c>App.xaml</c> 里
    /// <b>硬编码了一套暗色</b>。没有这条消息，用户切到浅色主题后原生区域仍是深色面板 ——
    /// 这正是「前端与宿主视觉不一致」最刺眼的来源。
    /// </para>
    /// <para>
    /// 宿主收到后按 <c>ShellThemePalette</c> 换掉资源字典里的画笔颜色（键名不变，
    /// 故所有 <c>StaticResource</c> 引用自动跟随），无需重建窗口。
    /// </para>
    /// </remarks>
    public const string ThemeChanged = "theme.changed";

    /// <summary>
    /// 宿主回推：发现新版本（自动检查命中，24h 节流）。
    /// payload: <c>{ version, url, notes, downloadUrl }</c>。
    /// </summary>
    /// <remarks>
    /// 数据源是流水线自动发布的 Gitee Release（见 <c>UpdateChecker</c>）。
    /// 页面未挂载时丢弃无害 —— 下次启动会再查；手动检查走 <c>UpdateCheckNow</c> 桥接方法。
    /// </remarks>
    public const string UpdateAvailable = "update.available";

    /// <summary>
    /// 宿主回推：AI 工具（代码审查 / 正则 / 诊断 / SQL / 解释）回复的一段增量正文。
    /// payload: <c>{ taskId, content }</c>。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="ChatDelta"/> 分开而不复用，是因为两者语义不同：
    /// 聊天页把增量拼进"消息气泡"并落库，AI 工具页把增量拼成一份**待解析的 JSON**，
    /// 结束时要走完全不同的处理（结构化渲染 vs 直接展示）。
    /// 共用一个消息名会让两个页面的订阅互相串（同一窗口内切页时尤其明显）。
    /// </remarks>
    public const string AiStream = "ai.stream";

    /// <summary>
    /// 宿主回推：一次 AI 工具调用正常收尾（含用户取消）。
    /// payload: <c>{ taskId, canceled, content, elapsedMs, truncated, promptChars }</c>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>content</c> 是宿主累积的**完整正文**，页面以它为准（而不是自己拼增量）做解析与渲染。
    /// </para>
    /// <para>
    /// 🔴 取消也走这条（<c>canceled=true</c>），不算失败 —— 与 <c>chat.done</c> 同一约定。
    /// </para>
    /// </remarks>
    public const string AiDone = "ai.done";

    /// <summary>
    /// 宿主回推：一次 AI 工具调用失败。
    /// payload: <c>{ taskId, code, messageKey, detail }</c>。
    /// </summary>
    /// <remarks>
    /// <c>code</c> 取 <c>ai.notConfigured</c> / <c>ai.rateLimited</c> / <c>ai.contentTooLong</c> /
    /// <c>ai.upstreamError</c> / <c>ai.invalidPayload</c>；文案由前端按 <c>messageKey</c> 渲染，
    /// <c>detail</c> 只作数据展示（上游原文）。
    /// </remarks>
    public const string AiFailed = "ai.failed";
}