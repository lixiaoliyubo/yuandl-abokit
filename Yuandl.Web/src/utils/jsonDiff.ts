/**
 * JSON 结构化差异对比 —— 纯前端零依赖
 * 与文本 diff 的区别：按 JSON 结构（键路径）对齐，而不是按行。
 * 递归深比较产出树：新增 / 删除 / 修改 / **类型变化**（如 string → number）四色标记。
 * 数组按索引对齐；对象按键路径展开；`$` 为根。
 */

/** 差异类型：新增 / 删除 / 值变化 / 类型变化（string → number 这类） */
export type DiffKind = 'added' | 'removed' | 'changed' | 'typechanged'

/** 差异树的一个节点 */
export interface DiffNode {
  /** 键路径段（根为 $；数组元素为 [i]） */
  path: string
  /** 显示名（不含前缀） */
  name: string
  /** 该节点属于哪种差异 */
  kind: DiffKind
  /** 旧值摘要（removed/changed/typechanged 有） */
  oldPreview?: string
  /** 新值摘要 */
  newPreview?: string
  /** 子节点（对象键 / 数组元素）；叶子节点为空数组 */
  children: DiffNode[]
}

const MAX_DEPTH = 64
const PREVIEW_LIMIT = 120

/** 值摘要（截断长文本；显示 JSON 类型名 + 内容预览） */
function preview(value: unknown): string {
  const type = Array.isArray(value) ? 'array' : value === null ? 'null' : typeof value
  let text: string
  if (type === 'string') text = `"${value}"`
  else if (type === 'object' || type === 'array') text = JSON.stringify(value)
  else text = String(value)
  if (text.length > PREVIEW_LIMIT) text = `${text.slice(0, PREVIEW_LIMIT)}…`
  return text
}

/** 返回类型名称。 */
function typeName(value: unknown): string {
  if (value === null) return 'null'
  if (Array.isArray(value)) return 'array'
  return typeof value
}

/**
 * 深比较两个已解析的 JSON 值，产出差异树（children 嵌套）。
 * 两边类型不同 → 单个 typechanged 节点（不再下钻）。
 */
export function diffJson(oldValue: unknown, newValue: unknown): DiffNode[] {
  /** 返回遍历结果。 */
  const walk = (oldV: unknown, newV: unknown, path: string, name: string, depth: number): DiffNode[] => {
    const oldType = typeName(oldV)
    const newType = typeName(newV)

    if (oldType !== newType) {
      return [
        {
          path,
          name,
          kind: 'typechanged',
          oldPreview: `${oldType}: ${preview(oldV)}`,
          newPreview: `${newType}: ${preview(newV)}`,
          children: [],
        },
      ]
    }

    if (oldType === 'object') {
      const oldObj = oldV as Record<string, unknown>
      const newObj = newV as Record<string, unknown>
      const keys = [...new Set([...Object.keys(oldObj), ...Object.keys(newObj)])].sort()
      const children: DiffNode[] = []
      for (const key of keys) {
        const childPath = path === '$' ? `$.${key}` : `${path}.${key}`
        const inOld = key in oldObj
        const inNew = key in newObj
        if (inOld && !inNew) {
          children.push({ path: childPath, name: key, kind: 'removed', oldPreview: preview(oldObj[key]), children: [] })
        } else if (!inOld && inNew) {
          children.push({ path: childPath, name: key, kind: 'added', newPreview: preview(newObj[key]), children: [] })
        } else if (depth < MAX_DEPTH) {
          children.push(...walk(oldObj[key], newObj[key], childPath, key, depth + 1))
        } else if (JSON.stringify(oldObj[key]) !== JSON.stringify(newObj[key])) {
          children.push({ path: childPath, name: key, kind: 'changed', oldPreview: preview(oldObj[key]), newPreview: preview(newObj[key]), children: [] })
        }
      }
      return children
    }

    if (oldType === 'array') {
      const oldArr = oldV as unknown[]
      const newArr = newV as unknown[]
      const maxLen = Math.max(oldArr.length, newArr.length)
      const children: DiffNode[] = []
      for (let i = 0; i < maxLen; i++) {
        const childPath = `${path}[${i}]`
        if (i >= oldArr.length) {
          children.push({ path: childPath, name: `[${i}]`, kind: 'added', newPreview: preview(newArr[i]), children: [] })
        } else if (i >= newArr.length) {
          children.push({ path: childPath, name: `[${i}]`, kind: 'removed', oldPreview: preview(oldArr[i]), children: [] })
        } else if (depth < MAX_DEPTH) {
          children.push(...walk(oldArr[i], newArr[i], childPath, `[${i}]`, depth + 1))
        } else if (JSON.stringify(oldArr[i]) !== JSON.stringify(newArr[i])) {
          children.push({ path: childPath, name: `[${i}]`, kind: 'changed', oldPreview: preview(oldArr[i]), newPreview: preview(newArr[i]), children: [] })
        }
      }
      return children
    }

    if (oldV !== newV) {
      return [{ path, name, kind: 'changed', oldPreview: preview(oldV), newPreview: preview(newV), children: [] }]
    }
    return []
  }

  return walk(oldValue, newValue, '$', '$', 0)
}

/** 统计 Diffs。 */
export function countDiffs(nodes: DiffNode[]): Record<DiffKind, number> {
  const counts: Record<DiffKind, number> = { added: 0, removed: 0, changed: 0, typechanged: 0 }
  /** 处理访问。 */
  const visit = (list: DiffNode[]): void => {
    for (const node of list) {
      counts[node.kind]++
      visit(node.children)
    }
  }
  visit(nodes)
  return counts
}
