/**
 * JSON Schema → Element Plus 表单配置
 * 把一份 schema 变成「一张能渲染也能保存的表单配置」，产出两样东西：
 *
 * 1. `fields`：扁平化的字段数组（嵌套对象展开成 `address.city` 这种点路径）。
 * 2. `model`：与字段对应的初始值对象。
 *
 * ## 为什么扁平化而不是树
 *
 * 树形结构渲染时要写递归组件，配置也没法直接喂给 `el-form`（`el-form-item` 的
 * `prop` 天生支持 `a.b` 点路径，`el-form` 的校验也认）。扁平之后：
 * 渲染是一层 `v-for`、跑校验不用特殊处理、配置文件肉眼可读可改。
 * 代价是丢了「这一组字段同属一个对象」的视觉分组 —— 用 `depth` 缩进补回来。
 *
 * ## 组件选型（尽量选「一个字段一个控件」的那个）
 *
 * | schema 特征 | 组件 |
 * |---|---|
 * | `enum`（字符串/数字） | `select` |
 * | `type: string` + `format: date(-time)` | `date-picker` |
 * | `type: string` + `format: time` | `time-picker` |
 * | `type: string` + `maxLength > 120` / 有换行 | `textarea` |
 * | `type: number/integer` | `input-number` |
 * | `type: boolean` | `switch` |
 * | `type: array` + `items.enum` | `checkbox-group` |
 * | `type: array` 其它 | `json`（textarea 存 JSON，比瞎猜控件更诚实） |
 * | 无法判断 | `input` |
 */

import type { JsonSchema } from './jsonSchema'

/* 类型                                                                        */

/** 表单控件类型 */
export type FormComponent =
  | 'input'
  | 'textarea'
  | 'input-number'
  | 'switch'
  | 'select'
  | 'checkbox-group'
  | 'date-picker'
  | 'time-picker'
  | 'json'

/** 选项 */
export interface FormFieldOption {
  /** 下拉/单选展示的文字（enum 值转字符串） */
  label: string
  /** 选中后写入 model 的原始值（保留 enum 的数字/布尔类型） */
  value: unknown
}

/** 一条校验规则（Element Plus 认的形状） */
export interface FormFieldRule {
  /** 是否必填（由父级 `required` 数组决定） */
  required?: boolean
  /** 校验不通过时的提示文案（已按当前语言生成） */
  message: string
  /** 触发时机：输入框用 `blur`，选择类控件用 `change` */
  trigger?: 'blur' | 'change'
  /** 长度/数值下限，语义随 `type` 变化 */
  min?: number
  /** 长度/数值上限，语义随 `type` 变化 */
  max?: number
  /** 正则表达式字符串（来自 schema 的 `pattern`） */
  pattern?: string
  /** 校验的值类型，决定 Element Plus 用哪套内置规则 */
  type?: 'string' | 'number' | 'array' | 'email' | 'url'
}

/** 一个字段 */
export interface FormFieldConfig {
  /** 点路径（嵌套对象展开） */
  prop: string
  /** 显示名 */
  label: string
  /** 控件 */
  component: FormComponent
  /** 栅格宽度（24 制） */
  span: number
  /** 嵌套深度（0 = 顶层，用于缩进） */
  depth: number
  /** 是否必填 */
  required: boolean
  /** 初始值 */
  defaultValue: unknown
  /** 占位提示 */
  placeholder?: string
  /** 字段说明（schema description） */
  description?: string
  /** enum / array.enum 的选项 */
  options?: FormFieldOption[]
  /** 是否多选（checkbox-group） */
  multiple?: boolean
  /** 数值步长 */
  step?: number
  /** 日期时间选择器的 type */
  dateType?: 'date' | 'datetime' | 'daterange' | 'month'
  /** 校验规则 */
  rules: FormFieldRule[]
}

/** 整张表单的配置 */
export interface FormConfig {
  /** 栅格列数 */
  columns: number
  /** label 宽度 */
  labelWidth: string
  /** 字段 */
  fields: FormFieldConfig[]
  /** 初始 model */
  model: Record<string, unknown>
}

/**
 * 校验文案生成器。
 *
 * 生成出来的**配置会被用户直接拿去用**，所以文案必须跟当前界面语言一致；
 * 写死在生成器里就会出现「英文界面复制出来的是中文提示」。
 */
