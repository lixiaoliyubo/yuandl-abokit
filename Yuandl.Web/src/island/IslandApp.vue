<!-- 工具：灵动岛内容页（宿主 DynamicIslandWindow 内嵌 WebView2 加载） -->
<!-- 路由：无（独立入口 island.html；场景数据由 C# 推 island.state，交互发 island.cmd） -->
<!-- 前后端链路：DynamicIslandWindow.PushState → bridge.onIslandState → 本组件；本组件 → bridge.sendIslandCmd → DynamicIslandWindow.OnWebMessageReceived -->
<!-- 🔴 定位：快捷操作工具（2026-11-15 用户定）—— 录制/取色等按钮直接在岛上执行动作，不跳主窗口页面 -->
<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { menuGroups } from '@/navigation/menu'
import { MOCK_STATE, isIslandHostAvailable, onIslandState, sendIslandCmd } from './bridge'
import type { IslandState, IslandToolEntry } from './types'

/** 空状态兜底（宿主首帧推送前的占位，避免模板判空分支爆炸）。 */
const BLANK_STATE: IslandState = {
  scene: 'music',
  expanded: false,
  anchor: 'top',
  theme: 'light',
  brightness: 100,
  tools: [],
  music: { active: false, playing: false, positionSeconds: 0, totalSeconds: 0, songName: '', author: '', lyricLine: '', hasLyric: false, coverImage: '' },
  pomodoro: null,
  record: { active: false, elapsedText: '00:00', detailText: '' },
  task: null,
  clipboard: null,
  color: null,
  status: { cpu: 0, memPercent: 0, memUsed: 0, net: '0 KB/s', netPercent: 0, optimize: null },
}

/** 当前状态快照（C# 每次变化推全量）。 */
const state = ref<IslandState>(isIslandHostAvailable() ? BLANK_STATE : MOCK_STATE)

/** 图标 path 库（24×24 网格，描边风格；与原型 docs/DYNAMIC_ISLAND_PROTOTYPE.html 同源）。 */
const ICONS: Record<string, string> = {
  music: 'M9,18 L9,5 L21,3 L21,16 M9,18 A3,3,0,1,0,3,18 A3,3,0,1,0,9,18 M21,16 A3,3,0,1,0,15,16 A3,3,0,1,0,21,16',
  clock: 'M18,12 A6,6,0,1,0,6,12 A6,6,0,1,0,18,12 M12,7 L12,12 L15.5,14',
  check: 'M20,6 L9,17 L4,12',
  pulse: 'M3,12 L7,12 L10,4 L14,20 L17,12 L21,12',
  record: 'M19,12 A7,7,0,1,0,5,12 A7,7,0,1,0,19,12',
  clip: 'M8,4 L16,4 A2,2,0,0,1,18,6 L18,19 A2,2,0,0,1,16,21 L8,21 A2,2,0,0,1,6,19 L6,6 A2,2,0,0,1,8,4 Z M9,4 L9,3 L15,3 L15,4',
  pipette: 'M12,3 L21,12 L18,15 L9,6 Z M10,8 L4,14 L4,19 L9,19 L15,13',
  camera: 'M20,4 L4,4 A2,2,0,0,0 2,6 L2,18 A2,2,0,0,0 4,20 L20,20 A2,2,0,0,0 22,18 L22,6 A2,2,0,0,0 20,4 Z M17,12 A5,5,0,1,0 7,12 A5,5,0,1,0 17,12 Z',
  sun: 'M15,12 A3,3,0,1,0,9,12 A3,3,0,1,0,15,12 M12,2 L12,5 M12,19 L12,22 M2,12 L5,12 M19,12 L22,12 M4.9,4.9 L7,7 M17,17 L19.1,19.1 M19.1,4.9 L17,7 M7,17 L4.9,19.1',
  gear: 'M15.2,12 A3.2,3.2,0,1,0,8.8,12 A3.2,3.2,0,1,0,15.2,12 M12,2 L12,5 M12,19 L12,22 M4.2,4.2 L6.3,6.3 M17.7,17.7 L19.8,19.8 M2,12 L5,12 M19,12 L22,12 M4.2,19.8 L6.3,17.7 M17.7,6.3 L19.8,4.2',
  search: 'M18,11 A7,7,0,1,0,4,11 A7,7,0,1,0,18,11 M20,20 L16,16',
  play: 'M8,5 L19,12 L8,19 Z',
  pause: 'M9,5 L9,19 M15,5 L15,19',
  prev: 'M19,5 L10,12 L19,19 Z',
  next: 'M5,5 L14,12 L5,19 Z',
  left: 'M14,6 L8,12 L14,18',
  right: 'M10,6 L16,12 L10,18',
  folder: 'M3,7 L3,19 A2,2,0,0,0,5,21 L19,21 A2,2,0,0,0,21,19 L21,11 A2,2,0,0,0,19,9 L12,9 L10,6 L5,6 A2,2,0,0,0,3,8',
}

