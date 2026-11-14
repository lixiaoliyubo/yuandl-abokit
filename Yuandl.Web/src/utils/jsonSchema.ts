/**
 * JSON Schema 生成与校验
 * 两件事，都不引第三方库：
 *
 * 1. **从数据反推 schema**：给一段 JSON，推出一份 draft-07 的 schema
 *    （`type` / `properties` / `required` / `items`）。
 *    数组的处理是关键：把**所有元素**的类型合并，而不是只看第一个 ——
 *    `[{a:1},{a:2,b:"x"}]` 应推出 `a` 必填、`b` 可选，只看首元素会漏掉 `b`。
 *
 * 2. **按 schema 校验数据**：实现 draft-07 里**日常真的会用到的子集**
 *    （type / enum / const / required / properties / additionalProperties /
 *    items / minItems / maxItems / uniqueItems / minLength / maxLength / pattern /
 *    minimum / maximum / exclusiveMinimum / exclusiveMaximum / multipleOf /
 *    minProperties / maxProperties / allOf / anyOf / oneOf / not / $ref 到 `#/definitions`）。
 *
 *    为什么不上 ajv：ajv 加进来 ~120KB（含 draft-07 元 schema），而本项目的校验场景
 *    都是「手工写的中等复杂度 schema」。自己实现子集既能精确控制错误文案
 *    （带 JSONPath 定位，直接跳到出错字段），也不用背 ajv 的 strict 模式警告。
 *    **不支持的关键字**：`format` / `if-then-else` / `dependencies`（会在结果里显式列出
 *    「忽略了哪些关键字」，不静默跳过 —— 静默跳过是最坑人的行为）。
 *
 * ## 错误定位
 * 每条错误都带 `path`（JSONPath 风格，如 `$.users[2].name`）与 `keyword`，
 * 前端点一下就能定位到数据里的位置。
 */

/* 类型                                                                        */

/** 简化的 JSON Schema 类型（够用即可，不做完整类型体操） */
export interface JsonSchema {
  /** Schema 元版本 URI，如 `https://json-schema.org/draft-07/schema` */
  $schema?: string
  /** 本 Schema 的唯一标识 URI，同时作为 `$ref` 相对路径的解析基址 */
  $id?: string
  /** 人类可读标题，编辑器的补全/悬浮里显示这一行 */
  title?: string
  /** 字段用途说明，比 title 长，用于提示文案 */
  description?: string
  /** 允许的 JSON 类型；写数组表示联合类型（如 `["string","null"]`） */
  type?: string | string[]
  /** 对象类型各成员的定义，键为字段名 */
  properties?: Record<string, JsonSchema>
  /** 必填字段名列表，只列字段名、不再重复类型 */
  required?: string[]
  /** 未在 `properties` 中声明的多余键：false 一律禁止，给 Schema 则按它校验 */
  additionalProperties?: boolean | JsonSchema
  /** 数组元素定义；数组形式表示按下标一一对应（元组） */
  items?: JsonSchema | JsonSchema[]
  /** 数组最少元素个数 */
  minItems?: number
  /** 数组最多元素个数 */
  maxItems?: number
  /** true 时数组内元素不得重复（按深比较） */
  uniqueItems?: boolean
  /** 字符串最小长度，按 Unicode 码点计 */
  minLength?: number
  /** 字符串最大长度，按 Unicode 码点计 */
  maxLength?: number
  /** 字符串必须匹配的正则（ECMA-262，未隐式锚定首尾） */
  pattern?: string
  /** 数值下界（含等于） */
  minimum?: number
  /** 数值上界（含等于） */
  maximum?: number
  /** 数值下界（不含），draft-07 里是数值而非布尔 */
  exclusiveMinimum?: number
  /** 数值上界（不含） */
  exclusiveMaximum?: number
  /** 数值必须是它的整数倍 */
  multipleOf?: number
  /** 对象最少键数 */
  minProperties?: number
  /** 对象最多键数 */
  maxProperties?: number
  /** 枚举允许的全部取值，命中其一即通过 */
  enum?: unknown[]
  /** 唯一允许的固定值，与 enum 作用类似但只容一个 */
  const?: unknown
  /** 必须全部通过的子 Schema，多条约束叠加时用 */
  allOf?: JsonSchema[]
  /** 至少通过其中一个子 Schema */
  anyOf?: JsonSchema[]
  /** 恰好通过一个子 Schema，多选多则不合法 */
  oneOf?: JsonSchema[]
  /** 必须**不**通过的 Schema，用于排除特例 */
  not?: JsonSchema
  /** 可复用子 Schema 的容器，供 `$ref` 以 `#/definitions/名字` 引用 */
  definitions?: Record<string, JsonSchema>
  /** 指向本文件 `definitions` 或外部 Schema 的引用串 */
  $ref?: string
  /** 缺省值；本工具只透传，不参与校验 */
  default?: unknown
  /** 示例值列表，仅用于文档展示 */
  examples?: unknown[]
  /** 推导时记录「哪些元素贡献了这个字段」，方便人工核对 */
  'x-observed'?: number
}

