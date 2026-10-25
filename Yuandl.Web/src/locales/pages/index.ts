/**
 * 各页面词条表汇总。
 *
 * 🔴 设计要点：
 *   1. **每个页面一个文件**，导出 `{ zh, en }` 一对 —— 两种语言在同一文件里
 *      对照，改的时候不可能漏改一边（这是之前单一大词条文件最容易出问题的地方）。
 *   2. **命名空间 = 文件名**（如 `base64.ts` → `pages.base64.*`），
 *      页面里用 `$t('pages.base64.copy')` 取值。
 *   3. **类型由 `zh` 推导** —— `en` 必须是 `zh` 的同构类型，
 *      少一个键 / 多一个键 / 类型不符都会在编译期报错。
 *
 * 新增页面词条：在 `./pages/` 下建 `<page>.ts`，导出 `{ zh, en }`，
 * 然后在下面的 `catalogs` 里登记一行。
 */

/** 单个页面的词条对：zh 为基准，en 必须与其同构 */
export interface PageCatalog {
  readonly zh: Readonly<Record<string, unknown>>;
  readonly en: Readonly<Record<string, unknown>>;
}

// ---- 各页面的词条（每个页面一个文件）----
//
// 🔴 用 `import.meta.glob` **自动发现**，不手工登记 ——
//    手工登记的话，每迁一个页面就要改这个文件，
//    并行迁移时必然互相覆盖（后写的把先写的登记冲掉）。
//    自动发现让每个页面只碰自己的那一个文件，天然可并行。
const modules = import.meta.glob<{ default: PageCatalog }>('./*.ts', {
  eager: true,
})

/** 已登记的页面词条（键 = 命名空间 = 文件名，值 = 该页词条） */
const catalogs: Record<string, PageCatalog> = {}
for (const [path, mod] of Object.entries(modules)) {
  // 跳过本文件自身（它是汇总器，不是页面词条）
  if (path === './index.ts') continue
  const ns = path.replace(/^\.\//, '').replace(/\.ts$/, '')
  catalogs[ns] = mod.default
};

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
