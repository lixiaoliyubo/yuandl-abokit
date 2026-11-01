import type { HeaderParamsDto } from '@/types/host'
import type { ApiEnvironmentModel, ApiNodeModel, ApiRequestModel, ApiVariableModel } from './model'

/**
 * 变量作用域链与 `{{变量}}` 插值（清单 ③）
 * 优先级（低 → 高）：全局变量 < 环境 < 集合 < 文件夹 < 请求。
 * 实现方式是把各层**按优先级从低到高依次覆盖**进一个扁平表：
 * 高优先级的后写，自然覆盖低优先级 —— 比写一堆 `if` 判断可读得多，
 * 且新增作用域层时只需在 `collectScopes` 里多 push 一个（开闭原则）。
 *
 * 🔴 插值在**前端**完成（宿主只看见最终 URL/头/体）。理由：变量作用域的选择、
 * 环境的启用状态、"未解析变量"的高亮提示都是纯 UI 状态；放宿主会让每次敲键
 * 都要过一次跨进程往返，且宿主拿不到"用户当前想看哪个环境"。
 */

/**
 * 一个作用域层（已解析成扁平键值）
 *
 * 🔴 `labelKey` / `labelParams` 存的是**词条 key 与参数**，不是现成文案 ——
 * 工具层不碰语言，由视图 `t(labelKey, labelParams)` 翻译（切换语言立即生效）。
 */
export interface VarScope {
  /** 展示名的词条 key（`pages.apiClientVariable.scope*`） */
  labelKey: string
  /** 展示名的占位符参数（如环境名 / 节点名） */
  labelParams?: Record<string, string>
  /** 该层的扁平键值表（变量名 → 变量值，只含已启用且带名字的项） */
  values: Record<string, string>
}

/** 插值结果 */
export interface InterpolationResult {
  /** 替换后的文本（未定义的变量原样保留） */
  text: string
  /** 文中出现但任何作用域都没定义的变量名（去重，按首次出现顺序） */
  missing: string[]
}

/** `{{ name }}` —— 允许变量名两侧有空白（对齐 Postman/Bruno 习惯） */
const TOKEN = /\{\{\s*([A-Za-z0-9_$.\-[\]]+)\s*\}\}/g

/** 把 Typed 变量列表压成扁平表；`secret` 与 `string` 同处理（值就是字符串） */
export function flattenTyped(vars: ApiVariableModel[]): Record<string, string> {
  const result: Record<string, string> = {}
  for (const item of vars) {
    if (!item.enabled || !item.name) continue
    result[item.name] = item.value
  }
  return result
}

/**
 * 把某个环境的变量解析成扁平表，并**沿 `inherits` 向上合并**。
 *
 * @param environments 环境列表
 * @param name 目标环境名
 * @param seen 递归保护（环境名被写成环时不会栈溢出）
 */
export function resolveEnvironment(
  environments: ApiEnvironmentModel[],
  name: string,
  seen: Set<string> = new Set(),
): Record<string, string> {
  if (!name || seen.has(name)) return {}
  const env = environments.find((e) => e.name === name)
  if (!env) return {}

  seen.add(name)
  const inherited = env.inherits ? resolveEnvironment(environments, env.inherits, seen) : {}
  return { ...inherited, ...flattenTyped(env.vars) }
}

/**
 * 收集从低到高的作用域链。
 *
 * @param ancestors 当前请求的祖先节点链，**从外到内**（工作区 → 集合 → 文件夹）
 * @param request 当前请求（未保存时为临时草稿，其 `vars` 仍参与最高优先级）
 * @param globalNode 全局配置单例节点（`nodeType === 3`）；可能不存在
 * @param activeEnv 当前启用的环境名
 */
