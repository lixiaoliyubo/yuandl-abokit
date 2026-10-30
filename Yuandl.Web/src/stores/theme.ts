import { defineStore } from 'pinia'
import { computed, ref } from 'vue'
import { postToHost } from '@/api/bridge'
import { HostMessageNames } from '@/api/messages'

/**
 * 主题状态。
 * ----------------------------------------------------------------------------
 * 与 `stores/app.ts`（宿主连接状态）**刻意分开**：主题是独立关注点，
 * 与宿主连接无关。新 store 零波及现有消费者（`App.vue` 仍只依赖 `app.ts`）。
 *
 * 🔴 本模块与 `index.html` 的内联脚本共享同一套约定：
 *   - localStorage 键名 `yd-theme`；
 *   - 合法值 `light | dark | custom | jinqiu | auto`；
 *   - `<html>` 上的 `data-yd-theme` = 具体主题，`dark` 类 = 是否为暗色系。
 *   改任何一处必须同步改另一处（内联脚本无法 import 本模块 —— 它要在打包产物之前执行）。
 *   🔴 新主题的完整接入点清单见 `styles/_themes.scss` 文件头注释。
 */

/**
 * 主题名。
 * - `light` / `dark` / `custom` / `jinqiu`：用户显式选择
 * - `auto`：跟随系统 `prefers-color-scheme`（默认不启用，仅作可选项）
 */
export type ThemeName = 'light' | 'dark' | 'custom' | 'jinqiu' | 'auto'

/** 解析 `auto` 后真正生效的主题（`auto` 不会出现在 `<html>` 属性上） */
export type ResolvedTheme = 'light' | 'dark' | 'custom' | 'jinqiu'

/**
 * 暗色系家族：登记在这里的主题会在 `<html>` 上挂 `dark` 类（复用 EP 暗色分支）。
 *
 * 🔴 `jinqiu`（激战金秋·龙狮城）**刻意不在**这张表里 —— 它是浅色系主题，
 *    挂了 `dark` 类会让 EP 的浮层/遮罩走暗色分支，与浅蓝底撞成"白边裂开"。
 */
export const DARK_FAMILY: readonly ResolvedTheme[] = ['dark', 'custom']

const STORAGE_KEY = 'yd-theme'
/**
 * 默认主题：浅色。
 *
 * 🔴 不跟随系统明暗（`auto` 仅作为可选项保留，默认不启用）——
 *    产品基线与参考稿都是浅色 Mica，首屏直接给浅色才不会出现
 *    「系统是深色 → 首帧整片深灰」的错位观感。
 * 🔴 与 `index.html` 内联脚本、宿主 `ShellThemePreference.DefaultTheme` 三处同步。
 */
const DEFAULT_THEME: ThemeName = 'light'
const VALID_THEMES: readonly ThemeName[] = ['light', 'dark', 'custom', 'jinqiu', 'auto']

/**
 * 读取持久化主题。
 *
 * 🔴 WebView2 沙箱 / 隐私模式下 `localStorage` 可能直接抛 `SecurityError`，
 *    必须 try/catch 兜底为默认值 —— 与 `index.html` 内联脚本同一策略。
 */
export function readStoredTheme(): ThemeName {
  try {
    const raw = localStorage.getItem(STORAGE_KEY)
    if (raw && (VALID_THEMES as readonly string[]).includes(raw)) {
      return raw as ThemeName
    }
  } catch {
    /* localStorage 不可用 → 走默认 */
  }
  return DEFAULT_THEME
}

/** 写入持久化主题（失败静默 —— 主题仍在本会话生效，只是不留存） */
export function writeStoredTheme(value: ThemeName): void {
  try {
    localStorage.setItem(STORAGE_KEY, value)
  } catch {
    /* 忽略：无持久化能力时降级为「本会话有效」 */
  }
}

/** 系统是否偏好暗色（仅 `auto` 时消费） */
function systemPrefersDark(): boolean {
  return window.matchMedia?.('(prefers-color-scheme: dark)').matches ?? true
}

/** `auto` → 具体主题 */
export function resolveTheme(theme: ThemeName): ResolvedTheme {
  if (theme === 'auto') {
    return systemPrefersDark() ? 'dark' : 'light'
  }
  return theme
}

/**
 * 把主题落到 `<html>`。
 *
 * 🔴 双轨制：
 *   - `dark` 类 = 「是否为暗色系」—— Element Plus 的暗色**不只有变量**，
 *     还有 `html.dark .el-*` 的**选择器分支**（dialog 遮罩 / loading 底 / popper border）。
 *     Dark 与 Custom 都是暗色系，必须让 EP 的暗色分支生效，否则这些浮层会走浅色分支，
 *     在深色卡片面上表现为「白边 / 浅底」撕裂。
 *   - `data-yd-theme` = 「具体是哪个主题」—— 我们自己的语义层靠它。
 */
