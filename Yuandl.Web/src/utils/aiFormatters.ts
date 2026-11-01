/**
 * AI 工具输出的结构化转换（方案 §5.2）。
 * 模型被要求**只输出一个 JSON 对象**（`response_format = json_object`），但现实里仍会出现
 * 三种偏差：包了 ```json 围栏、前后带一句解释、字段名大小写飘。所以这里的原则是：
 *
 *   1. **先宽松解析**（剥围栏 / 截取首个 `{` 到最后一个 `}`），失败就**降级为纯文本**；
 *   2. **字段逐个兜底**（缺字段给空值、类型不对的走默认），页面永远拿到同构的对象，
 *      不必在模板里到处写 `?.` 与 `Array.isArray`；
 *   3. **不猜语义**：模型没给的字段就留空，绝不用"看起来合理"的默认值填充 ——
 *      页面据此显示空态，比显示假数据安全。
 *
 * 🔴 解析失败不算错误：`structured = false` 时页面直接把 `raw` 显示出来并给出"未按结构返回"提示。
 *    用户至少能拿到内容；强行报错只会让人以为调用失败。
 */

/** AI 工具代号（与宿主 `AiToolKind` / `AiToolPrompts.TryParse` 逐字对应） */
export type AiToolKey = 'codeReview' | 'regex' | 'diagnose' | 'sqlOptimize' | 'explain'

/** 一次解析的通用结果：`structured=false` 表示只能展示原文 */
export interface AiParsed<T> {
  /** 是否成功按结构解析 */
  structured: boolean
  /** 规范化后的值（解析失败时字段全为空） */
  value: T
  /** 模型原始输出（页面降级展示 / 复制用） */
  raw: string
}

/** 代码审查：单条问题 */
export interface AiReviewIssue {
  /** `blocker` / `major` / `minor` / `nit`（非法值归一为 `minor`） */
  severity: string
  /** 一句话问题标题，列表项主文案 */
  title: string
  /** 文件:行号 或 函数名 */
  location: string
  /** 问题详情：复现条件、影响范围 */
  detail: string
  /** 修复建议的自然语言描述 */
  suggestion: string
  /** 可直接替换的补丁；空串表示无需补丁 */
  patch: string
}

/** 代码审查：规范化结果 */
export interface AiReviewValue {
  /** 整体结论（模型给的概述，可能为空） */
  summary: string
  /** 逐条问题；空数组表示未发现问题 */
  issues: AiReviewIssue[]
  /** 值得肯定的写法，卡片里以绿色列表展示 */
  positives: string[]
  /** 建议的后续动作（补充测试 / 上线前回归等） */
  nextSteps: string[]
}

/** 正则生成：一段解释 */
export interface AiRegexPart {
  /** 正则片段原文（如 `(?<year>\d{4})`） */
  part: string
  /** 该片段的作用说明 */
  meaning: string
}

/** 正则生成：一条用例 */
export interface AiRegexCase {
  /** 测试输入串 */
  input: string
  /** 应当匹配 / 不应当匹配 */
  shouldMatch: boolean
  /** 用例要验证的点 */
  note: string
}

/** 正则生成：规范化结果 */
export interface AiRegexValue {
  /** 不含首尾 `/` 的正则主体 */
  pattern: string
  /** 标志位，已过滤为合法的 `dgimsuvy` 子集 */
  flags: string
  /** `JavaScript` / `PCRE` / `.NET` */
  flavor: string
  /** 逐片段拆解，用于"逐段解释"表格 */
  explanation: AiRegexPart[]
  /** 正反用例，页面据此标注通过/失败 */
  cases: AiRegexCase[]
  /** 使用注意事项（回溯风险、边界条件等） */
  caveats: string[]
}

/** 报错诊断：一条根因候选 */
export interface AiDiagnoseCause {
  /** `high` / `medium` / `low`（非法值归一为 `medium`） */
  probability: string
  /** 根因候选的一句话标题 */
  title: string
  /** 判为该根因的推理依据 */
  reason: string
  /** 怎么验证 */
  verify: string
  /** 怎么修 */
  fix: string
}

/** 报错诊断：规范化结果 */
export interface AiDiagnoseValue {
  /** 对报错现象的整体判断 */
  summary: string
  /** 按可能性从高到低排列的根因候选 */
  causes: AiDiagnoseCause[]
  /** 建议的排查步骤 */
  nextSteps: string[]
  /** 可直接应用的修复补丁；空串表示无需/无法给出补丁 */
  patch: string
}

/** SQL 优化：一条问题 */
export interface AiSqlIssue {
  /** `high` / `medium` / `low`（非法值归一为 `medium`） */
  severity: string
  /** 问题标题，列表项主文案 */
  title: string
  /** 问题详情：为何慢、影响多少行 */
  detail: string
  /** 修改建议（改写方式、可加的条件等） */
  suggestion: string
}

/** SQL 优化：一条索引建议 */
export interface AiSqlIndex {
  /** 目标表名 */
  table: string
  /** 索引列，按查询条件顺序排列 */
  columns: string[]
  /** 索引类型，如 `BTREE`；模型没给时留空 */
  type: string
  /** 建该索引的理由（命中哪条查询/排序） */
  reason: string
}

