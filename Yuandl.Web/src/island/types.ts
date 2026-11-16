// 【模块】Yuandl.Web/src/island/types.ts
// 【性质】灵动岛前端页面的状态契约（与 C# DynamicIslandWindow.PushState 的 JSON 一一对应）

/**
 * 灵动岛全量状态（C# 侧每次变化推送一份）。
 *
 * 🔴 字段名走 camelCase（C# 侧 JsonSerializerDefaults.Web），与 C# 模型
 * `IslandMusicInfo` 等的 PascalCase 属性一一对应。
 */
export interface IslandState {
  /** 当前场景名（music/pomodoro/task/record/clipboard/picker/brightness/status/settings/search）。 */
  scene: string
  /** 是否展开（false = 收起胶囊）。 */
  expanded: boolean
  /** 吸附位置（top/bottom/left/right）。 */
  anchor: string
  /** 主窗口当前主题名（light/dark/custom/jinqiu 等；dark/custom 为暗色系）。 */
  theme: string
  /** 屏幕亮度 0~100（整数）。 */
  brightness: number
  /** 快速搜索的工具索引（主前端经宿主推送，最多 200+ 条）。 */
  tools: IslandToolEntry[]
  /** 音乐播放快照。 */
  music: IslandMusic
  /** 番茄钟状态（未推送过 = null）。 */
  pomodoro: IslandPomodoro | null
  /** 屏幕录制状态。 */
  record: IslandRecord
  /** 瞬态任务（截图完成等，数秒后回落）。 */
  task: IslandTask | null
  /** 剪贴板最近一条。 */
  clipboard: IslandClipboard | null
  /** 取色器结果。 */
  color: { hex: string; rgb: string } | null
  /** 系统状态三格。 */
  status: IslandStatus
}

/** 快速搜索的一条工具条目。 */
export interface IslandToolEntry {
  /** 工具名（已翻译）。 */
  name: string
  /** 分组名（已翻译）。 */
  group: string
  /** 前端路由。 */
  route: string
}

/** 音乐播放快照。 */
export interface IslandMusic {
  /** 音乐模块是否已有歌曲。 */
  active: boolean
  /** 是否正在播放。 */
  playing: boolean
  /** 当前进度（秒）。 */
  positionSeconds: number
  /** 总时长（秒）。 */
  totalSeconds: number
  /** 歌名。 */
  songName: string
  /** 歌手。 */
  author: string
  /** 当前歌词行（带时间戳歌词才有值；无歌词为空串、前奏为 …）。 */
  lyricLine: string
  /** 当前歌曲是否有可用（带时间戳的）歌词。 */
  hasLyric: boolean
  /**
   * 封面：本地缓存绝对路径（宿主映射在 `https://covers.yuandl/` 下），未缓存时是远程地址；无封面为空串。
   */
  coverImage: string
}

/** 番茄钟状态。 */
export interface IslandPomodoro {
  /** 是否有正在进行的番茄。 */
  active: boolean
  /** 是否计时中（false = 暂停）。 */
  running: boolean
  /** 阶段文案（已翻译）。 */
  phaseLabel: string
  /** 剩余时间 mm:ss。 */
  remainingText: string
  /** 进度 0~1。 */
  progress: number
  /** 第几个番茄的文案（已翻译）。 */
  countText: string
  /** 阶段结束后的提示（已翻译）。 */
  nextLabel: string
}

/** 屏幕录制状态。 */
export interface IslandRecord {
  /** 是否正在录制。 */
  active: boolean
  /** 已录时长 mm:ss。 */
  elapsedText: string
  /** 明细行（分辨率 · 帧率 · 容器）。 */
  detailText: string
}

/** 一条瞬态任务。 */
export interface IslandTask {
  /** 主标题。 */
  title: string
  /** 明细行。 */
  detail: string
  /** 动作按钮文案（空串 = 无按钮）。 */
  actionLabel: string
  /** 动作标识。 */
  actionKind: string
}

/** 剪贴板最近一条。 */
export interface IslandClipboard {
  /** 类型标签（文本/链接/图片…）。 */
  typeLabel: string
  /** 文本预览。 */
  preview: string
  /** 右上角元信息。 */
  meta: string
}

/** 系统状态三格 + 一键优化。 */
export interface IslandStatus {
  /** CPU 占用 0~100。 */
  cpu: number
  /** 内存占用 0~100。 */
  memPercent: number
  /** 已用内存 GB。 */
  memUsed: number
  /** 网络速率文本。 */
  net: string
  /** 网络负载 0~100。 */
  netPercent: number
  /** 一键优化状态（null = 待机态，圆盘显示「一键优化」按钮）。 */
  optimize: IslandOptimize | null
}

/** 一键优化（内存清理）的进行时状态。 */
export interface IslandOptimize {
  /** 是否正在执行（false = 已结束，看 freedMb）。 */
  running: boolean
  /** 进度 0~100（圆盘描边）。 */
  progress: number
  /** 阶段文案（宿主侧中文常量）。 */
  phase: string
  /** 释放出的物理内存（MB）；结束时才有值。 */
  freedMb: number | null
}