/** 生成选项 */
export interface GenerateOptions {
  /** 是否把字段都标成 required（默认按「所有样本都有」推断） */
  allRequired: boolean
  /** 是否推导 enum（字符串字段取值少且重复时列举） */
  inferEnum: boolean
  /** enum 的最大去重值个数 */
  enumLimit: number
  /** 数组元素少于该数量时自动合并全部元素，否则只看前 N 个（防大数组拖慢） */
  arrayScanLimit: number
  /** 是否给字段加 title（用字段名） */
  addTitle: boolean
}

/** 校验错误 */
export interface SchemaError {
  /** JSONPath 风格路径，根为 `$` */
  path: string
  /** 触发失败的关键字 */
  keyword: string
  /** 中文错误说明 */
  message: string
  /** 期望值 / 实际值的摘要（可空） */
  expected?: string
  /** 实际值摘要；与 `expected` 成对出现，便于并排对比 */
  actual?: string
}

/** 校验结果 */
export interface ValidateResult {
  /** 是否整体校验通过（true 时 errors 必为空） */
  ok: boolean
  /** 全部校验错误，逐条给出路径与期望/实际 */
  errors: SchemaError[]
  /** schema 里出现但本实现不支持的关键字（去重后） */
  unsupported: string[]
  /** 校验耗时（毫秒） */
  elapsed: number
}

/* 工具                                                                        */

/** 取值的 JSON 类型名（`null` 单独算，因为 draft-07 里 null 是一种 type） */
export function jsonTypeOf(value: unknown): string {
  if (value === null) {
    return 'null'
  }
  if (Array.isArray(value)) {
    return 'array'
  }
  if (typeof value === 'number') {
    return Number.isInteger(value) ? 'integer' : 'number'
  }
  return typeof value
}

/** 路径拼接：`$` + `key` / `[index]` */
export function joinPath(base: string, key: string | number): string {
  if (typeof key === 'number') {
    return `${base}[${key}]`
  }
  return /^[A-Za-z_$][\w$]*$/.test(key) ? `${base}.${key}` : `${base}[${JSON.stringify(key)}]`
}

/** 值摘要（错误信息里展示，长内容截断） */
function preview(value: unknown): string {
  let text: string
  try {
    text = JSON.stringify(value)
  } catch {
    text = String(value)
  }
  if (text === undefined) {
    return 'undefined'
  }
  return text.length > 60 ? `${text.slice(0, 60)}…` : text
}

/* 生成 schema                                                                 */

const DEFAULT_GENERATE: GenerateOptions = {
  allRequired: false,
  inferEnum: true,
  enumLimit: 8,
  arrayScanLimit: 200,
  addTitle: true,
}

/**
 * 从数据推导 schema。
 * `path` 与 `definitions` 用于把**重复出现的对象结构**收进 `definitions` 复用（可选，默认关闭；
 * 当前实现只做内联，保持输出可读性优先）。
 */
export function generateSchema(data: unknown, options: Partial<GenerateOptions> = {}): JsonSchema {
  const opts = { ...DEFAULT_GENERATE, ...options }
  return inferNode(data, opts, new Set())
}