/** SQL 优化：规范化结果 */
export interface AiSqlValue {
  /** 性能瓶颈的整体概述 */
  summary: string
  /** 逐条问题 */
  issues: AiSqlIssue[]
  /** 重写后的完整 SQL；空串表示"不建议重写" */
  rewrittenSql: string
  /** 建议新建的索引 */
  indexes: AiSqlIndex[]
  /** 改写可能引入的风险（语义变化、锁范围等） */
  risks: string[]
}

/** 代码解释：一个段落 */
export interface AiExplainSegment {
  /** 段落小节标题（如"初始化连接池"） */
  title: string
  /** 行号范围或关键语句 */
  lines: string
  /** 该段代码在做什么 */
  explanation: string
}

/** 代码解释：复杂度 */
export interface AiExplainComplexity {
  /** 时间复杂度，如 `O(n log n)` */
  time: string
  /** 空间复杂度，如 `O(n)` */
  space: string
  /** 补充说明（主导项、常数因子等） */
  note: string
}

/** 代码解释：规范化结果 */
export interface AiExplainValue {
  /** 代码整体用途概述 */
  summary: string
  /** 按代码顺序切分的讲解段落 */
  segments: AiExplainSegment[]
  /** 复杂度评估 */
  complexity: AiExplainComplexity
  /** 潜在风险/副作用提示 */
  risks: string[]
  /** 补全中文注释后的完整代码 */
  commentedCode: string
}

/** 代码审查的严重级别（按严重度降序，页面据此分组） */
export const REVIEW_SEVERITIES = ['blocker', 'major', 'minor', 'nit'] as const

/**
 * 把任意值当字符串取（`null` / 非字符串一律给空串）。
 * @param value 原始值
 */
function asText(value: unknown): string {
  if (typeof value === 'string') return value
  if (typeof value === 'number' || typeof value === 'boolean') return String(value)
  return ''
}

/**
 * 把任意值当对象取（数组 / 原始值一律给 `null`）。
 * @param value 原始值
 */
function asRecord(value: unknown): Record<string, unknown> | null {
  return value !== null && typeof value === 'object' && !Array.isArray(value)
    ? (value as Record<string, unknown>)
    : null
}

/**
 * 把任意值当对象数组取（过滤掉非对象项）。
 * @param value 原始值
 */
function asRecordArray(value: unknown): Record<string, unknown>[] {
  if (!Array.isArray(value)) return []
  return value.filter((item): item is Record<string, unknown> => asRecord(item) !== null)
}

/**
 * 把任意值当字符串数组取（过滤掉空串）。
 * @param value 原始值
 */
function asTextArray(value: unknown): string[] {
  if (!Array.isArray(value)) return []
  return value.map(asText).filter((item) => item.trim().length > 0)
}

/**
 * 从一组候选里挑一个合法值，否则用兜底值。
 * @param value 原始值
 * @param allowed 合法值集合
 * @param fallback 兜底值
 */
function pickEnum(value: unknown, allowed: readonly string[], fallback: string): string {
  const text = asText(value).trim().toLowerCase()
  return allowed.includes(text) ? text : fallback
}

/**
 * 宽松解析 JSON 对象。
 *
 * 处理三种实际会遇到的偏差：整段被 ```json 围栏包住、前后带说明文字、
 * 只有尾部被截断（流式取消）。最后一种解析必然失败，返回 `null` 让页面降级。
 * @param raw 模型原始输出
 */
function parseJsonLoose(raw: string): Record<string, unknown> | null {
  const text = raw.trim()
  if (!text) return null

  // ① 直接解析
  const direct = tryParse(text)
  if (direct) return direct

  // ② 剥 ``` 围栏
  const fenced = /```(?:json)?\s*([\s\S]*?)```/i.exec(text)
  if (fenced) {
    const inner = tryParse(fenced[1].trim())
    if (inner) return inner
  }

  // ③ 截取首个 { 到最后一个 } —— 兼容"好的，结果如下：{...}"
  const start = text.indexOf('{')
  const end = text.lastIndexOf('}')
  if (start >= 0 && end > start) {
    return tryParse(text.slice(start, end + 1))
  }

  return null
}

/**
 * 尝试把文本解析成 JSON 对象，失败返回 `null`（不抛异常）。
 * @param text 待解析文本
 */
function tryParse(text: string): Record<string, unknown> | null {
  try {
    return asRecord(JSON.parse(text))
  } catch {
    return null
  }
}

/**
 * 归一化代码审查结果。
 * @param raw 模型原始输出
 */
export function normalizeReview(raw: string): AiParsed<AiReviewValue> {
  const empty: AiReviewValue = { summary: '', issues: [], positives: [], nextSteps: [] }
  const parsed = parseJsonLoose(raw)
  if (!parsed) return { structured: false, value: empty, raw }

  const issues = asRecordArray(parsed.issues).map<AiReviewIssue>((item) => ({
    severity: pickEnum(item.severity, REVIEW_SEVERITIES, 'minor'),
    title: asText(item.title),
    location: asText(item.location),
    detail: asText(item.detail),
    suggestion: asText(item.suggestion),
    patch: asText(item.patch),
  }))

  return {
    structured: true,
    raw,
    value: {
      summary: asText(parsed.summary),
      issues,
      positives: asTextArray(parsed.positives),
      nextSteps: asTextArray(parsed.nextSteps),
    },
  }
}

