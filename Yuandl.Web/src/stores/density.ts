
/**
 * 表格密度（三档：紧凑 / 正常 / 宽松，默认正常 —— 用户 2026-11-05 定案）。
 *
 * ## 只管「行高」这一件事
 * 表格行高 = 行内边距 + 行内文字行高。文字行高已经随**全局字号档位**
 * （`stores/font.ts` 的 `--el-font-size-base`）自动缩放；本 store 只负责
 * 另一个正交维度 —— 行内边距，二者相乘得到「表格跟随字号变行高 +
 * 密度三档微调」的最终观感。
 *
 * ## 实现方式：给 `<html>` 挂 `data-yd-density`，CSS 按 em 重算内边距
 * 数值用 **em** 而不是 px：`em` 相对单元格自身字号（`.el-table` 的
 * `font-size: var(--el-font-size-base)` 已随字号档位缩放），所以密度档
 * 不用管字号档 —— 3 档密度 × 3 档字号 = 9 种行高组合全部自动正确。
 * 基准（14px 下）：紧凑 ≈4px、正常 ≈8px（与 EP 默认一致）、宽松 ≈12px。
 *
 * ## 与 `index.html` 内联脚本的约定
 * - localStorage 键名 `yd-table-density`；
 * - 合法值 `compact | normal | loose`；
 * - `<html>` 上的 `data-yd-density` = 档位名。
 * 🔴 改任何一处必须同步改另一处 —— 内联脚本要在首帧样式解析前设好，防行高跳变。
 *
 * ## 与字号 / 主题 store 的关系
 * 刻意**独立成 store**（同 `stores/font.ts` 的正交性理由）：三个维度各自
 * 只写自己的 `<html>` 属性，互不干扰。
 */

/** 表格密度档位 */
export type TableDensity = 'compact' | 'normal' | 'loose'

/** 档位元数据（顺序即 UI 呈现顺序）；`label` 是中文常量，显示名走各页面词条映射 */
export const TABLE_DENSITIES: ReadonlyArray<{ value: TableDensity; label: string }> = [
  { value: 'compact', label: '紧凑' },
  { value: 'normal', label: '正常' },
  { value: 'loose', label: '宽松' },
]

const STORAGE_KEY = 'yd-table-density'
const DEFAULT_DENSITY: TableDensity = 'normal'
const VALID_DENSITIES: readonly TableDensity[] = TABLE_DENSITIES.map((d) => d.value)

/** 读取持久化档位（localStorage 不可用或存了脏值时回落默认「正常」） */
export function readStoredDensity(): TableDensity {
  try {
    const raw = localStorage.getItem(STORAGE_KEY)
    if (raw && (VALID_DENSITIES as readonly string[]).includes(raw)) {
      return raw as TableDensity
    }
  } catch {
    /* localStorage 不可用 → 默认 */
  }
  return DEFAULT_DENSITY
}

/** 写入持久化档位（失败静默，本会话仍生效） */
export function writeStoredDensity(value: TableDensity): void {
  try {
    localStorage.setItem(STORAGE_KEY, value)
  } catch {
    /* 忽略 */
  }
}

/** 把档位落到 `<html>`（CSS 侧按 `[data-yd-density="…"]` 选择器重算内边距） */
export function applyDensityToDom(density: TableDensity): void {
  document.documentElement.dataset.ydDensity = density
}

export const useDensityStore = defineStore('density', () => {
  const density = ref<TableDensity>(readStoredDensity())

  /** 设置档位：先落 DOM（视觉立即生效）→ 再持久化 */
  function setDensity(next: TableDensity): void {
    if (!(VALID_DENSITIES as readonly string[]).includes(next)) return
    density.value = next
    applyDensityToDom(next)
    writeStoredDensity(next)
  }

  /**
   * 与 DOM 对齐（`index.html` 内联脚本没跑成时兜底，保证 store 与 DOM 一致）。
   */
  function syncToDom(): void {
    applyDensityToDom(density.value)
  }

  // 任何来源改动都同步到 DOM，避免漏调 setDensity 时失步
  watch(density, (v) => applyDensityToDom(v))

  return { density, setDensity, syncToDom }
})