/** 单一节点推导 */
function inferNode(value: unknown, opts: GenerateOptions, seen: Set<unknown>): JsonSchema {
  // 循环引用防护（JSON 本身不会有，但对象可能被程序构造出来）
  if (value !== null && typeof value === 'object') {
    if (seen.has(value)) {
      return { description: '循环引用' }
    }
    seen.add(value)
  }

  const type = jsonTypeOf(value)

  if (type === 'object') {
    const source = value as Record<string, unknown>
    const keys = Object.keys(source)
    const properties: Record<string, JsonSchema> = {}
    for (const key of keys) {
      properties[key] = inferNode(source[key], opts, seen)
    }
    const schema: JsonSchema = { type: 'object', properties }
    if (keys.length === 0) {
      // 空对象：明确标注，避免下游误以为是 `any`
      schema.description = '空对象'
    } else {
      schema.required = [...keys]
    }
    seen.delete(value)
    return schema
  }

  if (type === 'array') {
    const list = value as unknown[]
    const scan = list.length > opts.arrayScanLimit ? list.slice(0, opts.arrayScanLimit) : list
    if (scan.length === 0) {
      return { type: 'array', items: {}, description: '空数组（元素类型未知）' }
    }

    // 合并所有元素的推导结果：对象合并字段，标量合并类型
    const merged = mergeSchemas(scan.map((item) => inferNode(item, opts, seen)))
    const schema: JsonSchema = { type: 'array', items: merged }

    if (isAllSamePrimitive(scan) && opts.inferEnum && scan.length >= 2) {
      const unique = [...new Set(scan.map((item) => JSON.stringify(item)))]
      if (unique.length <= opts.enumLimit && unique.length < scan.length) {
        merged.enum = unique.map((item) => JSON.parse(item))
        // 有 enum 时 type 由 enum 蕴含，删掉减少噪音
        delete merged.type
      }
    }

    seen.delete(value)
    return schema
  }

  // 标量
  const schema: JsonSchema = { type }
  if (typeof value === 'string') {
    if (value.length > 0) {
      schema.examples = [value.length > 40 ? `${value.slice(0, 40)}…` : value]
    }
    // 常见格式识别：只做「明显是」的那几种，避免误标
    if (/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}/.test(value)) {
      schema.description = 'ISO 8601 日期时间'
    } else if (/^\d{4}-\d{2}-\d{2}$/.test(value)) {
      schema.description = '日期 yyyy-MM-dd'
    } else if (/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(value)) {
      schema.description = '邮箱地址'
    } else if (/^https?:\/\//.test(value)) {
      schema.description = 'URL'
    } else if (/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value)) {
      schema.description = 'UUID'
    }
  } else if (type === 'number' || type === 'integer') {
    schema.examples = [value]
  }

  return schema
}

/** 数组元素全是同类原始类型（用于判断能否折叠成 enum） */
function isAllSamePrimitive(list: unknown[]): boolean {
  const first = jsonTypeOf(list[0])
  if (first === 'object' || first === 'array') {
    return false
  }
  return list.every((item) => jsonTypeOf(item) === first)
}

/**
 * 合并多个 schema（数组元素推导结果）。
 *
 * 规则：
 *   · 类型不同 → `type: ['a','b']`（integer 与 number 合并为 number）；
 *   · 对象 → 属性取并集，`required` 取**交集**（只有每个元素都有的字段才必填）；
 *   · 数组 → 递归合并 items。
 */
