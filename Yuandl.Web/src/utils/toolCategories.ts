/**
 * 工具类型（分类）映射 —— 首页卡片筛选共用
 * ----------------------------------------------------------------------------
 * 按路由前缀归类。首页卡片来自宿主远程库（NavCardDto.route），
 * 这里只做「路由 → 类型」的纯函数映射，宿主不需要任何改动。
 */

export interface ToolCategory {
  id: string
  /** i18n 词条 key（`pages.home.category*`），视图里用 `t(cat.labelKey)` 取值 */
  labelKey: string
  /** 路由前缀（匹配 card.route 的开头） */
  prefixes: string[]
}

export const TOOL_CATEGORIES: ToolCategory[] = [
  { id: 'all', labelKey: 'pages.home.categoryAll', prefixes: [] },
  { id: 'dev', labelKey: 'pages.home.categoryDev', prefixes: ['/encoding', '/string', '/dataformat', '/converters'] },
  { id: 'network', labelKey: 'pages.home.categoryNetwork', prefixes: ['/debugging'] },
  { id: 'utility', labelKey: 'pages.home.categoryUtility', prefixes: ['/utility'] },
  { id: 'system', labelKey: 'pages.home.categorySystem', prefixes: ['/management'] },
  { id: 'media', labelKey: 'pages.home.categoryMedia', prefixes: ['/mediaing'] },
  { id: 'common', labelKey: 'pages.home.categoryCommon', prefixes: ['/', '/bridge', '/settings'] },
]

/** 按路由前缀取分类 id（取最长前缀命中；无命中归「开发」）。 */
export function categoryOfRoute(route: string | undefined | null): string {
  if (!route) return 'dev'
  const hit = TOOL_CATEGORIES.filter((c) => c.id !== 'all')
    .flatMap((c) => c.prefixes.map((p) => ({ id: c.id, p })))
    .filter(({ p }) => (p === '/' ? route === '/' || route === '' : route.startsWith(p)))
    .sort((a, b) => b.p.length - a.p.length)[0]
  return hit?.id ?? 'dev'
}
