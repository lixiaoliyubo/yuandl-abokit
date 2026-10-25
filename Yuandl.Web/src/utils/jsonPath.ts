/**
 * JSONPath 查询
 * ----------------------------------------------------------------------------
 * 包 `jsonpath-plus`（浏览器安全的纯 JS 实现，无 Node 依赖）。
 *
 * ## 为什么还要这层包装
 * `JSONPath()` 的返回值是一组**裸值**，界面上真正需要的是「值 + 它在文档里的路径」，
 * 否则用户查出来 5 个 `name` 却不知道各自属于哪条记录。这里统一成 `JsonPathHit`：
 *
 *   · `path` 取自库的 `resultType: 'path'`（形如 `$['data'][2]['name']`），
 *     点行可以把这个路径复制出来直接给别的工具用；
 *   · `parent` 单独留一份：`path` 末端若是数组下标，用户常常想改它，
 *     有父容器才能在当前页做「就地定位」这类扩展。
 *
 * ## 路径写法兼容
 * 用户从别处（浏览器 DevTools、Postman）抄来的路径常以 `$` 开头，也可能写成
 * `data.items[0]`（少了 `$.`）。这里统一补 `$.` 前缀，避免"明明对的路径却查不到"。
 */
import { JSONPath } from 'jsonpath-plus'

/** 单条命中 */
export interface JsonPathHit {
  /** 文档内路径，如 `$['data'][2]['name']` */
  path: string
  /** 命中的值（可能是对象/数组/标量） */
  value: unknown
}

/** 查询选项 */
export interface JsonPathOptions {
  /** 结果去重（同一路径不会被多个表达式重叠命中） */
  unique?: boolean
}

/** 短语展示：路径没有 `$` 前缀时补上 */
export function normalizePath(expression: string): string {
  const text = expression.trim()
  if (!text) {
    return text
  }
  if (text.startsWith('$')) {
    return text
  }
  // `data.items[0]` / `['data']` 都补成 `$.` 开头
  return text.startsWith('[') ? `$${text}` : `$.${text}`
}

/**
 * 执行查询。
 *
 * @throws 表达式语法错误时抛出（由调用方转成界面提示）
 */
export function queryJsonPath(
  data: unknown,
  expression: string,
  options: JsonPathOptions = {},
): JsonPathHit[] {
  const path = normalizePath(expression)
  if (!path) {
    return []
  }

  // `resultType: 'all'` 返回 [{ path, value, parent, parentProperty }]，
  // 比 `'value'` 多带路径 —— 界面上"值 + 出处"正是要这两样。
  const found = JSONPath({
    path,
    json: data as object,
    resultType: 'all',
    wrap: true,
  }) as unknown as { path: string; value: unknown }[]

  const seen = new Set<string>()
  const hits: JsonPathHit[] = []
  for (const item of Array.isArray(found) ? found : []) {
    // 多表达式场景下同一路径可能重复命中，按路径去重（`unique: false` 可关掉）
    if (options.unique !== false) {
      if (seen.has(item.path)) {
        continue
      }
      seen.add(item.path)
    }
    hits.push({ path: item.path, value: item.value })
  }
  return hits
}

/** 命中的值 → 可读文本（对象/数组自动 2 空格缩进） */
export function formatHitValue(value: unknown): string {
  if (value === undefined) {
    return 'undefined'
  }
  if (typeof value === 'string') {
    return JSON.stringify(value)
  }
  if (value === null) {
    return 'null'
  }
  if (typeof value === 'object') {
    return JSON.stringify(value, null, 2)
  }
  return String(value)
}

/** 命中的值 → 类型名（界面上给个彩色小标签） */
export function valueKind(value: unknown): string {
  if (value === null) {
    return 'null'
  }
  if (Array.isArray(value)) {
    return 'array'
  }
  return typeof value
}

/**
 * 常用表达式速查（面板里点一下就填进输入框）。
 * 全部是 `jsonpath-plus` 支持的语法，不做"仅部分实现"的假承诺。
 *
 * 🔴 `labelKey` / `hintKey` 存的是**词条 key**（不是文案本身）——
 *    显示文案由调用方按当前语言翻译，见 `src/locales/pages/jsonPath.ts`。
 */
export interface JsonPathSample {
  expression: string
  /** 按钮文案词条 key */
  labelKey: string
  /** 悬浮说明词条 key */
  hintKey: string
}

export const JSONPATH_SAMPLES: readonly JsonPathSample[] = [
  {
    expression: '$',
    labelKey: 'pages.jsonPath.samples.wholeDoc',
    hintKey: 'pages.jsonPath.sampleHints.wholeDoc',
  },
  {
    expression: '$..name',
    labelKey: 'pages.jsonPath.samples.recursiveName',
    hintKey: 'pages.jsonPath.sampleHints.recursiveName',
  },
  {
    expression: '$[*]',
    labelKey: 'pages.jsonPath.samples.arrayItems',
    hintKey: 'pages.jsonPath.sampleHints.arrayItems',
  },
  {
    expression: '$..book[?(@.price < 10)]',
    labelKey: 'pages.jsonPath.samples.filterPrice',
    hintKey: 'pages.jsonPath.sampleHints.filterPrice',
  },
  {
    expression: '$..*',
    labelKey: 'pages.jsonPath.samples.allNodes',
    hintKey: 'pages.jsonPath.sampleHints.allNodes',
  },
  {
    expression: "$['data']['items'][0]",
    labelKey: 'pages.jsonPath.samples.byPath',
    hintKey: 'pages.jsonPath.sampleHints.byPath',
  },
]

/** JSONPath 常见写法示例文档（页面「示例」按钮用） */
export const JSONPATH_DEMO_JSON = `{
  "store": {
    "book": [
      { "category": "reference", "author": "Nigel Rees", "title": "Sayings of the Century", "price": 8.95 },
      { "category": "fiction", "author": "Evelyn Waugh", "title": "Sword of Honour", "price": 12.99 },
      { "category": "fiction", "author": "Herman Melville", "title": "Moby Dick", "price": 8.99 },
      { "category": "fiction", "author": "J. R. R. Tolkien", "title": "The Lord of the Rings", "price": 22.99 }
    ],
    "bicycle": { "color": "red", "price": 19.95 }
  },
  "expensive": 10
}`