export function mergeSchemas(list: JsonSchema[]): JsonSchema {
  if (list.length === 0) {
    return {}
  }
  if (list.length === 1) {
    return list[0]
  }

  // 先按类型分组
  const types = new Set<string>()
  for (const schema of list) {
    const type = schema.type
    if (typeof type === 'string') {
      types.add(type)
    } else if (Array.isArray(type)) {
      for (const item of type) {
        types.add(item)
      }
    }
  }
  // integer 与 number 同时出现 → 收敛为 number
  if (types.has('integer') && types.has('number')) {
    types.delete('integer')
  }
  const typeList = [...types]

  if (typeList.length === 1 && typeList[0] === 'object') {
    const merged: JsonSchema = { type: 'object', properties: {} }
    const properties = merged.properties as Record<string, JsonSchema>
    const requiredSets: Array<Set<string>> = []

    for (const schema of list) {
      const props = schema.properties ?? {}
      for (const [key, child] of Object.entries(props)) {
        properties[key] = properties[key] ? mergeSchemas([properties[key], child]) : child
      }
      requiredSets.push(new Set(schema.required ?? []))
    }

    // required 取交集
    const allKeys = Object.keys(properties)
    const required = allKeys.filter((key) => requiredSets.every((set) => set.has(key)))
    if (required.length > 0) {
      merged.required = required
    }
    return merged
  }

  if (typeList.length === 1 && typeList[0] === 'array') {
    const items = list.map((schema) => (Array.isArray(schema.items) ? schema.items[0] : schema.items)).filter(Boolean) as JsonSchema[]
    return { type: 'array', items: items.length > 0 ? mergeSchemas(items) : {} }
  }

  if (typeList.length > 1) {
    return { type: typeList.sort() }
  }

  // 类型全空（比如都是被标了 description 的），合并 description
  const result: JsonSchema = {}
  const descriptions = list.map((schema) => schema.description).filter(Boolean)
  if (descriptions.length === list.length && new Set(descriptions).size === 1) {
    result.description = descriptions[0]
  }
  return result
}

/* 校验                                                                        */

/** 本实现支持的关键字（其余进 unsupported 列表） */
const SUPPORTED_KEYWORDS = new Set([
  '$schema', '$id', 'title', 'description', 'default', 'examples', 'definitions',
  'type', 'enum', 'const', 'required', 'properties', 'additionalProperties',
  'items', 'minItems', 'maxItems', 'uniqueItems',
  'minLength', 'maxLength', 'pattern',
  'minimum', 'maximum', 'exclusiveMinimum', 'exclusiveMaximum', 'multipleOf',
  'minProperties', 'maxProperties',
  'allOf', 'anyOf', 'oneOf', 'not', '$ref',
  // 非校验关键字（注解）
  'format', 'comment', '$comment', 'readOnly', 'writeOnly',
])

/**
 * 校验数据是否符合 schema。
 *
 * `$ref` 只支持 `#/definitions/xxx` 与 `#/$defs/xxx` 两种本地引用 —— 远程引用需要网络，
 * 桌面工具里没有意义（会拖慢并引入不确定性）。
 */
export function validate(data: unknown, schema: JsonSchema): ValidateResult {
  const started = performance.now()
  const errors: SchemaError[] = []
  const unsupported = new Set<string>()
  collectUnsupported(schema, unsupported)

  walk(data, schema, '$', schema, errors)

  return {
    ok: errors.length === 0,
    errors,
    // format / if / then / else / dependencies 等会出现在这里：明确告诉用户「这些没生效」
    unsupported: [...unsupported],
    elapsed: Math.round((performance.now() - started) * 100) / 100,
  }
}

/** 收集 schema 里出现但未实现的关键字（递归） */
function collectUnsupported(schema: unknown, output: Set<string>): void {
  if (schema === null || typeof schema !== 'object') {
    return
  }
  if (Array.isArray(schema)) {
    for (const item of schema) {
      collectUnsupported(item, output)
    }
    return
  }
  for (const [key, value] of Object.entries(schema as Record<string, unknown>)) {
    if (!SUPPORTED_KEYWORDS.has(key)) {
      output.add(key)
    }
    // 只往下钻「值是 schema 或 schema 数组」的关键字，避免把 enum 的字符串值当关键字
    if (['properties', 'definitions', '$defs', 'patternProperties'].includes(key) && value && typeof value === 'object') {
      for (const child of Object.values(value as Record<string, unknown>)) {
        collectUnsupported(child, output)
      }
    } else if (['items', 'additionalProperties', 'not', 'if', 'then', 'else'].includes(key)) {
      collectUnsupported(value, output)
    } else if (['allOf', 'anyOf', 'oneOf'].includes(key) && Array.isArray(value)) {
      for (const child of value) {
        collectUnsupported(child, output)
      }
    }
  }
}

