import { defineStore } from 'pinia'
import { computed, ref, watch } from 'vue'

/**
 * 全局字号缩放。
 * ----------------------------------------------------------------------------
 * ## 为什么是「缩放比例」而不是「写死 px」
 * 设计令牌层（`styles/_themes.scss` 的 `--yd-font-*`）是**唯一**的字号来源，
 * 页面里所有文字最后都落在 `--yd-font-base` / `--yd-font-sm` 这些变量上。
 * 若把用户选择写成「基础字号 = 16px」，就得让每个令牌自己去算另一套值
 * （sm 该是 15 还是 14.9？）—— 层级关系会在档位间漂移，字号比例失真。
 *
 * 因此这里只做一件事：给 `<html>` 挂 `data-yd-font="md"` 之类的**档位名**，
 * 由 CSS 侧按档位整体重算一套令牌（`--yd-font-*` 与 `--el-font-size-*` 同时覆盖）。
 * 比例关系由令牌表本身保证，档位怎么切都不会破坏层级。
 *
 * ## 与 `index.html` 内联脚本的约定
 * - localStorage 键名 `yd-font-scale`；
 * - 合法值 `xs | sm | md | lg | xl`；
 * - `<html>` 上的 `data-yd-font` = 档位名。
 * 🔴 改任何一处必须同步改另一处 —— 内联脚本要在首帧样式解析前设好，防字号跳变（FOUC）。
 *
 * ## 与主题 store 的关系
 * 刻意**独立成 store**：字号与明暗是两个正交关注点，混在一起会让
 * `theme.cycle()` 之类的高频操作顺带写字号。两者都只写 `<html>` 属性，互不干扰。
 */

/** 字号档位（小 → 大）；14–18px，用户指定范围 */
export type FontScale = 'md' | 'lg' | 'xl' | 'xxl' | 'xxxl'

/** 档位元数据（顺序即 UI 呈现顺序） */
export const FONT_SCALES: ReadonlyArray<{ value: FontScale; label: string; base: number; hint: string }> = [
  { value: 'md', label: '标准', base: 14, hint: '默认，与设计稿一致' },
  { value: 'lg', label: '较大', base: 15, hint: '长时间阅读更舒适' },
  { value: 'xl', label: '大', base: 16, hint: '高分屏推荐' },
  { value: 'xxl', label: '特大', base: 17, hint: '视力较弱时使用' },
  { value: 'xxxl', label: '最大', base: 18, hint: '外接大屏 / 演示场景' },
]

const STORAGE_KEY = 'yd-font-scale'
const DEFAULT_SCALE: FontScale = 'md'
const VALID_SCALES: readonly FontScale[] = FONT_SCALES.map((s) => s.value)

/** 读取持久化档位（localStorage 不可用或存了旧版 xs/sm 档时回落默认） */
export function readStoredFontScale(): FontScale {
  try {
    const raw = localStorage.getItem(STORAGE_KEY)
    if (raw && (VALID_SCALES as readonly string[]).includes(raw)) {
      return raw as FontScale
    }
  } catch {
    /* localStorage 不可用 → 默认 */
  }
  return DEFAULT_SCALE
}

/** 写入持久化档位（失败静默，本会话仍生效） */
export function writeStoredFontScale(value: FontScale): void {
  try {
    localStorage.setItem(STORAGE_KEY, value)
  } catch {
    /* 忽略 */
  }
}

/** 把档位落到 `<html>`（CSS 侧按 `[data-yd-font="…"]` 选择器重算令牌） */
export function applyFontScaleToDom(scale: FontScale): void {
  document.documentElement.dataset.ydFont = scale
}

export const useFontStore = defineStore('font', () => {
  const scale = ref<FontScale>(readStoredFontScale())

  const current = computed(() => FONT_SCALES.find((s) => s.value === scale.value) ?? FONT_SCALES[2])

  /** 设置档位：先落 DOM（视觉立即生效）→ 再持久化 */
  function setScale(next: FontScale): void {
    if (!(VALID_SCALES as readonly string[]).includes(next)) return
    scale.value = next
    applyFontScaleToDom(next)
    writeStoredFontScale(next)
  }

  /** 循环到下一档（供快捷键 / 单按钮切换） */
  function cycle(): void {
    const idx = FONT_SCALES.findIndex((s) => s.value === scale.value)
    setScale(FONT_SCALES[(idx + 1) % FONT_SCALES.length].value)
  }

  /**
   * 与 DOM 对齐。
   *
   * 用途：`index.html` 内联脚本已设过属性，但 store 是新建的；
   * 若内联脚本因 localStorage 异常没跑成，这里补一次，保证 store 与 DOM 一致。
   */
  function syncToDom(): void {
    applyFontScaleToDom(scale.value)
  }

  // 任何来源（设置页 / 快捷键）改动都同步到 DOM，避免漏调 setScale 时失步
  watch(scale, (v) => applyFontScaleToDom(v))

  return { scale, current, setScale, cycle, syncToDom }
})