/**
 * 十六进制码位 → Segoe MDL2 字形字符。
 *
 * 与 `stores/nav.ts` 的 `glyphFromHex` 同一规则（岛是独立入口，不引 pinia/i18n，
 * 所以就地实现这 8 行，避免为一个纯函数把整条 store 链拉进岛包）。
 *
 * @param icon 十六进制码位串（如 `E8D6`）或已解码的单字符字形
 * @returns 可直接渲染的字形；解析失败返回空串
 */
function glyphFromHex(icon: string): string {
  if (icon.length === 1) {
    return icon
  }
  const parsed = Number.parseInt(icon, 16)
  return Number.isFinite(parsed) ? String.fromCharCode(parsed) : ''
}

/** 主菜单 route → 图标码位（与侧边栏同源，保证「菜单里什么样，岛上就什么样」）。 */
const MENU_ICON_BY_ROUTE = new Map<string, string>()
for (const group of menuGroups) {
  for (const item of group.items) {
    MENU_ICON_BY_ROUTE.set(item.route, item.icon)
  }
}

/** 底部 tab 定义 —— 与主窗口菜单一一对应（`route` 指回菜单项，图标直接取菜单那份）。 */
interface IslandTab {
  /** 场景名（与 C# `IslandScene` 一致） */
  scene: string
  /** 主窗口菜单里对应的路由（岛内专属项为空） */
  route: string
  /** tab 文案（岛不走 i18n，中文常量） */
  label: string
  /** 主菜单取不到图标时的兜底码位（Segoe MDL2） */
  fallbackIcon: string
}

/**
 * 底部 tab 栏。
 *
 * 🔴 2026-11-15 用户定：这里是 **tab**（选中态常驻、可来回切），不是「点一下就走的快捷入口」。
 *    所以首项固定「音乐」，点它一定能回到播放器；其余项按主窗口 `menu.ts` 的路由与图标对齐，
 *    主菜单里改图标这里跟着变。`status`/`search` 是岛内专属（主菜单无对应页），
 *    图标给兜底码位并注明。
 */
const ISLAND_TABS: IslandTab[] = [
  { scene: 'music', route: '/mediaing/music', label: '音乐', fallbackIcon: 'E8D6' },
  { scene: 'pomodoro', route: '/utility/pomodoro', label: '番茄钟', fallbackIcon: 'E823' },
  { scene: 'record', route: '/mediaing/recorder', label: '录制', fallbackIcon: 'E714' },
  { scene: 'cut', route: '/mediaing/screencut', label: '截图', fallbackIcon: 'E722' },
  { scene: 'picker', route: '/debugging/color-picker', label: '取色', fallbackIcon: 'EF3C' },
  { scene: 'brightness', route: '/management/screen-adjust', label: '亮度', fallbackIcon: 'EA42' },
  { scene: 'clipboard', route: '/utility/clipboard', label: '剪贴板', fallbackIcon: 'E77F' },
  { scene: 'task', route: '/management/system-tool', label: '任务', fallbackIcon: 'E713' },
  // 主菜单没有「系统状态」页：岛内专属，E9D9 = System
  { scene: 'status', route: '', label: '状态', fallbackIcon: 'E9D9' },
  // 快速搜索是岛的能力：E721 = Search
  { scene: 'search', route: '', label: '搜索', fallbackIcon: 'E721' },
]

/**
 * 取 tab 要渲染的字形（优先用主菜单那份图标码位）。
 *
 * @param tab tab 定义
 * @returns Segoe MDL2 字形字符
 */
function tabGlyph(tab: IslandTab): string {
  const fromMenu = tab.route ? MENU_ICON_BY_ROUTE.get(tab.route) : undefined
  return glyphFromHex(fromMenu ?? tab.fallbackIcon)
}

/** 当前选中的 tab（场景解析结果；录制/番茄自动接管时也会跟着亮）。 */
const activeTab = computed<string>(() => state.value.scene)

/** 锚点四档的显示文案。 */
const ANCHOR_LABELS: Record<string, string> = {
  top: '上',
  bottom: '下',
  left: '左',
  right: '右',
}

/** 场景对应的展开卡尺寸（与 C# ComputeRect 严格一致；高度比原型多 8px 防底部导航被视口取整裁掉）。 */
const EXPANDED_SIZES: Record<string, { w: number; h: number }> = {
  search: { w: 524, h: 252 },
}
const EXPANDED_DEFAULT = { w: 470, h: 186 }
const COMPACT_SIZE = { w: 186, h: 38 }

// 左右吸附的竖排尺寸（与 C# VerticalCompact*/VerticalExpanded* 严格一致）
const VERTICAL_EXPANDED_SIZE = { w: 264, h: 470 }
const VERTICAL_COMPACT_SIZE = { w: 46, h: 186 }

/** 番茄钟进度环的周长（r=33，viewBox 76）。 */
const RING_CIRCUMFERENCE = 2 * Math.PI * 33

/** 是否左右吸附（竖排布局：收起竖胶囊、展开竖面板，与 C# ComputeRect 严格一致）。 */
const isVertical = computed(() => state.value.anchor === 'left' || state.value.anchor === 'right')

/** 是否暗色系主题（dark/custom；与主窗口 DARK_FAMILY 同口径）。 */
const isDarkTheme = computed(() => state.value.theme === 'dark' || state.value.theme === 'custom')