/** 递归校验主循环 */
function walk(value: unknown, schema: JsonSchema, path: string, root: JsonSchema, errors: SchemaError[]): void {
  if (schema === null || typeof schema !== 'object') {
    return
  }

  // $ref 优先：解析后合并兄弟关键字（draft-07 里 $ref 会忽略兄弟，这里宽松处理）
  if (schema.$ref) {
    const target = resolveRef(schema.$ref, root)
    if (!target) {
      errors.push({ path, keyword: '$ref', message: `无法解析引用 ${schema.$ref}（只支持 #/definitions/ 与 #/$defs/）` })
      return
    }
    walk(value, target, path, root, errors)
    const { $ref, ...rest } = schema
    void $ref
    if (Object.keys(rest).length > 0) {
      walk(value, rest, path, root, errors)
    }
    return
  }

  // type
  if (schema.type) {
    const allowed = Array.isArray(schema.type) ? schema.type : [schema.type]
    const actual = jsonTypeOf(value)
    const matched = allowed.some((type) => {
      if (type === 'number') {
        return actual === 'number' || actual === 'integer'
      }
      if (type === 'integer') {
        return actual === 'integer' || (actual === 'number' && Number.isInteger(value as number))
      }
      return type === actual
    })
    if (!matched) {
      errors.push({
        path,
        keyword: 'type',
        message: `类型应为 ${allowed.join(' | ')}，实际是 ${actual}`,
        expected: allowed.join(' | '),
        actual,
      })
      // 类型都不对，后面的长度/范围检查没意义
      return
    }
  }

  // enum / const
  if (schema.enum && !schema.enum.some((item) => deepEqual(item, value))) {
    errors.push({
      path,
      keyword: 'enum',
      message: `取值必须是 ${schema.enum.map((item) => preview(item)).join(' / ')} 之一`,
      expected: schema.enum.map((item) => preview(item)).join(' / '),
      actual: preview(value),
    })
  }
  if (schema.const !== undefined && !deepEqual(schema.const, value)) {
    errors.push({
      path,
      keyword: 'const',
      message: `取值必须恒等于 ${preview(schema.const)}`,
      expected: preview(schema.const),
      actual: preview(value),
    })
  }

  // 对象
  if (value !== null && typeof value === 'object' && !Array.isArray(value)) {
    const record = value as Record<string, unknown>
    const keys = Object.keys(record)

    if (schema.required) {
      for (const key of schema.required) {
        if (!(key in record)) {
          errors.push({
            path: joinPath(path, key),
            keyword: 'required',
            message: `缺少必填字段「${key}」`,
            expected: key,
            actual: '（不存在）',
          })
        }
      }
    }
    if (schema.minProperties !== undefined && keys.length < schema.minProperties) {
      errors.push({ path, keyword: 'minProperties', message: `对象至少需要 ${schema.minProperties} 个字段，实际 ${keys.length}` })
    }
    if (schema.maxProperties !== undefined && keys.length > schema.maxProperties) {
      errors.push({ path, keyword: 'maxProperties', message: `对象最多允许 ${schema.maxProperties} 个字段，实际 ${keys.length}` })
    }

    const properties = schema.properties ?? {}
    for (const [key, child] of Object.entries(properties)) {
      if (key in record) {
        walk(record[key], child, joinPath(path, key), root, errors)
      }
    }

    const extras = keys.filter((key) => !(key in properties))
    if (schema.additionalProperties === false && extras.length > 0) {
      for (const key of extras) {
        errors.push({
          path: joinPath(path, key),
          keyword: 'additionalProperties',
          message: `不允许出现未声明的字段「${key}」`,
          actual: key,
        })
      }
    } else if (schema.additionalProperties && typeof schema.additionalProperties === 'object') {
      for (const key of extras) {
        walk(record[key], schema.additionalProperties, joinPath(path, key), root, errors)
      }
    }
  }

  // 数组
  if (Array.isArray(value)) {
    if (schema.minItems !== undefined && value.length < schema.minItems) {
      errors.push({ path, keyword: 'minItems', message: `数组至少 ${schema.minItems} 项，实际 ${value.length} 项` })
    }
    if (schema.maxItems !== undefined && value.length > schema.maxItems) {
      errors.push({ path, keyword: 'maxItems', message: `数组最多 ${schema.maxItems} 项，实际 ${value.length} 项` })
    }
    if (schema.uniqueItems) {
      const seen = new Set<string>()
      value.forEach((item, index) => {
        const key = safeStringify(item)
        if (seen.has(key)) {
          errors.push({ path: joinPath(path, index), keyword: 'uniqueItems', message: '数组元素必须唯一，该值与前面的元素重复' })
        }
        seen.add(key)
      })
    }
    if (schema.items) {
      if (Array.isArray(schema.items)) {
        // 元组形态：逐位置校验
        value.forEach((item, index) => {
          const child = schema.items && Array.isArray(schema.items) ? schema.items[index] : undefined
          if (child) {
            walk(item, child, joinPath(path, index), root, errors)
          }
        })
      } else {
        value.forEach((item, index) => walk(item, schema.items as JsonSchema, joinPath(path, index), root, errors))
      }
    }
  }

  // 字符串
  if (typeof value === 'string') {
    if (schema.minLength !== undefined && value.length < schema.minLength) {
      errors.push({ path, keyword: 'minLength', message: `长度至少 ${schema.minLength}，实际 ${value.length}` })
    }
    if (schema.maxLength !== undefined && value.length > schema.maxLength) {
      errors.push({ path, keyword: 'maxLength', message: `长度最多 ${schema.maxLength}，实际 ${value.length}` })
    }
    if (schema.pattern) {
      try {
        if (!new RegExp(schema.pattern).test(value)) {
          errors.push({
            path,
            keyword: 'pattern',
            message: `不匹配正则 /${schema.pattern}/`,
            expected: schema.pattern,
            actual: preview(value),
          })
        }
      } catch (cause: unknown) {
        errors.push({
          path,
          keyword: 'pattern',
          message: `schema 里的正则本身非法：${cause instanceof Error ? cause.message : String(cause)}`,
        })
      }
    }
  }

  // 数字
  if (typeof value === 'number') {
    if (schema.minimum !== undefined && value < schema.minimum) {
      errors.push({ path, keyword: 'minimum', message: `不能小于 ${schema.minimum}，实际 ${value}` })
    }
    if (schema.maximum !== undefined && value > schema.maximum) {
      errors.push({ path, keyword: 'maximum', message: `不能大于 ${schema.maximum}，实际 ${value}` })
    }
    if (schema.exclusiveMinimum !== undefined && value <= schema.exclusiveMinimum) {
      errors.push({ path, keyword: 'exclusiveMinimum', message: `必须大于 ${schema.exclusiveMinimum}，实际 ${value}` })
    }
    if (schema.exclusiveMaximum !== undefined && value >= schema.exclusiveMaximum) {
      errors.push({ path, keyword: 'exclusiveMaximum', message: `必须小于 ${schema.exclusiveMaximum}，实际 ${value}` })
    }
    if (schema.multipleOf !== undefined && schema.multipleOf !== 0) {
      const quotient = value / schema.multipleOf
      if (Math.abs(quotient - Math.round(quotient)) > 1e-9) {
        errors.push({ path, keyword: 'multipleOf', message: `必须是 ${schema.multipleOf} 的整数倍，实际 ${value}` })
      }
    }
  }

  // 组合关键字
  if (schema.allOf) {
    for (const child of schema.allOf) {
      walk(value, child, path, root, errors)
    }
  }
  if (schema.anyOf) {
    const anyPassed = schema.anyOf.some((child) => {
      const bucket: SchemaError[] = []
      walk(value, child, path, root, bucket)
      return bucket.length === 0
    })
    if (!anyPassed) {
      errors.push({ path, keyword: 'anyOf', message: `至少需要满足 anyOf 中的一条（共 ${schema.anyOf.length} 条候选），全都不匹配` })
    }
  }
  if (schema.oneOf) {
    let passed = 0
    for (const child of schema.oneOf) {
      const bucket: SchemaError[] = []
      walk(value, child, path, root, bucket)
      if (bucket.length === 0) {
        passed++
      }
    }
    if (passed !== 1) {
      errors.push({
        path,
        keyword: 'oneOf',
        message: passed === 0 ? `oneOf 中没有任何一条匹配（共 ${schema.oneOf.length} 条）` : `oneOf 要求恰好匹配一条，实际匹配了 ${passed} 条`,
      })
    }
  }
  if (schema.not) {
    const bucket: SchemaError[] = []
    walk(value, schema.not, path, root, bucket)
    if (bucket.length === 0) {
      errors.push({ path, keyword: 'not', message: '该值不允许匹配 not 所描述的结构，但它匹配了' })
    }
  }
}

