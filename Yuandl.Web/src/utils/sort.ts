/**
 * 表格排序共用的比较器。
 * ----------------------------------------------------------------------------
 * 🔴 Element Plus 内置 `sortable` 对字符串走的是 `<` / `>`，也就是 **UTF-16 码元序**：
 * 中文会排成"按码位"的顺序（近乎随机），与用户预期的拼音序不符。
 * 实测依据：`element-plus/es/components/table/src/util.mjs` 的 `orderBy()` ——
 * 没有 `sortMethod` 时直接 `a.key[i] < b.key[i]` 比较。
 *
 * 因此凡是"按名称排序"的表格都统一走这里：
 *   - 列上用内置排序时 → `:sort-method="sortXxx"`（同属内置机制，箭头/互斥由 EP 管）
 *   - 自带排序状态时     → 在自己的 computed 里调 `compareZhName`
 */

/** 中文名称比较：按 `zh-CN` 语言环境（拼音）比较；空值按空串处理。 */
export function compareZhName(a: string | null | undefined, b: string | null | undefined): number {
  return (a || '').localeCompare(b || '', 'zh-CN')
}