/** 卡片尺寸（收起恒定胶囊；展开按场景取宽高；左右吸附切竖排尺寸）。 */
const cardStyle = computed<{ width: string; height: string }>(() => {
  let size: { w: number; h: number }
  if (isVertical.value) {
    size = state.value.expanded ? VERTICAL_EXPANDED_SIZE : VERTICAL_COMPACT_SIZE
  } else {
    size = state.value.expanded
      ? (EXPANDED_SIZES[state.value.scene] ?? EXPANDED_DEFAULT)
      : COMPACT_SIZE
  }
  return { width: `${size.w}px`, height: `${size.h}px` }
})

/** 展开态页头标题。 */
const sceneTitle = computed(
  () =>
    ({
      music: '音乐播放',
      pomodoro: '番茄钟',
      task: '任务完成',
      record: '屏幕录制',
      clipboard: '剪贴板',
      picker: '取色器',
      brightness: '屏幕亮度',
      status: '系统状态',
      settings: '灵动岛设置',
      search: '快速搜索',
    })[state.value.scene] ?? '',
)

/** 展开态页头右侧元信息（空态显示"待机"而不是"进行中"）。 */
const sceneMeta = computed<string>(() => {
  const s = state.value
  switch (s.scene) {
    case 'music':
      return s.music.playing ? '正在播放' : '已暂停'
    case 'pomodoro':
      return s.pomodoro?.active ? (s.pomodoro.countText || '进行中') : '未开始'
    case 'task':
      return s.task ? '刚刚' : '无任务'
    case 'record':
      return s.record.active ? '进行中' : '待机'
    case 'picker':
      return s.color ? '已复制' : '未取色'
    case 'brightness':
      return '主显示器'
    case 'status':
      return state.value.status.optimize?.running ? '优化中' : state.value.status.optimize ? '已完成' : '实时'
    case 'search':
      return `${s.tools.length} 个工具`
    default:
      return ''
  }
})

/** 收起胶囊文案。 */
const compactText = computed<string>(() => {
  const s = state.value
  switch (s.scene) {
    case 'music':
      // 有带时间戳的歌词优先滚歌词；否则沿用「歌名 · 歌手」
      return s.music.hasLyric && s.music.lyricLine
        ? s.music.lyricLine
        : s.music.playing || s.music.active
          ? `${s.music.songName || '音乐播放器'} · ${s.music.author || ''}`.trim()
          : '音乐播放器'
    case 'pomodoro':
      return s.pomodoro?.active ? `${s.pomodoro.remainingText} · ${s.pomodoro.phaseLabel}` : '番茄钟'
    case 'record':
      return s.record.active ? `录制中 · ${s.record.elapsedText}` : '屏幕录制'
    case 'task':
      return s.task?.title ?? '任务完成'
    case 'clipboard':
      return s.clipboard ? `${s.clipboard.typeLabel} · ${s.clipboard.preview}` : '剪贴板'
    case 'picker':
      return s.color?.hex ?? '取色器'
    case 'brightness':
      return `亮度 ${Math.round(s.brightness)}%`
    case 'status':
      return `CPU ${Math.round(s.status.cpu)}% · 内存 ${Math.round(s.status.memPercent)}%`
    case 'settings':
      return '灵动岛设置'
    case 'search':
      return '搜索工具'
    default:
      return '灵动岛'
  }
})

/** 收起胶囊图标。 */
const compactIcon = computed(
  () =>
    ({
      music: 'music',
      pomodoro: 'clock',
      record: 'record',
      cut: 'camera',
      task: 'check',
      clipboard: 'clip',
      picker: 'pipette',
      brightness: 'sun',
      status: 'pulse',
      settings: 'gear',
      search: 'search',
    })[state.value.scene] ?? 'music',
)

/** 收起胶囊是否显示呼吸点（有"活着"的进度时呼吸）。 */
const compactPulse = computed<boolean>(() => {
  const s = state.value
  if (s.scene === 'music') return s.music.playing
  if (s.scene === 'pomodoro') return !!s.pomodoro?.active && s.pomodoro.running
  if (s.scene === 'record') return s.record.active
  if (s.scene === 'status') return true
  return false
})

/** 音乐面板主标题（未在播放时给引导文案）。 */
const musicTitle = computed(() => state.value.music.songName || '未在播放')

/**
 * 音乐面板歌词行：有带时间戳的歌词显示当前句；没有则回退歌手，再没有提示暂无歌词。
 */
const musicLyric = computed(() => {
  const m = state.value.music
  if (m.hasLyric && m.lyricLine) {
    return m.lyricLine
  }
  return m.author || '暂无歌词'
})

/** 收起胶囊是否滚动歌词（音乐场景 + 播放中 + 有带时间戳的歌词；悬停即展开，无需管 hover）。 */
const compactMarquee = computed(
  () => state.value.scene === 'music' && state.value.music.playing && state.value.music.hasLyric && !!state.value.music.lyricLine,
)

/** 一键优化状态（null = 待机，圆盘显示「一键优化」按钮）。 */
const optimize = computed(() => state.value.status.optimize)

/** 一键优化是否已结束（显示释放量，几秒后宿主清空回待机）。 */
const isOptimizeDone = computed(() => !!optimize.value && !optimize.value.running)

