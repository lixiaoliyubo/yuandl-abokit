/**
 * 工具类型（分类）映射 —— 首页卡片筛选共用
 * ----------------------------------------------------------------------------
 * 按路由前缀归类。首页卡片来自宿主远程库（NavCardDto.route），
 * 这里只做「路由 → 类型」的纯函数映射，宿主不需要任何改动。
 */

export interface ToolCategory {
  id: string
  label: string
  /** 路由前缀（匹配 card.route 的开头） */
  prefixes: string[]
}

export const TOOL_CATEGORIES: ToolCategory[] = [
  { id: 'all', label: '全部', prefixes: [] },
  { id: 'dev', label: '开发', prefixes: ['/encoding', '/string', '/dataformat', '/converters'] },
  { id: 'network', label: '网络', prefixes: ['/debugging'] },
  { id: 'utility', label: '工具', prefixes: ['/utility'] },
  { id: 'system', label: '系统', prefixes: ['/management'] },
  { id: 'media', label: '自媒体', prefixes: ['/mediaing'] },
  { id: 'common', label: '常用', prefixes: ['/', '/bridge', '/settings'] },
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
