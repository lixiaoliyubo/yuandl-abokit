/**
 * 404 页（NotFoundView）—— 页面文案
 * ---------------------------------------------------------------------------
 * 命名空间：`notFound`
 *
 * 🔴 `en` 段的值必须用**双引号** —— `tools/check-migrated-pages.cjs` 只认双引号
 *    （正则 `:\s*"([^"]*)"`），单引号会被判成「en 段全空」。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  title: "404",
  subtitle: "找不到该页面",
  backHome: "返回概览",
} as const

const en: PageMessages<typeof zh> = {
  title: "404",
  subtitle: "The page you are looking for was not found",
  backHome: "Back to Overview",
}

export default { zh, en }