/** 一键优化进度 0~1（圆盘描边）。 */
const optimizeProgress = computed(() => Math.min(Math.max(optimize.value?.progress ?? 0, 0), 100) / 100)

/** 圆盘中心的辅助小字：执行中显阶段、结束显「已释放」；待机无小字（aria 兜底「一键加速」）。 */
const optimizeSubText = computed<string>(() => {
  const o = optimize.value
  if (!o) return '一键加速'
  if (o.running) return o.phase || '正在优化…'
  if (o.freedMb != null) return '已释放'
  return o.phase || '优化完成'
})

/** 已释放内存的展示文本（小于 1MB 显示「完成」，避免出现 0 MB 的挫败感）。 */
const freedText = computed<string>(() => {
  const mb = optimize.value?.freedMb
  if (mb == null || mb < 1) return '完成'
  return mb >= 1024 ? `${(mb / 1024).toFixed(1)} GB` : `${Math.round(mb)} MB`
})

/**
 * 点击圆盘启动一键优化。
 *
 * 🔴 执行中点击直接忽略：连击会有「命令在途但状态未到」的窗口期，真正的重入
 * 保护在宿主侧（Interlocked 闸），前端这里只是第一道。
 */
function onOptimizeClick(): void {
  if (optimize.value?.running) return
  sendIslandCmd('optimizeStart')
}

/** 按下起点（null = 未按下）；超过移动阈值才发 dragStart，普通点击不触发拖动。 */
let dragOrigin: { x: number; y: number; sent: boolean } | null = null

/** 移动阈值平方（4px 内视为点击抖动）。 */
const DRAG_THRESHOLD_SQ = 16

/** 拖在这些元素上不发起窗口拖动（按钮/输入/滑杆的按压有自己的语义）。 */
const DRAG_SKIP_SELECTOR = 'button, input, textarea, select, a, [role="slider"], [data-drag-skip]'

/** 卡片按下：记录起点并挂全局跟随（mouseup 一次性摘除）。 */
function onCardMouseDown(event: MouseEvent): void {
  if (event.button !== 0 || state.value.scene === 'search') return
  if (event.target instanceof Element && event.target.closest(DRAG_SKIP_SELECTOR)) return

  // 🔴 按下即阻止默认行为：否则 WebView2 会把随后的移动当成文本选择拖拽，
  //    拖动开始前先拖出一片蓝色选区（preventDefault 不影响 click 正常触发）
  event.preventDefault()

  dragOrigin = { x: event.clientX, y: event.clientY, sent: false }
  window.addEventListener('mousemove', onDragIntentMove)
  window.addEventListener('mouseup', onDragIntentUp, { once: true })
}

/** 移动超过阈值 → 发一次 dragStart（宿主接管拖动循环，此后前端只等松手清理）。 */
function onDragIntentMove(event: MouseEvent): void {
  if (!dragOrigin || dragOrigin.sent) return

  const dx = event.clientX - dragOrigin.x
  const dy = event.clientY - dragOrigin.y
  if (dx * dx + dy * dy > DRAG_THRESHOLD_SQ) {
    dragOrigin.sent = true
    document.body.classList.add('island-dragging')
    sendIslandCmd('dragStart')
  }
}

/** 松手/失焦：清理拖动意图。 */
function onDragIntentUp(): void {
  dragOrigin = null
  document.body.classList.remove('island-dragging')
  window.removeEventListener('mousemove', onDragIntentMove)
}


/** 音乐封面地址（本地缓存走宿主虚拟主机，远程地址直接用；无封面为空串 → 渐变占位）。 */
const musicCoverSrc = computed(() => {
  const raw = state.value.music.coverImage
  if (!raw) {
    return ''
  }
  if (/^https?:/i.test(raw)) {
    return raw
  }
  const fileName = raw.split(/[\\/]/).pop() ?? ''
  return fileName ? `https://covers.yuandl/${encodeURIComponent(fileName)}` : ''
})

/** 滚动一圈的秒数（按文案长度粗算，短句慢滚、长句快滚，且有下限避免闪滚）。 */
const marqueeDuration = computed(() => Math.max(8, Math.round(state.value.music.lyricLine.length * 0.45)))

/** 音乐进度 0~1。 */
const musicProgress = computed(() => {
  const total = Math.max(state.value.music.totalSeconds, 1)
  return Math.min(Math.max(state.value.music.positionSeconds / total, 0), 1)
})

/**
 * 秒数转 m:ss。
 *
 * @param seconds 秒
 * @returns 如 `3:07`
 */
function formatTime(seconds: number): string {
  const total = Math.max(0, Math.floor(seconds))
  return `${Math.floor(total / 60)}:${String(total % 60).padStart(2, '0')}`
}

/** 搜索关键词。 */
const keyword = ref('')

/** 搜索结果（本地过滤，最多 4 条）。 */
const searchResults = computed<IslandToolEntry[]>(() => {
  const kw = keyword.value.trim().toLowerCase()
  const pool = state.value.tools
  const matched = kw ? pool.filter((t) => t.name.toLowerCase().includes(kw)) : pool
  return matched.slice(0, 4)
})

