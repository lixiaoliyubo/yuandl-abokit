/**
 * mimeType 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
      search: "搜索",
      searchPlaceholder: "输入扩展名（如 .txt）或 MIME 类型（如 text/plain）进行搜索",
      clear: "清除",
      extColumn: "扩展名",
      mimeColumn: "MIME 类型",
      descColumn: "描述",
      total: "共 {count} 项 · 点击行复制",
      copied: "复制成功",
      copyFailed: "复制失败：{msg}",
    } as const

const en: PageMessages<typeof zh> = {
      search: "Search",
      searchPlaceholder: "Enter an extension (e.g. .txt) or a MIME type (e.g. text/plain) to search",
      clear: "Clear",
      extColumn: "Extension",
      mimeColumn: "MIME type",
      descColumn: "Description",
      total: "{count} items · click a row to copy",
      copied: "Copied",
      copyFailed: "Copy failed: {msg}",
    }

export default { zh, en }