export function applyThemeToDom(resolved: ResolvedTheme): void {
  const root = document.documentElement
  root.dataset.ydTheme = resolved
  root.classList.toggle('dark', DARK_FAMILY.includes(resolved))
  suppressTransitionsDuringSwitch(root)
}

/**
 * 主题切换瞬间全局禁用 CSS transition，一帧后恢复。
 *
 * 🔴 背景（2026-10-30 用户截图的像素级分析）：EP 给 `td.el-table__cell` 等组件
 *    挂了 `transition: background-color .25s`，切主题时大量属性同时在过渡；
 *    WebView2 合成器偶发不失效图层，个别区域冻结在过渡起点 —— 音乐页出现
 *    一整行停留在浅色选中底（旧值 #eaf0fd@95%），而 computed style 已是深色值。
 *    切换瞬间挂 `yd-theme-switching`（全局 `transition: none !important`，
 *    样式见 `_base.scss`），让变量翻转原子化；双 rAF 后摘除，
 *    避免与挂载同帧合并导致禁用失效。
 */
function suppressTransitionsDuringSwitch(root: HTMLElement): void {
  root.classList.add('yd-theme-switching')
  // 强制一次同步样式计算，确保禁用类在本帧先生效
  void root.offsetWidth
  requestAnimationFrame(() => {
    requestAnimationFrame(() => {
      root.classList.remove('yd-theme-switching')
    })
  })
}

export const useThemeStore = defineStore('theme', () => {
  /** 用户选择（可能是 `auto`） */
  const theme = ref<ThemeName>(readStoredTheme())

  /** 实际生效主题（已解析 `auto`） */
  const resolved = computed<ResolvedTheme>(() => resolveTheme(theme.value))

  /** 是否处于暗色系（供 UI 图标判断用） */
  const isDark = computed(() => DARK_FAMILY.includes(resolved.value))

  /**
   * 设置主题：更新状态 → 落 DOM → 持久化 → 上报宿主。
   *
   * 顺序很重要：先落 DOM（视觉立即生效），再持久化（失败不影响视觉），
   * 最后上报（宿主不在线也不能拖慢切换）。
   *
   * ⚠️ **不上报的后果**：原生区域（标题栏 / 窗口按钮 / 骨架屏 / 错误兜底页）的画笔
   * 在宿主的 `App.xaml` 里，前端改 `data-yd-theme` 影响不到它们 —— 切到浅色后
   * 左边菜单栏与顶部标题栏会仍是深色，形成可见的色差缝。
   * 故 `theme.changed` 是保证「宿主 ↔ 前端视觉一致」的必要一环。
   */
  function setTheme(next: ThemeName): void {
    theme.value = next
    const resolved = resolveTheme(next)
    applyThemeToDom(resolved)
    writeStoredTheme(next)
    reportThemeToHost(resolved)
  }

  /**
   * 把**解析后**的主题名上报宿主。
   *
   * 上报的是 `resolved`（`auto` 已被解析成 `light` / `dark`），
   * 因为宿主侧只认得三套具体配色；让前端消化掉 `auto` 可以避免宿主也要读系统偏好。
   */
  function reportThemeToHost(resolved: ResolvedTheme): void {
    postToHost(HostMessageNames.ThemeChanged, { theme: resolved })
  }

  /**
   * 把当前主题补报一次宿主。
   *
   * 用途：宿主在我们上报之前就绪（或 WebView2 重建导致消息丢失）时，
   * 由 `App.vue` 在挂载后调用一次对齐 —— 与既有 `reportRoute(route.path)` 同一套路。
   */
  function syncToHost(): void {
    reportThemeToHost(resolveTheme(theme.value))
  }

  /**
   * 主题循环（供单按钮快捷切换用）。
   *
   * 🔴 顺序 = 浅 → 深 → 青灰 → 金秋：前两个是"明暗"主序，后两个是"配色变体"，
   *    按此序按压手感是"先翻明暗、再换色调"。
   */
  function cycle(): void {
    const order: ThemeName[] = ['light', 'dark', 'custom', 'jinqiu']
    const idx = order.indexOf(theme.value)
    setTheme(order[(idx + 1) % order.length] ?? DEFAULT_THEME)
  }

  return { theme, resolved, isDark, setTheme, cycle, syncToHost }
})