/**
 * 打开一条搜索结果（转发宿主 → 主窗口路由跳转）。
 *
 * @param route 前端路由
 */
function openEntry(route: string): void {
  keyword.value = ''
  sendIslandCmd('openTool', route)
  sendIslandCmd('collapse')
}

/** 快捷操作：直接拉起屏幕取色（岛收起让位给取色放大镜浮窗）。 */
function startPickColor(): void {
  sendIslandCmd('pickColor')
  sendIslandCmd('collapse')
}

/** 快捷操作：用默认参数直接发起屏幕录制（岛收起让位给选区覆盖层）。 */
function startRecording(): void {
  sendIslandCmd('recordStart')
  sendIslandCmd('collapse')
}

/** 快捷操作：直接拉起屏幕截图选区覆盖层（岛收起让位）。 */
function startCut(): void {
  sendIslandCmd('startCut')
  sendIslandCmd('collapse')
}

/** 搜索框获得焦点：抢宿主焦点（打字用）+ 暂停悬停收起。 */
function onSearchFocus(): void {
  sendIslandCmd('activate')
  sendIslandCmd('hold', true)
}

/** 搜索框失焦：恢复悬停收起。 */
function onSearchBlur(): void {
  sendIslandCmd('hold', false)
}

/**
 * 搜索框按键：Esc 收起 / Enter 打开第一条。
 *
 * @param event 键盘事件
 */
function onSearchKeydown(event: KeyboardEvent): void {
  if (event.key === 'Escape') {
    keyword.value = ''
    sendIslandCmd('hold', false)
    sendIslandCmd('collapse')
    event.stopPropagation()
    return
  }

  if (event.key === 'Enter' && searchResults.value.length > 0) {
    openEntry(searchResults.value[0].route)
  }
}

/** 本地滑杆值（拖动期间以此为准，外部推送不回灌）。 */
const localBrightness = ref(state.value.brightness)

/** 拖动标志（true 时忽略 C# 推送的 brightness，防抖动回灌）。 */
let brightnessDragging = false

/** 亮度命令节流计时器 ID。 */
let brightnessThrottleId: number | null = null

/** 亮度命令节流间隔（ms）。 */
const BRIGHTNESS_THROTTLE = 100

watch(
  () => state.value.brightness,
  (value) => {
    if (!brightnessDragging) {
      localBrightness.value = value
    }
  },
)

/**
 * 滑杆拖动：本地即时显示 + 节流发命令（Gamma Ramp 应用有成本）。
 *
 * @param event input 事件
 */
function onBrightnessInput(event: Event): void {
  const value = Math.round(Number((event.target as HTMLInputElement).value))
  localBrightness.value = value
  if (brightnessThrottleId !== null) {
    return
  }

  brightnessThrottleId = window.setTimeout(() => {
    brightnessThrottleId = null
    sendIslandCmd('brightness', localBrightness.value)
  }, BRIGHTNESS_THROTTLE)
}

/** 拖动开始。 */
function onBrightnessPointerDown(): void {
  brightnessDragging = true
}

/**
 * 拖动结束：立即把最终值发出去（节流里可能还压着一条旧值）。
 */
function onBrightnessPointerUp(): void {
  brightnessDragging = false
  if (brightnessThrottleId !== null) {
    window.clearTimeout(brightnessThrottleId)
    brightnessThrottleId = null
  }
  sendIslandCmd('brightness', localBrightness.value)
}

/**
 * 左右步进按钮：±5% 并立即生效（给"左右滑动"一个明确可见的按钮入口）。
 *
 * @param delta 步进量（正负）
 */
function stepBrightness(delta: number): void {
  const value = Math.min(Math.max(localBrightness.value + delta, 0), 100)
  localBrightness.value = value
  sendIslandCmd('brightness', value)
}

/**
 * 点快捷导航切场景。
 *
 * @param scene 目标场景
 */
function selectScene(scene: string): void {
  keyword.value = ''
  sendIslandCmd('nav', scene)
}

/** 状态订阅退订函数。 */
let unsubscribe: (() => void) | null = null

/** 入场动画开关（true 时卡片播放 pop 动画；锚点切换/首次挂载时触发）。 */
const entering = ref(false)

/** 入场动画复位计时器 ID。 */
let enteringResetId: number | null = null

/**
 * 重放入场动画：先摘掉类再下一帧挂回，保证连续切换锚点也能从头播。
 */
function replayEnterAnimation(): void {
  entering.value = false
  if (enteringResetId !== null) {
    window.clearTimeout(enteringResetId)
  }

  requestAnimationFrame(() => {
    entering.value = true
    enteringResetId = window.setTimeout(() => {
      entering.value = false
      enteringResetId = null
    }, 340)
  })
}

watch(
  () => state.value.anchor,
  () => replayEnterAnimation(),
)

onMounted(() => {
  replayEnterAnimation()
  unsubscribe = onIslandState((next) => {
    state.value = next
    if (!brightnessDragging) {
      localBrightness.value = next.brightness
    }
  })
})

onBeforeUnmount(() => {
  unsubscribe?.()
  unsubscribe = null
  if (enteringResetId !== null) {
    window.clearTimeout(enteringResetId)
    enteringResetId = null
  }
})
</script>