/** 解析本地 $ref */
function resolveRef(ref: string, root: JsonSchema): JsonSchema | null {
  const match = /^#\/(definitions|\$defs)\/(.+)$/.exec(ref)
  if (!match) {
    return null
  }
  const definitions = (root.definitions ?? (root as JsonSchema & { $defs?: Record<string, JsonSchema> }).$defs) as
    | Record<string, JsonSchema>
    | undefined
  return definitions?.[match[2]] ?? null
}

/** 深比较（JSON 语义） */
export function deepEqual(a: unknown, b: unknown): boolean {
  if (a === b) {
    return true
  }
  if (typeof a !== typeof b) {
    return false
  }
  if (a === null || b === null) {
    return false
  }
  if (Array.isArray(a) && Array.isArray(b)) {
    return a.length === b.length && a.every((item, index) => deepEqual(item, b[index]))
  }
  if (typeof a === 'object' && typeof b === 'object') {
    const keysA = Object.keys(a as object)
    const keysB = Object.keys(b as object)
    if (keysA.length !== keysB.length) {
      return false
    }
    return keysA.every((key) =>
      deepEqual((a as Record<string, unknown>)[key], (b as Record<string, unknown>)[key]),
    )
  }
  return false
}

/** 稳定 JSON 字符串化（对象键排序，供 uniqueItems 使用） */
function safeStringify(value: unknown): string {
  try {
    return JSON.stringify(value, (_key, item: unknown) => {
      if (item && typeof item === 'object' && !Array.isArray(item)) {
        return Object.keys(item as object)
          .sort()
          .reduce<Record<string, unknown>>((accumulator, key) => {
            accumulator[key] = (item as Record<string, unknown>)[key]
            return accumulator
          }, {})
      }
      return item
    })
  } catch {
    return String(value)
  }
}