export function collectScopes(
  ancestors: ApiNodeModel[],
  request: ApiRequestModel | null,
  globalNode: ApiNodeModel | null,
  activeEnv: string,
): VarScope[] {
  const scopes: VarScope[] = []

  if (globalNode) {
    scopes.push({
      labelKey: 'pages.apiClientVariable.scopeGlobal',
      values: flattenTyped(globalNode.vars),
    })
  }

  // 环境：取**最内层**定义过环境的祖先（集合通常挂在工作区下，工作区的环境是兜底）
  const envOwner = [...ancestors].reverse().find((node) => node.environments.length > 0)
  if (envOwner && activeEnv) {
    scopes.push({
      labelKey: 'pages.apiClientVariable.scopeEnv',
      labelParams: { env: activeEnv },
      values: resolveEnvironment(envOwner.environments, activeEnv),
    })
  }

  for (const node of ancestors) {
    // 🔴 节点名为空时换一条**无参数**的词条 —— 否则 `{name}` 会插出空串，
    //    而"未命名"这层中文若写在 utils 里就绕过了翻译。
    scopes.push(
      node.name
        ? {
            labelKey: 'pages.apiClientVariable.scopeNode',
            labelParams: { name: node.name },
            values: flattenTyped(node.vars),
          }
        : {
            labelKey: 'pages.apiClientVariable.scopeNodeUnnamed',
            values: flattenTyped(node.vars),
          },
    )
  }

  if (request) {
    scopes.push({
      labelKey: 'pages.apiClientVariable.scopeRequest',
      values: flattenTyped(request.vars),
    })
  }

  return scopes
}

/** 把作用域链合并成一张表（后者覆盖前者） */
export function mergeScopes(scopes: VarScope[]): Record<string, string> {
  const merged: Record<string, string> = {}
  for (const scope of scopes) {
    Object.assign(merged, scope.values)
  }
  return merged
}

/**
 * 对一段文本做 `{{变量}}` 替换。
 *
 * 🔴 未定义的变量**原样保留**（`{{name}}` 不删也不替换成空串）——
 * 这是 Postman / Bruno 的共同行为，也是唯一不会掩盖错误的做法：
 * 替换成空串会让人以为"变量生效了"，而服务端收到的却是一段被悄悄削掉的 URL。
 */
export function interpolate(text: string, values: Record<string, string>): InterpolationResult {
  if (!text) return { text: text ?? '', missing: [] }

  const missing: string[] = []
  const output = text.replace(TOKEN, (whole: string, name: string) => {
    if (Object.prototype.hasOwnProperty.call(values, name)) {
      return values[name] ?? ''
    }
    if (!missing.includes(name)) missing.push(name)
    return whole
  })

  return { text: output, missing }
}

/** 对请求头 / 参数表做插值（只处理启用的行） */
export function interpolateRows(
  rows: HeaderParamsDto[],
  values: Record<string, string>,
): { rows: HeaderParamsDto[]; missing: string[] } {
  const missing: string[] = []
  const mapped = rows.map((row) => {
    if (!row.isCheck) return row
    const key = interpolate(row.key, values)
    const value = interpolate(row.value, values)
    for (const name of [...key.missing, ...value.missing]) {
      if (!missing.includes(name)) missing.push(name)
    }
    return { ...row, key: key.text, value: value.text }
  })

  return { rows: mapped, missing }
}

/** 判断一行是否值得发送（键非空 + 已勾选） */
export function isRowSendable(row: HeaderParamsDto): boolean {
  return row.isCheck && row.key.trim().length > 0
}

/**
 * 从全部作用域里列出"当前可见的变量清单"，供"插入变量"面板展示。
 *
 * 同名变量按优先级取最高者，但**记下来源层**，这样面板能告诉用户
 * "这个 `baseUrl` 来自集合变量，而不是环境变量" —— 排错时这是关键信息。
 *
 * 🔴 `sourceKey` / `sourceParams` 是**词条 key 与参数**（不是现成文案）——
 * 工具层不碰语言，由视图 `t(sourceKey, sourceParams)` 翻译。
 */
export function describeVariables(
  scopes: VarScope[],
): Array<{
  /** 变量名（`{{ }}` 里写的那个标识） */
  name: string
  /** 按作用域优先级取到的生效值（同名变量取最高优先级那层） */
  value: string
  /** 来源层展示名的词条 key（如 `pages.apiClientVariable.scopeNode`） */
  sourceKey: string
  /** 来源层展示名的占位符参数（集合名 / 文件夹名 / 环境名） */
  sourceParams?: Record<string, string>
}> {
  const byName = new Map<
    string,
    { name: string; value: string; sourceKey: string; sourceParams?: Record<string, string> }
  >()
  for (const scope of scopes) {
    for (const [name, value] of Object.entries(scope.values)) {
      byName.set(name, {
        name,
        value,
        sourceKey: scope.labelKey,
        sourceParams: scope.labelParams,
      })
    }
  }

  return [...byName.values()].sort((a, b) => a.name.localeCompare(b.name))
}