<template>
  <div
    class="island-card"
    :class="[
      `is-${state.anchor}`,
      state.expanded ? 'is-expanded' : 'is-compact',
      { 'is-vertical': isVertical, 'is-dark': isDarkTheme, 'is-entering': entering },
    ]"
    :style="cardStyle"
    @mousedown="onCardMouseDown"
  >
    <div v-if="!state.expanded" class="compact">
      <svg class="compact-icon" viewBox="0 0 24 24" aria-hidden="true">
        <path :d="ICONS[compactIcon]" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" />
      </svg>
      <span v-if="compactMarquee" class="compact-text is-marquee">
        <span class="compact-marquee" :style="{ animationDuration: `${marqueeDuration}s` }">
          <span class="compact-marquee-chunk">{{ compactText }}</span>
          <span class="compact-marquee-chunk">{{ compactText }}</span>
        </span>
      </span>
      <span v-else class="compact-text">{{ compactText }}</span>
      <span v-if="compactPulse" class="compact-pulse" />
    </div>

    <div v-else class="panel">
      <header class="panel-head">
        <span class="head-dot" />
        <span class="head-title">{{ sceneTitle }}</span>
        <span class="head-meta">{{ sceneMeta }}</span>
      </header>

      <div class="scene-area">
        <Transition name="scene-swap">
          <section v-if="state.scene === 'music'" key="music" class="scene scene-music">
          <div class="music-cover" :class="{ 'is-empty': !musicCoverSrc }">
            <img v-if="musicCoverSrc" :src="musicCoverSrc" alt="" />
            <svg v-else viewBox="0 0 24 24" aria-hidden="true">
              <path :d="ICONS.music" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" />
            </svg>
          </div>
          <div class="music-main">
            <div class="music-title">{{ musicTitle }}</div>
            <div class="music-lyric">{{ musicLyric }}</div>
            <div class="music-track">
              <div class="music-fill" :style="{ width: `${musicProgress * 100}%` }" />
            </div>
            <div class="music-times">
              <span>{{ formatTime(state.music.positionSeconds) }}</span>
              <span>{{ formatTime(state.music.totalSeconds) }}</span>
            </div>
          </div>
          <div class="music-controls">
            <button class="ctrl-btn" type="button" aria-label="上一首" @click="sendIslandCmd('music', 'prev')">
              <svg viewBox="0 0 24 24"><path :d="ICONS.prev" fill="currentColor" /></svg>
            </button>
            <button class="ctrl-btn ctrl-main" type="button" :aria-label="state.music.playing ? '暂停' : '播放'" @click="sendIslandCmd('music', 'toggle')">
              <svg viewBox="0 0 24 24">
                <path v-if="state.music.playing" :d="ICONS.pause" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" />
                <path v-else :d="ICONS.play" fill="currentColor" />
              </svg>
            </button>
            <button class="ctrl-btn" type="button" aria-label="下一首" @click="sendIslandCmd('music', 'next')">
              <svg viewBox="0 0 24 24"><path :d="ICONS.next" fill="currentColor" /></svg>
            </button>
          </div>
        </section>

        <section v-else-if="state.scene === 'pomodoro'" key="pomodoro" class="scene scene-pomodoro" :class="{ 'is-idle': !state.pomodoro?.active }">
          <svg class="pomodoro-ring" viewBox="0 0 76 76" aria-hidden="true">
            <circle class="ring-track" cx="38" cy="38" r="33" />
            <circle
              class="ring-fill"
              cx="38"
              cy="38"
              r="33"
              :stroke-dasharray="`${(state.pomodoro?.progress ?? 0) * RING_CIRCUMFERENCE} ${RING_CIRCUMFERENCE}`"
            />
          </svg>
          <div class="pomodoro-main">
            <div class="pomodoro-label">
              <span class="label-dot" />
              <span>{{ state.pomodoro?.active ? state.pomodoro.phaseLabel : '未开始' }}</span>
            </div>
            <div class="pomodoro-time">{{ state.pomodoro?.active ? state.pomodoro.remainingText : '00:00' }}</div>
            <div class="pomodoro-sub">{{ state.pomodoro?.active ? state.pomodoro.nextLabel : '点击「开始专注」立即开启一轮' }}</div>
          </div>
          <div class="pomodoro-actions">
            <template v-if="state.pomodoro?.active">
              <button class="ghost-btn" type="button" @click="sendIslandCmd('pomodoro', 'pause')">
                {{ state.pomodoro.running ? '暂停' : '继续' }}
              </button>
              <button class="solid-btn" type="button" @click="sendIslandCmd('pomodoro', 'skip')">跳过</button>
            </template>
            <button v-else class="solid-btn" type="button" @click="sendIslandCmd('pomodoro', 'start')">开始专注</button>
          </div>
        </section>

        <section v-else-if="state.scene === 'task'" key="task" class="scene scene-task">
          <template v-if="state.task">
            <div class="task-icon">
              <svg viewBox="0 0 24 24" aria-hidden="true">
                <path :d="ICONS.check" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" />
              </svg>
            </div>
            <div class="task-main">
              <div class="task-title">{{ state.task.title }}</div>
              <div class="task-detail">{{ state.task.detail }}</div>
            </div>
            <button v-if="state.task.actionLabel" class="solid-btn" type="button" @click="sendIslandCmd('taskAction', state.task.actionKind)">
              {{ state.task.actionLabel }}
            </button>
          </template>
          <template v-else>
            <div class="task-icon is-dim">
              <svg viewBox="0 0 24 24" aria-hidden="true">
                <path :d="ICONS.check" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" />
              </svg>
            </div>
            <div class="task-main">
              <div class="task-title">暂无系统任务</div>
              <div class="task-detail">截图完成、文件保存等事件会在这里提示</div>
            </div>
          </template>
        </section>

        <section v-else-if="state.scene === 'record'" key="record" class="scene scene-record">
          <span class="record-dot" :class="{ 'is-live': state.record.active }" />
          <div class="record-main">
            <div class="record-title">{{ state.record.active ? `正在录制 · ${state.record.elapsedText}` : '未在录制' }}</div>
            <div class="record-detail">{{ state.record.active ? state.record.detailText || '—' : '点「开始录制」直接框选区域开录' }}</div>
          </div>
          <button v-if="state.record.active" class="solid-btn is-danger" type="button" @click="sendIslandCmd('recordStop')">停止</button>
          <button v-else class="solid-btn" type="button" @click="startRecording">开始录制</button>
        </section>

        <section v-else-if="state.scene === 'clipboard'" key="clipboard" class="scene scene-clipboard">
          <template v-if="state.clipboard">
            <div class="clip-head">
              <span class="clip-type">{{ state.clipboard.typeLabel }}</span>
              <span class="clip-meta">{{ state.clipboard.meta }}</span>
            </div>
            <div class="clip-preview">{{ state.clipboard.preview }}</div>
          </template>
          <template v-else>
            <div class="clip-head">
              <span class="clip-type">剪贴板</span>
            </div>
            <div class="clip-preview is-empty">暂无剪贴板记录</div>
          </template>
        </section>

        <section v-else-if="state.scene === 'picker'" key="picker" class="scene scene-picker">
          <template v-if="state.color">
            <div class="color-swatch" :style="{ background: state.color.hex }" />
            <div class="color-main">
              <div class="color-hex">{{ state.color.hex }}</div>
              <div class="color-rgb">{{ state.color.rgb }}</div>
            </div>
            <button class="solid-btn" type="button" @click="sendIslandCmd('copyColor', state.color.hex)">复制</button>
          </template>
          <template v-else>
            <div class="color-swatch is-empty" />
            <div class="color-main">
              <div class="color-hex is-dim">未取色</div>
              <div class="color-rgb">点「开始取色」吸取屏幕任意像素</div>
            </div>
            <button class="solid-btn" type="button" @click="startPickColor">开始取色</button>
          </template>
        </section>

        <section v-else-if="state.scene === 'cut'" key="cut" class="scene scene-cut">
          <svg class="cut-icon" viewBox="0 0 24 24" aria-hidden="true">
            <path
              :d="ICONS.camera"
              fill="none"
              stroke="currentColor"
              stroke-width="1.8"
              stroke-linecap="round"
              stroke-linejoin="round"
            />
          </svg>
          <div class="cut-main">
            <div class="cut-title">屏幕截图</div>
            <div class="cut-detail">点「开始截图」框选任意区域，完成后自动复制</div>
          </div>
          <button class="solid-btn" type="button" @click="startCut">开始截图</button>
        </section>

        <section v-else-if="state.scene === 'brightness'" key="brightness" class="scene scene-brightness">
          <div class="bright-head">
            <svg class="bright-icon" viewBox="0 0 24 24" aria-hidden="true">
              <path :d="ICONS.sun" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" />
            </svg>
            <span class="bright-label">屏幕亮度</span>
            <span class="bright-value">{{ localBrightness }}%</span>
          </div>
          <div class="bright-row">
            <button class="step-btn" type="button" aria-label="调暗 5%" @click="stepBrightness(-5)">
              <svg viewBox="0 0 24 24"><path :d="ICONS.left" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" /></svg>
            </button>
            <input
              class="bright-slider"
              type="range"
              min="0"
              max="100"
              :value="localBrightness"
              :style="{ '--bright-percent': `${localBrightness}%` }"
              aria-label="屏幕亮度滑杆"
              @input="onBrightnessInput"
              @pointerdown="onBrightnessPointerDown"
              @pointerup="onBrightnessPointerUp"
            />
            <button class="step-btn" type="button" aria-label="调亮 5%" @click="stepBrightness(5)">
              <svg viewBox="0 0 24 24"><path :d="ICONS.right" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" /></svg>
            </button>
          </div>
          <div class="bright-hint">拖动滑杆或点左右按钮调节（左右按钮步进 5%）</div>
        </section>

        <section v-else-if="state.scene === 'status'" key="status" class="scene scene-status">
          <div class="status-list">
            <div v-for="row in [
              { label: 'CPU', percent: state.status.cpu, text: `${state.status.cpu}%`, tone: 'cpu' },
              { label: '内存', percent: state.status.memPercent, text: `${state.status.memUsed} GB`, tone: 'mem' },
              { label: '网络', percent: state.status.netPercent, text: state.status.net, tone: 'net' },
            ]" :key="row.tone" class="status-row">
              <span class="status-label">{{ row.label }}</span>
              <div class="status-track">
                <div class="status-fill" :class="`fill-${row.tone}`" :style="{ width: `${Math.min(row.percent, 100)}%` }" />
              </div>
              <span class="status-value">{{ row.text }}</span>
            </div>
          </div>
          <button
            class="optimize-dial"
            :class="{ 'is-running': !!state.status.optimize?.running, 'is-done': isOptimizeDone }"
            type="button"
            :aria-label="optimizeSubText"
            @click="onOptimizeClick"
          >
            <span class="optimize-ring-wrap">
              <span class="optimize-pond" aria-hidden="true">
                <span class="pond-waves">
                  <svg class="pond-wave wave-a" viewBox="0 0 120 34" preserveAspectRatio="none">
                    <path d="M0 14 Q7.5 7 15 14 T30 14 T45 14 T60 14 T75 14 T90 14 T105 14 T120 14 V34 H0 Z" />
                  </svg>
                  <svg class="pond-wave wave-b" viewBox="0 0 120 34" preserveAspectRatio="none">
                    <path d="M0 16 Q7.5 9 15 16 T30 16 T45 16 T60 16 T75 16 T90 16 T105 16 T120 16 V34 H0 Z" />
                  </svg>
                </span>
              </span>
              <svg class="optimize-ring" viewBox="0 0 76 76" aria-hidden="true">
                <circle class="ring-track" cx="38" cy="38" r="33" />
                <circle
                  class="ring-fill optimize-fill"
                  cx="38"
                  cy="38"
                  r="33"
                  :stroke-dasharray="`${optimizeProgress * RING_CIRCUMFERENCE} ${RING_CIRCUMFERENCE}`"
                />
                <circle v-if="state.status.optimize?.running" class="optimize-sweep" cx="38" cy="38" r="27" />
              </svg>
              <span
                class="optimize-center"
                :class="{ 'has-sub': state.status.optimize?.running || isOptimizeDone }"
              >
                <b v-if="state.status.optimize?.running">{{ Math.round(state.status.optimize.progress) }}<i>%</i></b>
                <b v-else-if="isOptimizeDone">{{ freedText }}</b>
                <b v-else class="optimize-cta">一键加速</b>
                <span v-if="state.status.optimize?.running || isOptimizeDone" class="optimize-sub">{{ optimizeSubText }}</span>
              </span>
            </span>
          </button>
        </section>

        <section v-else-if="state.scene === 'settings'" key="settings" class="scene scene-settings">
          <div class="setting-row">
            <span class="setting-label">灵动岛已开启</span>
            <span class="setting-ok">设置生效后自动保存</span>
          </div>
          <div class="setting-row">
            <span class="setting-label">吸附位置</span>
            <span class="anchor-group">
              <button
                v-for="a in ['top', 'bottom', 'left', 'right']"
                :key="a"
                class="anchor-btn"
                :class="{ 'is-on': state.anchor === a }"
                type="button"
                @click="sendIslandCmd('anchor', a)"
              >
                {{ ANCHOR_LABELS[a] }}
              </button>
            </span>
          </div>
        </section>

        <section v-else-if="state.scene === 'search'" key="search" class="scene scene-search">
          <div class="search-box">
            <svg class="search-icon" viewBox="0 0 24 24" aria-hidden="true">
              <path :d="ICONS.search" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" />
            </svg>
            <input
              v-model="keyword"
              class="search-input"
              type="text"
              placeholder="搜索工具…"
              @focus="onSearchFocus"
              @blur="onSearchBlur"
              @keydown="onSearchKeydown"
            />
            <span class="search-esc">Esc</span>
          </div>
          <div class="search-results">
            <button
              v-for="entry in searchResults"
              :key="entry.route"
              class="search-item"
              type="button"
              @click="openEntry(entry.route)"
            >
              <svg class="item-icon" viewBox="0 0 24 24" aria-hidden="true">
                <path :d="ICONS.pulse" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" />
              </svg>
              <span class="item-name">{{ entry.name }}</span>
              <span class="item-group">{{ entry.group }}</span>
            </button>
            <div v-if="searchResults.length === 0" class="search-empty">没有匹配的工具</div>
          </div>
        </section>
        </Transition>
      </div>

      <nav class="dock" role="tablist" aria-label="工具">
        <button
          v-for="tab in ISLAND_TABS"
          :key="tab.scene"
          class="dock-btn"
          :class="{ 'is-on': activeTab === tab.scene }"
          role="tab"
          :aria-selected="activeTab === tab.scene"
          :title="tab.label"
          :aria-label="tab.label"
          type="button"
          @click="selectScene(tab.scene)"
        >
          <span class="dock-glyph" aria-hidden="true">{{ tabGlyph(tab) }}</span>
        </button>
      </nav>
    </div>
  </div>
</template>

<style lang="scss">
/* 样式见 island.scss（配色经 --island-* 变量跟随主窗口主题，样式集中在独立文件便于门禁豁免） */
</style>
