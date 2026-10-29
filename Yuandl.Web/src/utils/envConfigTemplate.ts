/**
 * `.env.*` / `env.d.ts` / `define` 片段生成器（#62）—— 纯函数，无宿主依赖。
 *
 * ## 三条硬规则
 * 1. **只有 `VITE_` 前缀的变量会被 Vite 注入前端**（`envPrefix` 默认值）。变量名漏了前缀，
 *    运行时就是 `undefined`，而且不报错 —— 这是本工具存在的唯一理由，所以校验直接拦死。
 * 2. **值里的换行一律拒绝**：`.env` 单行语法，换行会把后半段变成一条新变量（静默污染）。
 * 3. **生成物不带中文**：文件进用户仓库，注释头用中性英文。
 *
 * ## 注入方式
 * · `env`：写进 `.env.<环境>`，同时进 `env.d.ts` 类型声明；
 * · `define`：写进 `vite.config.ts` 的 `define` 段（构建期字面量替换），
 *   键必须是合法 JS 标识符，值统一 `JSON.stringify(...)` 包裹。
 */

/** 支持的环境 */
export type EnvName = 'development' | 'staging' | 'production'

/** 环境清单（顺序即页面列顺序） */
export const ENV_NAMES: EnvName[] = ['development', 'staging', 'production']

/** 变量注入方式 */
export type EnvInjectMode = 'env' | 'define'

/** 一条环境变量 */
export interface EnvVariable {
  /** 稳定标识（列表 key，生成时不用） */
  id: string
  /** 变量名 */
  key: string
  /** 主配置值（各环境未覆盖时使用） */
  value: string
  /** 各环境覆盖值 */
  overrides: Partial<Record<EnvName, string>>
  /** 生效环境 */
  envs: EnvName[]
  /** 注入方式 */
  mode: EnvInjectMode
}

/** 校验问题（页面负责翻译） */
export interface EnvVariableIssue {
  /**
   * 问题码：`emptyKey` / `missingPrefix` / `invalidKey` / `duplicateKey` /
   * `multiline` / `defineIdentifier` / `noEnv`
   */
  code: string
  /** 变量下标 */
  index: number
}

/** 默认变量：一条常见后端地址、一条标题 */
export function createDefaultEnvVariables(): EnvVariable[] {
  return [
    {
      id: 'env-1',
      key: 'VITE_API_BASE',
      value: 'http://localhost:8080',
      overrides: { production: 'https://api.example.com' },
      envs: ['development', 'staging', 'production'],
      mode: 'env',
    },
    {
      id: 'env-2',
      key: 'VITE_APP_TITLE',
      value: 'My App',
      overrides: {},
      envs: ['development', 'staging', 'production'],
      mode: 'env',
    },
  ]
}

/** 创建一条空变量 */
export function createEnvVariable(id: string): EnvVariable {
  return {
    id,
    key: '',
    value: '',
    overrides: {},
    envs: ['development', 'staging', 'production'],
    mode: 'env',
  }
}

/**
 * 校验全部变量。
 *
 * 返回值用于页面标红，不阻断预览 —— 用户往往边填边看效果，硬拦反而碍事；
 * 保存前再按「无 error」判断即可。
 */
export function validateEnvVariables(variables: EnvVariable[]): EnvVariableIssue[] {
  const issues: EnvVariableIssue[] = []
  const seen = new Map<string, number>()

  variables.forEach((variable, index) => {
    const key = variable.key.trim()

    if (!key) {
      issues.push({ code: 'emptyKey', index })
      return
    }

    if (variable.mode === 'define') {
      if (!/^[A-Za-z_$][A-Za-z0-9_$]*$/.test(key)) {
        issues.push({ code: 'defineIdentifier', index })
      }
    } else {
      if (!key.startsWith('VITE_')) {
        issues.push({ code: 'missingPrefix', index })
      }
      if (!/^[A-Z0-9_]+$/.test(key)) {
        issues.push({ code: 'invalidKey', index })
      }
    }

    const previous = seen.get(key)
    if (previous !== undefined) {
      issues.push({ code: 'duplicateKey', index })
    } else {
      seen.set(key, index)
    }

    const values = [variable.value, ...ENV_NAMES.map((env) => variable.overrides[env] ?? '')]
    if (values.some((text) => /[\r\n]/.test(text))) {
      issues.push({ code: 'multiline', index })
    }

    if (variable.envs.length === 0) {
      issues.push({ code: 'noEnv', index })
    }
  })

  return issues
}

