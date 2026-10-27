/**
 * 各页面词条表汇总。
 *
 * 🔴 设计要点：
 *   1. **每个页面一个文件**，导出 `{ zh, en }` 一对 —— 两种语言在同一文件里
 *      对照，改的时候不可能漏改一边（这是之前单一大词条文件最容易出问题的地方）。
 *   2. **命名空间 = 文件名**（如 `base64.ts` → `pages.base64.*`），
 *      页面里用 `$t('pages.base64.copy')` 取值。
 *   3. **同构类型由 `PageMessages` 推导**（见 `../catalog-types/types.ts`）——
 *      `en` 必须与 `zh` 键完全一致，值放宽为 `string`。
 *
 * 新增页面词条：在 `./pages/` 下建 `<page>.ts`，导出 `{ zh, en }`，
 * 会被下面的 `import.meta.glob` **自动发现**，无需手工登记。
 */

import type { PageCatalog } from '../catalog-types/types'

export type { PageCatalog }
export type { PageMessages } from '../catalog-types/types'

// ---- 各页面的词条（每个页面一个文件）----
//
// 🔴 用 `import.meta.glob` **自动发现**，不手工登记 ——
//    手工登记的话，每迁一个页面就要改这个文件，
//    并行迁移时必然互相覆盖（后写的把先写的登记冲掉）。
//    自动发现让每个页面只碰自己的那一个文件，天然可并行。
//
//    glob 会把本目录下**所有** `.ts` 都捞进来。类型基建已移到
//    `../catalog-types/` 避开，但这里仍按「导出形态」兜底过滤 ——
//    将来若在本目录放进任何非词条文件（如工具函数），
//    它的 `mod.default` 会是 undefined，直接炸
//    `Cannot read properties of undefined (reading 'zh')`。
const modules = import.meta.glob<{ default?: PageCatalog }>(['./*.ts', './*/*.ts'], {
  eager: true,
})

/** 已登记的页面词条（键 = 命名空间 = 文件名，值 = 该页词条） */
const catalogs: Record<string, PageCatalog> = {}
for (const [path, mod] of Object.entries(modules)) {
  const pair = mod.default
  // 非词条文件没有 `{ zh, en }` default 导出 → 直接跳过
  if (!pair || !pair.zh || !pair.en) continue
  // 命名空间 = 文件名（去掉分类目录）：'./encoding/base64.ts' → 'base64'
  const ns = path.replace(/^\.\//, '').replace(/\.ts$/, '').split('/').pop() ?? ''
  catalogs[ns] = pair
}

/** 页面命名空间清单（供校验脚本与迁移进度表使用） */
export type PageNamespace = keyof typeof catalogs

/** 汇总成 vue-i18n 需要的 `{ zh, en }` 两棵树 */
function buildTree(): { zh: Record<string, unknown>; en: Record<string, unknown> } {
  const zh: Record<string, unknown> = {}
  const en: Record<string, unknown> = {}
  for (const [ns, pair] of Object.entries(catalogs)) {
    zh[ns] = pair.zh
    en[ns] = pair.en
  }
  return { zh, en }
}

export const pageMessages = buildTree()

/** 已登记的页面命名空间（运行时用，供校验脚本读） */
export const pageNamespaces = Object.keys(catalogs) as PageNamespace[]
