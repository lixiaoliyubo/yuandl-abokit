/**
 * gifRecorder 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - `phases.*` 是宿主下发的五个会话阶段（框选 / 录制 / 暂停 / 完成 / 取消），
 *   加上页面自己的「空闲」；
 * - `fps.*` 是帧率下拉的选项文案（括号里是补充说明，**跟着语言走**）；
 * - 文件对话框的 filter 拆成「描述 / 通配符」两条 —— 原生 filter 用 `|`
 *   分隔，而 `|` 又是 vue-i18n 的复数分隔符，只能拆开存、页面再拼回去；
 * - 文件名、路径、尺寸、帧数是**数据**，不入词条。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  phases: {
    idle: "空闲",
    selecting: "等待框选区域",
    recording: "录制中",
    paused: "已暂停",
    finished: "已完成",
    canceled: "已取消",
  },
  fps: {
    fps5: "5 fps（文件最小）",
    fps10: "10 fps",
    fps15: "15 fps",
    fps20: "20 fps（与旧版一致）",
    fps25: "25 fps",
    fps30: "30 fps（最流畅、文件最大）",
  },
  settingsTitle: "录制设置",
  labelRecordCursor: "录制鼠标",
  optRecordCursor: "把鼠标指针画进每一帧",
  labelFps: "帧率",
  labelSaveDirectory: "保存目录",
  btnChoose: "选择",
  btnResetDirectory: "恢复为桌面",
  btnStart: "开始录制",
  btnCancel: "取消录制",
  defaultDirectory: "桌面（默认）",
  labelTimer: "计时",
  labelFrameCount: "已录帧数",
  labelRegion: "录制区域",
  hintSelectTitle: "请在屏幕上的覆盖层里框选录制区域",
  hintSelectBody:
    "把光标停在某个窗口上可直接框住它；框好后点控制条上的「开始录制」。按 Esc 或点右键取消。",
  hintRecordingTitle: "录制进行中",
  hintRecordingBody:
    "控制条上可暂停 / 继续；点「完成」结束并保存 GIF。录制期间你可以正常操作其他窗口，覆盖层与控制条都不会被录进画面。",
  hintAboutTitle: "关于 GIF 录制",
  hintAboutBody:
    "开始后宿主会先把本窗口最小化，再弹出全屏选区覆盖层。成品默认保存到桌面，文件名形如 2026-01-01-09-30-00.gif。",
  previewTitle: "成品预览",
  btnOpen: "打开",
  btnOpenFolder: "所在文件夹",
  btnSaveAs: "另存为…",
  emptyTitle: "还没有录制成品",
  emptyHint: "左侧选好参数后点「开始录制」，框选一块区域即可。",
  canceledTitle: "本次录制已取消",
  imgAlt: "录制的 GIF",
  previewSkipped: "成品体积较大（{size}），已跳过自动预览以免占满内存。",
  btnLoadPreviewAnyway: "仍然加载预览",
  btnLoadPreview: "加载预览",
  labelFileName: "文件名",
  labelSize: "体积",
  labelFrames: "帧数",
  labelDuration: "动画时长",
  labelDimensions: "画面尺寸",
  labelLocation: "保存位置",
  /** 动画时长（分钟 + 秒） */
  durationMinutes: "{minutes} 分 {seconds} 秒",
  /** 动画时长（不足一分钟） */
  durationSeconds: "{seconds} 秒",
  bridgeUnavailable: "当前环境没有宿主桥接，GIF 录制不可用",
  recordFailed: "录制失败：{msg}",
  canceledNoFile: "已取消录制，未生成文件",
  recordDone: "录制完成：{name}（{frames} 帧 · {size}）",
  pickFolderTitle: "选择 GIF 保存目录",
  loadFailed: "读取成品失败：{msg}",
  saveAsTitle: "另存为 GIF",
  savedAs: "已另存为 {path}",
  /** 文件对话框 filter：GIF 动图 */
  filterGifDesc: "GIF 动图 (*.gif)",
  filterGifPattern: "*.gif",
  /** 文件对话框 filter：所有文件 */
  filterAllDesc: "所有文件 (*.*)",
  filterAllPattern: "*.*",
  /** 宿主失败原因（按 code/词条键渲染） */
  errors: {
    sessionBusy: "已有一个进行中的录制会话",
  },
} as const;

const en: PageMessages<typeof zh> = {
  phases: {
    idle: "Idle",
    selecting: "Waiting for a region",
    recording: "Recording",
    paused: "Paused",
    finished: "Finished",
    canceled: "Canceled",
  },
  fps: {
    fps5: "5 fps (smallest file)",
    fps10: "10 fps",
    fps15: "15 fps",
    fps20: "20 fps (same as the legacy version)",
    fps25: "25 fps",
    fps30: "30 fps (smoothest, largest file)",
  },
  settingsTitle: "Recording settings",
  labelRecordCursor: "Record cursor",
  optRecordCursor: "Draw the mouse pointer into every frame",
  labelFps: "Frame rate",
  labelSaveDirectory: "Save directory",
  btnChoose: "Choose",
  btnResetDirectory: "Back to the desktop",
  btnStart: "Start recording",
  btnCancel: "Cancel recording",
  defaultDirectory: "Desktop (default)",
  labelTimer: "Timer",
  labelFrameCount: "Frames recorded",
  labelRegion: "Recording region",
  hintSelectTitle: "Select the recording region in the overlay on screen",
  hintSelectBody:
    'Hover the cursor over a window to capture it directly; once the region is set, click "Start recording" on the control bar. Press Esc or right-click to cancel.',
  hintRecordingTitle: "Recording in progress",
  hintRecordingBody:
    'The control bar can pause / resume; click "Finish" to stop and save the GIF. You can keep using other windows while recording — the overlay and the control bar are never captured.',
  hintAboutTitle: "About GIF recording",
  hintAboutBody:
    "When you start, the host minimizes this window and then pops up a full-screen selection overlay. The result is saved to the desktop by default, with a file name such as 2026-01-01-09-30-00.gif.",
  previewTitle: "Result preview",
  btnOpen: "Open",
  btnOpenFolder: "Show in folder",
  btnSaveAs: "Save as…",
  emptyTitle: "No recording yet",
  emptyHint:
    'Set the options on the left, click "Start recording" and then select a region.',
  canceledTitle: "This recording was canceled",
  imgAlt: "The recorded GIF",
  previewSkipped:
    "The result is large ({size}), so the automatic preview was skipped to avoid filling up memory.",
  btnLoadPreviewAnyway: "Load the preview anyway",
  btnLoadPreview: "Load preview",
  labelFileName: "File name",
  labelSize: "Size",
  labelFrames: "Frames",
  labelDuration: "Duration",
  labelDimensions: "Dimensions",
  labelLocation: "Location",
  durationMinutes: "{minutes} min {seconds} s",
  durationSeconds: "{seconds} s",
  bridgeUnavailable:
    "There is no host bridge in this environment, GIF recording is unavailable",
  recordFailed: "Recording failed: {msg}",
  canceledNoFile: "Recording canceled, no file was produced",
  recordDone: "Recording finished: {name} ({frames} frames · {size})",
  pickFolderTitle: "Choose the GIF save directory",
  loadFailed: "Failed to read the result: {msg}",
  saveAsTitle: "Save as GIF",
  savedAs: "Saved as {path}",
  filterGifDesc: "GIF image (*.gif)",
  filterGifPattern: "*.gif",
  filterAllDesc: "All files (*.*)",
  filterAllPattern: "*.*",
  errors: {
    sessionBusy: "A recording session is already in progress",
  },
};

export default { zh, en };