export interface FormMessages {
  /** 必填未填时的提示 */
  required: (label: string) => string
  /** 字符串长度不足 `count` 时的提示 */
  minLength: (label: string, count: number) => string
  /** 字符串长度超过 `count` 时的提示 */
  maxLength: (label: string, count: number) => string
  /** 邮箱格式不合法时的提示 */
  email: (label: string) => string
  /** URL 格式不合法时的提示 */
  url: (label: string) => string
  /** 正则 `pattern` 不匹配时的提示 */
  pattern: (label: string) => string
  /** 数组元素个数少于 `count` 时的提示 */
  minItems: (label: string, count: number) => string
  /** 数值小于下限 `value` 时的提示 */
  minimum: (label: string, value: number) => string
  /** 数值大于上限 `value` 时的提示 */
  maximum: (label: string, value: number) => string
}

/** 默认文案（英文，页面应传入本地化版本） */
export const DEFAULT_FORM_MESSAGES: FormMessages = {
  required: (label) => `${label} is required`,
  minLength: (label, count) => `${label} needs at least ${count} characters`,
  maxLength: (label, count) => `${label} allows at most ${count} characters`,
  email: (label) => `${label} is not a valid email`,
  url: (label) => `${label} is not a valid URL`,
  pattern: (label) => `${label} does not match the required format`,
  minItems: (label, count) => `${label} needs at least ${count} items`,
  minimum: (label, value) => `${label} must be at least ${value}`,
  maximum: (label, value) => `${label} must be at most ${value}`,
}

/** 生成选项 */
export interface SchemaToFormOptions {
  /** 栅格列数（1~3） */
  columns: number
  /** label 宽度 */
  labelWidth: string
  /** 是否生成 placeholder */
  withPlaceholder: boolean
  /** 文本域阈值（字符串 maxLength 超过它就用 textarea） */
  textareaThreshold: number
  /** 校验文案 */
  messages: FormMessages
}

/** 默认选项 */
export const DEFAULT_FORM_OPTIONS: SchemaToFormOptions = {
  columns: 2,
  labelWidth: '110px',
  withPlaceholder: true,
  textareaThreshold: 120,
  messages: DEFAULT_FORM_MESSAGES,
}

/** 生成结果 */
export interface SchemaToFormResult {
  /** 可直接喂给表单渲染器 / Element Plus 的配置 */
  config: FormConfig
  /** 生成过程中的提示（无法识别的类型、未解析的 $ref 等） */
  notes: string[]
}

/* 工具                                                                        */

/** 字段名 → 默认 label（`userName` → `User Name`） */
export function humanize(name: string): string {
  const spaced = name
    .replace(/([a-z0-9])([A-Z])/g, '$1 $2')
    .replace(/[_-]+/g, ' ')
    .trim()

  return spaced.length === 0 ? name : spaced.charAt(0).toUpperCase() + spaced.slice(1)
}

/** 取 schema 的类型（数组形式取第一个非 null） */
function typeOf(schema: JsonSchema): string {
  if (Array.isArray(schema.type)) {
    return schema.type.find((item) => item !== 'null') ?? 'string'
  }

  return schema.type ?? (schema.properties ? 'object' : schema.enum ? 'string' : 'unknown')
}

/** 解析 `$ref`（只支持 `#/definitions/X` 与 `#/$defs/X`） */
function resolveRef(root: JsonSchema, ref: string, depth = 0): JsonSchema | null {
  if (depth > 6 || !ref.startsWith('#/')) {
    return null
  }

  const segments = ref.slice(2).split('/')
  let cursor: unknown = root
  for (const segment of segments) {
    if (typeof cursor !== 'object' || cursor === null) {
      return null
    }

    cursor = (cursor as Record<string, unknown>)[segment]
  }

  return typeof cursor === 'object' && cursor !== null ? (cursor as JsonSchema) : null
}

/** 合并 $ref（把被引用 schema 展开） */
function deref(root: JsonSchema, schema: JsonSchema, depth = 0): JsonSchema {
  if (!schema.$ref) {
    return schema
  }

  const target = resolveRef(root, schema.$ref, depth)
  if (!target) {
    return schema
  }

  // allOf 里只有一个 $ref 时也按引用处理
  return deref(root, { ...target, ...(schema.description ? { description: schema.description } : {}) }, depth + 1)
}