/**
 * 归一化正则生成结果。
 * @param raw 模型原始输出
 */
export function normalizeRegex(raw: string): AiParsed<AiRegexValue> {
  const empty: AiRegexValue = {
    pattern: '',
    flags: '',
    flavor: '',
    explanation: [],
    cases: [],
    caveats: [],
  }
  const parsed = parseJsonLoose(raw)
  if (!parsed) return { structured: false, value: empty, raw }

  return {
    structured: true,
    raw,
    value: {
      pattern: asText(parsed.pattern),
      // 只保留合法的 JS 标志位，避免页面 new RegExp 时直接抛错
      flags: asText(parsed.flags).replace(/[^dgimsuvy]/g, ''),
      flavor: asText(parsed.flavor),
      explanation: asRecordArray(parsed.explanation).map<AiRegexPart>((item) => ({
        part: asText(item.part),
        meaning: asText(item.meaning),
      })),
      cases: asRecordArray(parsed.cases).map<AiRegexCase>((item) => ({
        input: asText(item.input),
        shouldMatch: item.shouldMatch === true,
        note: asText(item.note),
      })),
      caveats: asTextArray(parsed.caveats),
    },
  }
}

/**
 * 归一化报错诊断结果。
 * @param raw 模型原始输出
 */
export function normalizeDiagnose(raw: string): AiParsed<AiDiagnoseValue> {
  const empty: AiDiagnoseValue = { summary: '', causes: [], nextSteps: [], patch: '' }
  const parsed = parseJsonLoose(raw)
  if (!parsed) return { structured: false, value: empty, raw }

  const causes = asRecordArray(parsed.causes).map<AiDiagnoseCause>((item) => ({
    probability: pickEnum(item.probability, ['high', 'medium', 'low'], 'medium'),
    title: asText(item.title),
    reason: asText(item.reason),
    verify: asText(item.verify),
    fix: asText(item.fix),
  }))

  return {
    structured: true,
    raw,
    value: {
      summary: asText(parsed.summary),
      causes,
      nextSteps: asTextArray(parsed.nextSteps),
      patch: asText(parsed.patch),
    },
  }
}

/**
 * 归一化 SQL 优化结果。
 * @param raw 模型原始输出
 */
export function normalizeSql(raw: string): AiParsed<AiSqlValue> {
  const empty: AiSqlValue = {
    summary: '',
    issues: [],
    rewrittenSql: '',
    indexes: [],
    risks: [],
  }
  const parsed = parseJsonLoose(raw)
  if (!parsed) return { structured: false, value: empty, raw }

  return {
    structured: true,
    raw,
    value: {
      summary: asText(parsed.summary),
      issues: asRecordArray(parsed.issues).map<AiSqlIssue>((item) => ({
        severity: pickEnum(item.severity, ['high', 'medium', 'low'], 'medium'),
        title: asText(item.title),
        detail: asText(item.detail),
        suggestion: asText(item.suggestion),
      })),
      rewrittenSql: asText(parsed.rewrittenSql),
      indexes: asRecordArray(parsed.indexes).map<AiSqlIndex>((item) => ({
        table: asText(item.table),
        columns: asTextArray(item.columns),
        type: asText(item.type),
        reason: asText(item.reason),
      })),
      risks: asTextArray(parsed.risks),
    },
  }
}

/**
 * 归一化代码解释结果。
 * @param raw 模型原始输出
 */
export function normalizeExplain(raw: string): AiParsed<AiExplainValue> {
  const empty: AiExplainValue = {
    summary: '',
    segments: [],
    complexity: { time: '', space: '', note: '' },
    risks: [],
    commentedCode: '',
  }
  const parsed = parseJsonLoose(raw)
  if (!parsed) return { structured: false, value: empty, raw }

  const complexity = asRecord(parsed.complexity)
  return {
    structured: true,
    raw,
    value: {
      summary: asText(parsed.summary),
      segments: asRecordArray(parsed.segments).map<AiExplainSegment>((item) => ({
        title: asText(item.title),
        lines: asText(item.lines),
        explanation: asText(item.explanation),
      })),
      complexity: {
        time: asText(complexity?.time),
        space: asText(complexity?.space),
        note: asText(complexity?.note),
      },
      risks: asTextArray(parsed.risks),
      commentedCode: asText(parsed.commentedCode),
    },
  }
}

/**
 * 严重级别 → Element Plus 标签色。
 * @param severity 级别（`blocker` / `major` / `minor` / `nit` / `high` / `medium` / `low`）
 */
export function severityTagType(severity: string): 'danger' | 'warning' | 'info' | 'primary' {
  switch (severity) {
    case 'blocker':
    case 'high':
      return 'danger'
    case 'major':
    case 'medium':
      return 'warning'
    case 'nit':
      return 'primary'
    default:
      return 'info'
  }
}
