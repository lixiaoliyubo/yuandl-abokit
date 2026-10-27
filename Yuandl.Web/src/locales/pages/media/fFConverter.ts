/**
 * fFConverter 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 命名空间用 `fFConverter` —— `tools/check-migrated-pages.cjs` 的推导规则是
 *   「视图文件名去 `View` 后缀 + 首字母小写」，`FFConverterView` → `fFConverter`；
 * - 格式名（MP4 / MP3 …）、字节单位、宿主错误信息属于**数据**，不翻译；
 * - 状态文案放在 `status.*` 下，用 `computed` 随语言刷新。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  labelInputFolder: "媒体文件夹",
  labelOutputFolder: "输出文件夹",
  labelParallel: "并发度",
  placeholderInputFolder: "选择要转换的文件夹",
  btnPickFolder: "选择文件夹",
  parallelAuto: "自动",
  btnStart: "开始转换",
  btnStop: "停止转换",
  pickInputFolderTitle: "选择要转换的媒体文件夹",
  pickOutputFolderTitle: "选择输出文件夹",
  loadedFiles: "已载入 {count} 个文件",
  fileCount: "{count} 个文件",
  probing: "正在检测 ffmpeg 环境…",
  ffmpegMissing: "未检测到 ffmpeg.exe",
  ffmpegMissingDesc:
    "请将 ffmpeg.exe 放在程序目录，或在 appsettings.json 中配置 Ffmpeg:Path，或设置环境变量 YUANDL_FFMPEG。",
  ffmpegReady: "已就绪：{path}",
  summary: "共 {total} 个 · 成功 {done} · 失败 {failed} · 取消 {canceled}",
  btnOpenOutput: "打开输出目录",
  colFileName: "文件名",
  colFormat: "目标格式",
  colSize: "大小",
  colDuration: "时长",
  colProgress: "进度",
  colFps: "帧率",
  colOutputSize: "输出大小",
  colStatus: "状态",
  emptyJobs: "还没有转换任务",
  logEmpty: "转换日志将显示在这里。",
  status: {
    pending: "等待中",
    running: "转换中",
    completed: "已完成",
    canceled: "已取消",
    failed: "失败",
  },
  listSeparator: "，",
  partTotal: "共 {total} 个文件",
  partDone: "成功 {done}",
  partFailed: "失败 {failed}",
  partCanceled: "取消 {canceled}",
  msgBridgeUnavailable: "当前环境没有宿主桥接，格式转换不可用",
  msgFfmpegMissing: "未检测到 ffmpeg.exe，无法转换",
  errFormatRequired: "要转换的格式不能为空.",
  errInputRequired: "媒体文件夹不能为空.",
  errOutputRequired: "输出文件夹不能为空.",
  msgStarted: "已开始转换 {count} 个文件（并发度 {maxParallel}）",
  confirmStopBody: "确定要停止当前全部转换任务吗？",
  confirmStopOk: "停止",
  confirmStopCancel: "继续转换",
  msgStopRequested: "已请求停止，正在结束进程…",
  msgFinished: "转换结束：{parts}",
  logFfmpegMissing:
    "⚠️ 未检测到 ffmpeg.exe，请把它放到程序目录、配置 appsettings.json 的 Ffmpeg:Path，或设置环境变量 YUANDL_FFMPEG。",
  logProbeFailed: "探测 ffmpeg 失败：{msg}",
  log: {
    batchStart: "🚀 开始转换，共 {count} 个文件，并发度 {parallel}",
    fileStart: "🔄 开始转换：{file}",
    fileDone: "✅ 转换完成：{file}",
    fileFailed: "❌ 转换失败：{file}（退出码 {code}）",
    fileError: "❌ 转换异常：{file} — {reason}",
  },
  /** 宿主入参校验失败（宿主只回 messageKey + 参数） */
  errors: {
    invalidParams: "参数解析失败",
    formatUnsupported: "不支持的输出格式：{format}",
    outputNotFound: "输出文件夹不存在：{folder}",
    noMediaFiles: "目录中没有可转换的媒体文件（请检查格式筛选）",
  },
} as const;

const en: PageMessages<typeof zh> = {
  labelInputFolder: "Media folder",
  labelOutputFolder: "Output folder",
  labelParallel: "Parallelism",
  placeholderInputFolder: "Pick the folder to convert",
  btnPickFolder: "Pick folder",
  parallelAuto: "Auto",
  btnStart: "Start converting",
  btnStop: "Stop converting",
  pickInputFolderTitle: "Pick the media folder to convert",
  pickOutputFolderTitle: "Pick the output folder",
  loadedFiles: "Loaded {count} file(s)",
  fileCount: "{count} file(s)",
  probing: "Checking the ffmpeg environment…",
  ffmpegMissing: "ffmpeg.exe was not found",
  ffmpegMissingDesc:
    "Place ffmpeg.exe in the program directory, or set Ffmpeg:Path in appsettings.json, or set the YUANDL_FFMPEG environment variable.",
  ffmpegReady: "Ready: {path}",
  summary:
    "{total} total · {done} succeeded · {failed} failed · {canceled} canceled",
  btnOpenOutput: "Open the output folder",
  colFileName: "File name",
  colFormat: "Target format",
  colSize: "Size",
  colDuration: "Duration",
  colProgress: "Progress",
  colFps: "FPS",
  colOutputSize: "Output size",
  colStatus: "Status",
  emptyJobs: "No conversion job yet",
  logEmpty: "The conversion log will show up here.",
  status: {
    pending: "Pending",
    running: "Converting",
    completed: "Completed",
    canceled: "Canceled",
    failed: "Failed",
  },
  listSeparator: ", ",
  partTotal: "{total} file(s) in total",
  partDone: "{done} succeeded",
  partFailed: "{failed} failed",
  partCanceled: "{canceled} canceled",
  msgBridgeUnavailable:
    "There is no host bridge in the current environment, so format conversion is unavailable",
  msgFfmpegMissing: "ffmpeg.exe was not found, so conversion is unavailable",
  errFormatRequired: "The target format cannot be empty.",
  errInputRequired: "The media folder cannot be empty.",
  errOutputRequired: "The output folder cannot be empty.",
  msgStarted: "Started converting {count} file(s) (parallelism {maxParallel})",
  confirmStopBody:
    "Do you really want to stop all the running conversion jobs?",
  confirmStopOk: "Stop",
  confirmStopCancel: "Keep converting",
  msgStopRequested: "Stop requested; the processes are being terminated…",
  msgFinished: "Conversion finished: {parts}",
  logFfmpegMissing:
    "⚠️ ffmpeg.exe was not found — put it in the program directory, set Ffmpeg:Path in appsettings.json, or set the YUANDL_FFMPEG environment variable.",
  logProbeFailed: "Failed to probe ffmpeg: {msg}",
  log: {
    batchStart:
      "🚀 Starting the conversion: {count} file(s), concurrency {parallel}",
    fileStart: "🔄 Converting: {file}",
    fileDone: "✅ Conversion finished: {file}",
    fileFailed: "❌ Conversion failed: {file} (exit code {code})",
    fileError: "❌ Conversion error: {file} — {reason}",
  },
  errors: {
    invalidParams: "Could not parse the parameters.",
    formatUnsupported: "Unsupported output format: {format}",
    outputNotFound: "The output folder does not exist: {folder}",
    noMediaFiles:
      "No convertible media files were found in the folder (check the format filter).",
  },
};

export default { zh, en };