/** 默认值 */
function defaultValueOf(schema: JsonSchema): unknown {
  if (schema.default !== undefined) {
    return schema.default
  }

  if (schema.const !== undefined) {
    return schema.const
  }

  if (schema.enum && schema.enum.length > 0) {
    return typeOf(schema) === 'array' ? [] : schema.enum[0]
  }

  const type = typeOf(schema)
  if (type === 'boolean') {
    return false
  }

  if (type === 'number' || type === 'integer') {
    return schema.minimum ?? 0
  }

  if (type === 'array') {
    return []
  }

  if (type === 'object') {
    return {}
  }

  return ''
}

/** 在 model 上按点路径写值 */
function setPath(model: Record<string, unknown>, path: string, value: unknown): void {
  const segments = path.split('.')
  let cursor: Record<string, unknown> = model
  for (let index = 0; index < segments.length - 1; index++) {
    const key = segments[index]
    const next = cursor[key]
    if (typeof next !== 'object' || next === null) {
      cursor[key] = {}
    }

    cursor = cursor[key] as Record<string, unknown>
  }

  cursor[segments[segments.length - 1]] = value
}

/* 主逻辑                                                                      */

/** 一条字段的选型结果 */
interface FieldShape {
  /** 选中的控件类型 */
  component: FormComponent
  /** enum / array.enum 展开出的候选值 */
  options?: FormFieldOption[]
  /** 是否多选（仅 checkbox-group 为 true） */
  multiple?: boolean
  /** 日期选择器的细分类型（date-picker 专用） */
  dateType?: 'date' | 'datetime'
}

/** 选控件 */
function chooseField(schema: JsonSchema, notes: string[], path: string): FieldShape {
  const type = typeOf(schema)

  if (type === 'boolean') {
    return { component: 'switch' }
  }

  if (type === 'number' || type === 'integer') {
    return { component: 'input-number' }
  }

  if (type === 'array') {
    const items = Array.isArray(schema.items) ? schema.items[0] : schema.items
    if (items?.enum && items.enum.length > 0) {
      return {
        component: 'checkbox-group',
        multiple: true,
        options: items.enum.map((value) => ({ label: String(value), value })),
      }
    }

    notes.push(`array:${path}`)
    return { component: 'json' }
  }

  if (type === 'object') {
    // 对象在上层已经被展开，走到这里说明是「自由结构」
    notes.push(`object:${path}`)
    return { component: 'json' }
  }

  if (schema.enum && schema.enum.length > 0) {
    return {
      component: 'select',
      options: schema.enum.map((value) => ({ label: String(value), value })),
    }
  }

  if (type === 'string') {
    const format = (schema as JsonSchema & { format?: string }).format
    if (format === 'date') {
      return { component: 'date-picker', dateType: 'date' }
    }

    if (format === 'date-time') {
      return { component: 'date-picker', dateType: 'datetime' }
    }

    if (format === 'time') {
      return { component: 'time-picker' }
    }

    if (schema.pattern) {
      return { component: 'input' }
    }
  }

  return { component: 'input' }
}

/** 生成校验规则 */
function buildRules(
  schema: JsonSchema,
  required: boolean,
  label: string,
  shape: FieldShape,
  messages: FormMessages,
): FormFieldRule[] {
  const rules: FormFieldRule[] = []

  if (required) {
    const trigger = shape.component === 'input' || shape.component === 'textarea' ? 'blur' : 'change'
    rules.push({
      required: true,
      message: messages.required(label),
      trigger,
    })
  }

  const type = typeOf(schema)
  if (type === 'string') {
    if (typeof schema.minLength === 'number') {
      rules.push({ min: schema.minLength, message: messages.minLength(label, schema.minLength), trigger: 'blur' })
    }

    if (typeof schema.maxLength === 'number') {
      rules.push({ max: schema.maxLength, message: messages.maxLength(label, schema.maxLength), trigger: 'blur' })
    }

    const format = (schema as JsonSchema & { format?: string }).format
    if (format === 'email') {
      rules.push({ type: 'email', message: messages.email(label), trigger: 'blur' })
    }

    if (format === 'uri' || format === 'url') {
      rules.push({ type: 'url', message: messages.url(label), trigger: 'blur' })
    }

    if (schema.pattern) {
      rules.push({ pattern: schema.pattern, message: messages.pattern(label), trigger: 'blur' })
    }
  }

  if (type === 'number' || type === 'integer') {
    if (typeof schema.minimum === 'number') {
      rules.push({ type: 'number', min: schema.minimum, message: messages.minimum(label, schema.minimum), trigger: 'change' })
    }

    if (typeof schema.maximum === 'number') {
      rules.push({ type: 'number', max: schema.maximum, message: messages.maximum(label, schema.maximum), trigger: 'change' })
    }
  }

  if (type === 'array' && typeof schema.minItems === 'number' && schema.minItems > 0) {
    rules.push({ type: 'array', min: schema.minItems, message: messages.minItems(label, schema.minItems), trigger: 'change' })
  }

  return rules
}

