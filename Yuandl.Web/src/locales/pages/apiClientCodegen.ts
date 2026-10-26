/**
 * apiClient 页「代码片段面板」（ApiCodegenPanel）的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 语言名（cURL / JavaScript (fetch) / Python (requests)）是**技术名**，不翻译；
 * - **生成出来的代码**（含其中的注释）属「数据」，不翻译 ——
 *   与 `utils/regexCodegen.ts` 的既有范式一致（生成的片段保持开发者习惯）；
 * - 只有面板自身的文案（复制按钮、空态、失败提示）走词条。
 */

import type { PageMessages } from '../catalog-types/types'

const zh = {
  btnCopy: "复制",
  emptyNoRequest: "选中一个请求后生成代码",
  errGenerate: "生成失败：{msg}",
  msgCopied: "已复制 {lang} 代码",
  errCopy: "复制失败：{msg}",
} as const

const en: PageMessages<typeof zh> = {
  btnCopy: "Copy",
  emptyNoRequest: "Select a request to generate the code",
  errGenerate: "Failed to generate the code: {msg}",
  msgCopied: "Copied the {lang} code",
  errCopy: "Copy failed: {msg}",
}

export default { zh, en }