/**
 * 取某环境下的实际值。
 *
 * 覆盖值为空串时回退到默认值 —— 表格里「留空」是最自然的表达方式，
 * 若把空串当成「该环境值就是空」，用户每新增一条变量都会意外清空旧环境。
 */
export function valueOf(variable: EnvVariable, env: EnvName): string {
  const override = variable.overrides[env]
  return override === undefined || override === '' ? variable.value : override
}

/**
 * 生成某个环境的 `.env.<env>` 全文。
 *
 * 只输出「生效环境包含该环境 + 注入方式为 env」的变量；`define` 类变量不进 `.env`。
 */
export function generateEnvFile(variables: EnvVariable[], env: EnvName): string {
  const lines: string[] = [`# .env.${env}`]
  let count = 0

  variables.forEach((variable) => {
    if (variable.mode !== 'env' || !variable.envs.includes(env)) {
      return
    }

    const key = variable.key.trim()
    if (!key) {
      return
    }

    lines.push(`${key}=${quoteEnvValue(valueOf(variable, env))}`)
    count += 1
  })

  // 一个变量都没有时给一行注释，避免生成空文件让人以为写盘失败
  if (count === 0) {
    lines.push('# (no variables)')
  }

  lines.push('')
  return lines.join('\n')
}

/**
 * 生成 `src/env.d.ts`。
 *
 * 用接口声明合并（`vite/client` 已声明 `ImportMetaEnv`）而不是 `declare global`：
 * 文件不加 `export`，保持全局脚本语义，这样已有的 `env.d.ts` 内容可以直接合并进来。
 */
export function generateEnvDts(variables: EnvVariable[]): string {
  const keys = variables
    .filter((variable) => variable.mode === 'env' && variable.key.trim() !== '')
    .map((variable) => variable.key.trim())

  // 去重保序：同名变量重复声明会让 TS 报 TS2717
  const unique: string[] = []
  keys.forEach((key) => {
    if (!unique.includes(key)) {
      unique.push(key)
    }
  })

  const lines: string[] = []
  lines.push('/// <reference types="vite/client" />')
  lines.push('')
  lines.push('interface ImportMetaEnv {')
  if (unique.length === 0) {
    lines.push('  // add VITE_ variables here')
  } else {
    unique.forEach((key) => {
      lines.push(`  readonly ${key}: string`)
    })
  }
  lines.push('}')
  lines.push('')
  lines.push('interface ImportMeta {')
  lines.push('  readonly env: ImportMetaEnv')
  lines.push('}')
  lines.push('')

  return lines.join('\n')
}

/**
 * 生成可直接粘进 `vite.config.ts` 的 `define` 片段。
 *
 * 值统一 `JSON.stringify(...)`：字符串不会被当成表达式，含引号也安全。
 * 没有 `define` 类变量时返回提示注释，而不是空串 —— 空串粘进去会破坏配置。
 */
export function generateDefineSnippet(variables: EnvVariable[]): string {
  const targets = variables.filter(
    (variable) => variable.mode === 'define' && variable.key.trim() !== '',
  )

  if (targets.length === 0) {
    return '// no define entries\n'
  }

  const lines: string[] = ['define: {']
  targets.forEach((variable) => {
    const key = variable.key.trim()
    lines.push(`  ${key}: JSON.stringify('${escapeSingleQuoted(variable.value)}'),`)
  })
  lines.push('},')
  lines.push('')

  return lines.join('\n')
}

/**
 * 给 `.env` 的值加引号。
 *
 * 只有「会被 dotenv 误解析」的值才加：含空白、`#`、引号、等号。
 * 加引号时转义内部的 `"` 与 `\`，其余原样保留（URL 里的 `:` `/` 不需要转义）。
 */
export function quoteEnvValue(value: string): string {
  if (value === '') {
    return ''
  }

  if (!/[\s#"'=\\]/.test(value)) {
    return value
  }

  return `"${value.replace(/\\/g, '\\\\').replace(/"/g, '\\"')}"`
}

/** 转义单引号字符串（`define` 片段用单引号包裹，避免与 JSON 双引号打架） */
function escapeSingleQuoted(value: string): string {
  return value.replace(/\\/g, '\\\\').replace(/'/g, "\\'").replace(/[\r\n]/g, ' ')
}
