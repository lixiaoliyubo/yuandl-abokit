/**
 * 取色工具的**历史色板与导出**逻辑 —— 转录自 `ColorPickerPageViewModel.cs`
 * ----------------------------------------------------------------------------
 * 覆盖：
 *   - 初始化灌入的两条示例色（`A|R|G|B` 顺序，**不是** RGBA）
 *   - 当前色变更 → 去重后提到最前（`OnSelectedColorChanged`）
 *   - 删除所选颜色 → 就近重选（先右后左，`ComputeWhichIndexToSelectAfterDeletion`）
 *   - 导出分组（按颜色 / 按格式）+ `ToTxt(';')` / `ToJson()`
 *
 * 基准：`tools/oracle-colorformats` 的 `export*` 字段。
 *
 * ## 与旧实现的两处差异（**有意**，见 README §6.52）
 * 1. `ToTxt` 里 `Decimal` 的"补空格"判断旧版写的是 `key == "Decimal"`，而实际 key 是
 *    `"DECIMAL"` 或 `"colorN"` → 条件永假。这里改成大小写无关，使"按格式分组"的
 *    DECIMAL 行不再与 `colorN` 粘连（旧版结果是 `color116711169` 这种不可读的粘连）。
 * 2. 删除时若选中集合为空，旧版 `indicesToRemove.Last()` 会抛 `InvalidOperationException`。
 *    页面里右键菜单挂在色块上、选中集合必然非空，故不可达；这里返回 `-1`（不选中）而不抛。
 *
 * 注意 `CIEXYZXYZ(...)` 这种"格式名重复"**照留**：它是"把格式名从展示文本里剥掉"
 * 这套策略本身的缺陷（CIEXYZ 的展示前缀是 `XYZ`，与格式名 `CIEXYZ` 对不上），
 * 不在本次修复范围。基准里有对应字节。
 */

import { getColorText, formatLabel, type Rgb } from './colorFormats.ts'
import { FORMAT_KEYS } from './colorFormats.ts'

/** 颜色等价键（对齐 `System.Drawing.Color` / WPF `Color` 的 `Equals`：逐通道比较 ARGB） */
export function colorKey(c: Rgb): string {
  return `${c.a},${c.r},${c.g},${c.b}`
}

/** 旧 VM 初始化灌入的两条示例色，顺序 `A|R|G|B` */
export const SEED_COLOR_STRINGS = ['254|254|254|1', '204|254|204|1'] as const

/**
 * 解析 `"A|R|G|B"`（旧 VM 的格式，🔴 首段是 **Alpha**，不是常见 RGBA 的 R）。
 * 解析失败返回 null（旧版用 `byte.Parse`，越界/非数字会抛）。
 */
export function parseSeedColor(text: string): Rgb | null {
  const parts = text.split('|')
  if (parts.length !== 4) return null
  const nums = parts.map((p) => Number(p.trim()))
  if (nums.some((n) => !Number.isInteger(n) || n < 0 || n > 255)) return null
  return { a: nums[0], r: nums[1], g: nums[2], b: nums[3] }
}

/** 初始历史色板（旧 `InitializeViewModel`） */
export function createInitialHistory(): Rgb[] {
  return SEED_COLOR_STRINGS.map((s) => parseSeedColor(s)).filter((c): c is Rgb => c !== null)
}

/**
 * `OnSelectedColorChanged` —— 把当前色**去重后提到历史最前**，并返回它应处的下标（恒为 0）。
 *
 * 原地修改 `history`（与旧 `ObservableCollection` 的副作用一致）。
 */
export function promoteColor(history: Rgb[], color: Rgb): number {
  const existing = history.findIndex((c) => colorKey(c) === colorKey(color))
  if (existing !== -1) history.splice(existing, 1)
  history.unshift(color)
  return 0
}

/**
 * `ComputeWhichIndexToSelectAfterDeletion` —— 删除后"就近重选"（**先向右找、再向左找**）。
 *
 * @param colorsCount 删除**前**的颜色总数（旧调用点传的是 `已删除数 + 剩余数`）
 * @param indicesToRemove 被删除颜色在**原**列表中的下标（顺序即 `SelectedItems` 顺序）
 * @returns 应选中的下标；无剩余则返回 -1
 *
 * 🔴 逐行转录，包括 `appearancesOfMinusOne` 那套"把原下标折算成剩余列表下标"的做法。
 * 别改成"就地删完再找相邻"——多选非连续时结论不同。
 */