/** 递归展开一个 object schema */
function walkObject(
  root: JsonSchema,
  schema: JsonSchema,
  prefix: string,
  depth: number,
  requiredSet: Set<string>,
  options: SchemaToFormOptions,
  fields: FormFieldConfig[],
  notes: string[],
): void {
  const properties = schema.properties ?? {}
  for (const [name, raw] of Object.entries(properties)) {
    const prop = raw.$ref ? deref(root, raw) : raw
    const path = prefix.length === 0 ? name : `${prefix}.${name}`
    const required = requiredSet.has(name)
    const label = prop.title?.trim() || humanize(name)
    const type = typeOf(prop)

    if (type === 'object' && prop.properties && Object.keys(prop.properties).length > 0) {
      walkObject(root, prop, path, depth + 1, new Set(prop.required ?? []), options, fields, notes)
      continue
    }

    const shape = chooseField(prop, notes, path)
    const isWide = shape.component === 'textarea' || shape.component === 'json'
    const span = isWide ? 24 : Math.round(24 / Math.max(1, Math.min(3, options.columns)))
    const maxLength = typeof prop.maxLength === 'number' ? prop.maxLength : undefined

    let component = shape.component
    if (component === 'input' && (maxLength ?? 0) > options.textareaThreshold) {
      component = 'textarea'
    }

    fields.push({
      prop: path,
      label,
      component,
      span: isWide ? 24 : span,
      depth,
      required,
      defaultValue: defaultValueOf(prop),
      placeholder: options.withPlaceholder ? `请输入${label}` : undefined,
      description: prop.description,
      options: shape.options,
      multiple: shape.multiple,
      step: type === 'number' ? 0.01 : 1,
      dateType: shape.dateType,
      rules: buildRules(prop, required, label, shape, options.messages),
    })
  }
}

/**
 * 把 schema 转成表单配置。
 *
 * @param schema JSON Schema（draft-07 子集）
 * @param partial 选项
 * @returns 配置 + 提示
 */
export function schemaToForm(
  schema: JsonSchema,
  partial: Partial<SchemaToFormOptions> = {},
): SchemaToFormResult {
  const options: SchemaToFormOptions = { ...DEFAULT_FORM_OPTIONS, ...partial }
  const notes: string[] = []
  const fields: FormFieldConfig[] = []
  const model: Record<string, unknown> = {}

  const root = schema.$ref ? (resolveRef(schema, schema.$ref) ?? schema) : schema
  const effective = deref(root, root)

  if (typeOf(effective) !== 'object' || !effective.properties) {
    throw new Error('schema 根节点必须是带 properties 的 object')
  }

  walkObject(root, effective, '', 0, new Set(effective.required ?? []), options, fields, notes)

  for (const field of fields) {
    setPath(model, field.prop, field.defaultValue)
  }

  return {
    config: {
      columns: Math.max(1, Math.min(3, options.columns)),
      labelWidth: options.labelWidth,
      fields,
      model,
    },
    notes: Array.from(new Set(notes)),
  }
}

/**
 * 按配置重建 model（预览页「重置」用）。
 *
 * @param config 表单配置
 * @returns 新的 model
 */
export function buildModel(config: FormConfig): Record<string, unknown> {
  const model: Record<string, unknown> = {}
  for (const field of config.fields) {
    setPath(model, field.prop, structuredClone(field.defaultValue))
  }

  return model
}
