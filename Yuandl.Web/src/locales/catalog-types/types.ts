/**
 * 页面词条的**类型基建**。
 *
 * 🔴 为什么单独一个文件：`index.ts` 用 `import.meta.glob` 自动发现词条文件，
 *    而词条文件又要引用这里的类型 —— 若类型定义在 `index.ts` 里就形成
 *    `index.ts ⇄ 词条文件` 的循环引用。拆出来彻底断环。
 *
 * 🔴 `PageMessages<T>` 的作用：把 `zh` 的**结构**（有哪些键、哪些层嵌套）
 *    作为契约传给 `en`，但把叶子类型从**中文字面量**放宽成 `string`。
 *
 *    - 少写一个键   → 编译报错（`en` 必须覆盖 `zh` 全部键）
 *    - 多写一个键   → 编译报错（多余的键不在 `zh` 里）
 *    - 值写成非字符串 → 编译报错
 *    - 值内容不同   → ✅ 允许（这正是中英文必须不同的部分）
 *
 *    之前踩过的坑：用 `const en: typeof zh` 时，若 `zh` 带 `as const`，
 *    叶子就固化成中文字面量（`"找不到该页面"`），`en` 只能逐字相同 → 必然报错。
 */

/**
 * 由中文词条推导出的「英文词条」类型。
 *
 * 递归处理嵌套：值为字符串 → 放宽为 `string`；值为对象 → 递归映射其键。
 */
export type PageMessages<T> = {
  [K in keyof T]: T[K] extends string ? string : PageMessages<T[K]>
}

/**
 * 单个页面的词条对：`zh` 为基准，`en` 必须与其同构。
 */
export interface PageCatalog {
  readonly zh: Readonly<Record<string, unknown>>
  readonly en: Readonly<Record<string, unknown>>
}