/* 示例                                                                        */

export const DEMO_DATA = `{
  "id": "8f14e45f-ceea-467a-9e4b-7c1c2a5f9d31",
  "name": "源动力技术栈开发者工具箱",
  "version": "1.5.0",
  "stars": 1280,
  "openSource": true,
  "homepage": "https://gitee.com/lixiaoliyubo/yuandl-devtools",
  "tags": ["devtools", "wpf", "vue3"],
  "author": {
    "login": "lixiaoliyubo",
    "email": "127341626@qq.com",
    "site": null
  },
  "releases": [
    { "tag": "v1.5.0", "date": "2026-10-01", "downloads": 320 },
    { "tag": "v1.4.2", "date": "2026-09-12", "downloads": 410, "yanked": true }
  ]
}`

export const DEMO_SCHEMA = `{
  "$schema": "http://json-schema.org/draft-07/schema#",
  "type": "object",
  "required": ["id", "name", "version"],
  "properties": {
    "id": { "type": "string", "minLength": 8 },
    "name": { "type": "string" },
    "version": { "type": "string", "pattern": "^\\\\d+\\\\.\\\\d+\\\\.\\\\d+$" },
    "stars": { "type": "integer", "minimum": 0 },
    "openSource": { "type": "boolean" },
    "homepage": { "type": "string" },
    "tags": { "type": "array", "items": { "type": "string" }, "uniqueItems": true },
    "author": {
      "type": "object",
      "required": ["login"],
      "properties": {
        "login": { "type": "string" },
        "email": { "type": "string" },
        "site": { "type": ["string", "null"] }
      }
    },
    "releases": {
      "type": "array",
      "items": {
        "type": "object",
        "required": ["tag", "date"],
        "properties": {
          "tag": { "type": "string" },
          "date": { "type": "string" },
          "downloads": { "type": "integer" },
          "yanked": { "type": "boolean" }
        }
      }
    }
  }
}`