export function computeIndexToSelectAfterDeletion(colorsCount: number, indicesToRemove: number[]): number {
  if (indicesToRemove.length === 0) return -1

  const newIndices: number[] = []
  for (let i = 0; i < colorsCount; i++) newIndices.push(i)
  for (const index of indicesToRemove) {
    if (index >= 0 && index < newIndices.length) newIndices[index] = -1
  }

  let appearancesOfMinusOne = 0
  for (let i = 0; i < newIndices.length; i++) {
    if (newIndices[i] < 0) {
      appearancesOfMinusOne += 1
      continue
    }
    newIndices[i] -= appearancesOfMinusOne
  }

  const lastSelectedIndex = indicesToRemove[indicesToRemove.length - 1]
  for (let i = lastSelectedIndex - 1, j = lastSelectedIndex + 1; ; i -= 1, j += 1) {
    if (j < newIndices.length && newIndices[j] !== -1) return newIndices[j]
    if (i >= 0 && newIndices[i] !== -1) return newIndices[i]
    if (j >= newIndices.length && i < 0) break
  }

  return -1
}

/** 导出分组方式 */
export type GroupExportedColorsBy = 'color' | 'format'

/** 导出字典：外层 key → 内层 key → 值。（JS 普通对象的字符串键保持插入顺序） */
export type ExportDictionary = Record<string, Record<string, string>>

/** `ColorFormatModel.GetColorText` + "剥掉格式名前缀"（旧 `ExportColors` 的内层循环） */
function exportedValue(color: Rgb, formatKey: string): string {
  const label = formatLabel(formatKey)
  let text = getColorText(color, formatKey)
  // 🔴 旧版只为 HEX 补 '#'（在剥前缀**之前**）
  if (label === 'HEX') text = '#' + text
  return stripCaseInsensitive(text, label.toLowerCase())
}

/** `String.Replace(oldValue, "", StringComparison.InvariantCultureIgnoreCase)` 的等价（全部替换） */
function stripCaseInsensitive(text: string, needle: string): string {
  if (!needle) return text
  const lower = text.toLowerCase()
  let out = ''
  let i = 0
  while (i < text.length) {
    if (lower.startsWith(needle, i)) {
      i += needle.length
      continue
    }
    out += text[i]
    i += 1
  }
  return out
}

/** `SerializationHelper.ConvertToDesiredColorFormats` */
export function groupForExport(colors: Rgb[], method: GroupExportedColorsBy): ExportDictionary {
  const result: ExportDictionary = {}

  if (method === 'color') {
    colors.forEach((color, index) => {
      const inner: Record<string, string> = {}
      for (const key of FORMAT_KEYS) inner[formatLabel(key)] = exportedValue(color, key)
      result[`color${index + 1}`] = inner
    })
  } else {
    for (const key of FORMAT_KEYS) {
      const inner: Record<string, string> = {}
      colors.forEach((color, index) => {
        inner[`color${index + 1}`] = exportedValue(color, key)
      })
      result[formatLabel(key)] = inner
    }
  }

  return result
}

/**
 * `SerializationHelper.ToTxt(source, separator)`。
 *
 * 🔴 差异 #1：`Decimal` 补空格的特例在旧版是 `key == "Decimal"`（永假），
 * 这里改成大小写无关比较 —— 于是"按格式分组"时 DECIMAL 行变成 `color1 130814`。
 */
export function exportToTxt(source: ExportDictionary, separator = ';'): string {
  let res = ''
  for (const [key, values] of Object.entries(source)) {
    res += `${key}${separator}`
    for (const [p, raw] of Object.entries(values)) {
      const v = key.toLowerCase() === 'decimal' ? ' ' + raw : raw
      res += `${p}${v}${separator}`
    }
    while (res.endsWith(separator)) res = res.slice(0, -1)
    res += '\r\n'
  }
  return res
}

/**
 * `SerializationHelper.ToJson(source, indented)`。
 *
 * ⚠️ .NET 的缩进用 `Environment.NewLine`（本机 = CRLF），而 `JSON.stringify(d, null, 2)`
 * 用 `\n`，故缩进版必须把换行补成 CRLF 才能逐字节对齐。
 */
export function exportToJson(source: ExportDictionary, indented = true): string {
  if (!indented) return JSON.stringify(source)
  return JSON.stringify(source, null, 2).replace(/\n/g, '\r\n')
}
