/**
 * .gitignore / .env 模板生成器
 * ----------------------------------------------------------------------------
 * 纯数据 + 纯函数，不碰系统边界。
 *
 * 两个生成器共用一套「分类 → 条目」结构：
 *   · `.gitignore`：按技术栈勾选，输出合并去重（保持勾选顺序）的规则清单；
 *   · `.env`：按服务勾选，输出「KEY=VALUE」模板，含注释与分组。
 *
 * 设计取向：宁可给**够用且能跑**的模板，不追求穷尽 —— 用户拿到后总要手改几行。
 */

/* -------------------------------------------------------------------------- */
/* .gitignore                                                                  */
/* -------------------------------------------------------------------------- */

export interface IgnoreEntry {
  /** 规则行，如 `node_modules/` */
  rule: string
  /** 说明（以 `# ` 注释写进输出，空串则不输出注释） */
  note?: string
}

export interface IgnoreGroup {
  id: string
  /** i18n 词条 key（`pages.scaffold.ignoreGroup*`），视图里用 `t(group.labelKey)` 取值 */
  labelKey: string
  /** i18n 词条 key：分组说明（chips 的悬浮提示） */
  hintKey: string
  /** 默认勾选 */
  defaultOn: boolean
  entries: IgnoreEntry[]
}

export const IGNORE_GROUPS: readonly IgnoreGroup[] = [
  {
    id: 'common',
    labelKey: 'pages.scaffold.ignoreGroupCommon',
    hintKey: 'pages.scaffold.ignoreGroupCommonHint',
    defaultOn: true,
    entries: [
      { rule: '# 系统', note: '' },
      { rule: '.DS_Store', note: 'macOS 目录属性' },
      { rule: 'Thumbs.db', note: 'Windows 缩略图缓存' },
      { rule: 'desktop.ini', note: 'Windows 文件夹配置' },
      { rule: '$RECYCLE.BIN/' },
      { rule: '', note: '' },
      { rule: '# 编辑器', note: '' },
      { rule: '.idea/' },
      { rule: '.vscode/*' },
      { rule: '!.vscode/extensions.json', note: '推荐插件清单值得入库' },
      { rule: '!.vscode/settings.json', note: '' },
      { rule: '*.swp', note: 'Vim 交换文件' },
      { rule: '*.swo' },
      { rule: '*~', note: '临时备份' },
      { rule: '.history/' },
      { rule: '', note: '' },
      { rule: '# 日志与临时', note: '' },
      { rule: '*.log' },
      { rule: 'npm-debug.log*' },
      { rule: 'yarn-debug.log*' },
      { rule: 'yarn-error.log*' },
      { rule: 'pnpm-debug.log*' },
      { rule: '*.tmp' },
      { rule: '*.bak' },
      { rule: '.cache/' },
    ],
  },
  {
    id: 'node',
    labelKey: 'pages.scaffold.ignoreGroupNode',
    hintKey: 'pages.scaffold.ignoreGroupNodeHint',
    defaultOn: true,
    entries: [
      { rule: '# 依赖', note: '' },
      { rule: 'node_modules/' },
      { rule: '.pnp.*', note: 'Yarn PnP' },
      { rule: '.yarn/*' },
      { rule: '!.yarn/patches' },
      { rule: '!.yarn/plugins' },
      { rule: '!.yarn/releases' },
      { rule: '!.yarn/versions' },
      { rule: '', note: '' },
      { rule: '# 构建产物', note: '' },
      { rule: 'dist/' },
      { rule: 'dist-ssr/' },
      { rule: 'build/' },
      { rule: 'out/' },
      { rule: '.output/' },
      { rule: '.nuxt/' },
      { rule: '.next/' },
      { rule: '.vite/' },
      { rule: '*.local', note: '' },
      { rule: '', note: '' },
      { rule: '# 测试与覆盖率', note: '' },
      { rule: 'coverage/' },
      { rule: '.nyc_output/' },
      { rule: 'playwright-report/' },
      { rule: 'test-results/' },
      { rule: '', note: '' },
      { rule: '# 包管理器锁文件缓存', note: '' },
      { rule: '.npm/' },
      { rule: '.pnpm-store/' },
      { rule: '.eslintcache' },
      { rule: '.stylelintcache' },
      { rule: '*.tsbuildinfo' },
    ],
  },
  {
    id: 'dotnet',
    labelKey: 'pages.scaffold.ignoreGroupDotnet',
    hintKey: 'pages.scaffold.ignoreGroupDotnetHint',
    defaultOn: true,
    entries: [
      { rule: '# 构建输出', note: '' },
      { rule: '[Bb]in/' },
      { rule: '[Oo]bj/' },
      { rule: '[Ll]og/' },
      { rule: '[Ll]ogs/' },
      { rule: 'publish/' },
      { rule: 'artifacts/' },
      { rule: 'BenchmarkDotNet.Artifacts/' },
      { rule: '', note: '' },
      { rule: '# 用户文件', note: '' },
      { rule: '*.user' },
      { rule: '*.suo' },
      { rule: '*.userosscache' },
      { rule: '*.sln.docstates' },
      { rule: '.vs/' },
      { rule: '*.rsuser' },
      { rule: '', note: '' },
      { rule: '# 包与工具', note: '' },
      { rule: '*.nupkg' },
      { rule: '*.snupkg' },
      { rule: 'packages/' },
      { rule: '.nuget/' },
      { rule: '*.nuspec' },
      { rule: '', note: '' },
      { rule: '# 测试', note: '' },
      { rule: '[Tt]est[Rr]esult*/' },
      { rule: '*.trx' },
      { rule: '*.coverage' },
      { rule: 'coverage*.json' },
      { rule: 'coverage*.xml' },
      { rule: '', note: '' },
      { rule: '# 发布密钥（务必不要入库）', note: '' },
      { rule: '*.pfx' },
      { rule: '*.snk' },
      { rule: 'secrets.json' },
    ],
  },
  {
    id: 'java',
    labelKey: 'pages.scaffold.ignoreGroupJava',
    hintKey: 'pages.scaffold.ignoreGroupJavaHint',
    defaultOn: false,
    entries: [
      { rule: '# 构建输出', note: '' },
      { rule: 'target/' },
      { rule: 'build/' },
      { rule: 'out/' },
      { rule: '*.class' },
      { rule: '*.jar' },
      { rule: '*.war' },
      { rule: '*.ear' },
      { rule: '', note: '' },
      { rule: '# Gradle', note: '' },
      { rule: '.gradle/' },
      { rule: 'gradlew' },
      { rule: 'gradlew.bat' },
      { rule: 'gradle/wrapper/gradle-wrapper.jar' },
      { rule: '', note: '' },
      { rule: '# IDE', note: '' },
      { rule: '*.iml' },
      { rule: '*.ipr' },
      { rule: '*.iws' },
      { rule: '.settings/' },
      { rule: '.classpath' },
      { rule: '.project' },
    ],
  },
  {
    id: 'python',
    labelKey: 'pages.scaffold.ignoreGroupPython',
    hintKey: 'pages.scaffold.ignoreGroupPythonHint',
    defaultOn: false,
    entries: [
      { rule: '# 字节码', note: '' },
      { rule: '__pycache__/' },
      { rule: '*.py[cod]' },
      { rule: '*$py.class' },
      { rule: '', note: '' },
      { rule: '# 虚拟环境', note: '' },
      { rule: '.venv/' },
      { rule: 'venv/' },
      { rule: 'env/' },
      { rule: 'ENV/' },
      { rule: '', note: '' },
      { rule: '# 打包与测试', note: '' },
      { rule: 'build/' },
      { rule: 'dist/' },
      { rule: '*.egg-info/' },
      { rule: '.eggs/' },
      { rule: '.pytest_cache/' },
      { rule: '.mypy_cache/' },
      { rule: '.ruff_cache/' },
      { rule: 'htmlcov/' },
      { rule: '.coverage' },
    ],
  },
  {
    id: 'go',
    labelKey: 'pages.scaffold.ignoreGroupGo',
    hintKey: 'pages.scaffold.ignoreGroupGoHint',
    defaultOn: false,
    entries: [
      { rule: '# 编译产物', note: '' },
      { rule: '*.exe' },
      { rule: '*.test' },
      { rule: '*.out' },
      { rule: '/vendor/' },
      { rule: '# Go 工作区文件', note: '' },
      { rule: 'go.work' },
      { rule: 'go.work.sum' },
      { rule: '# 依赖锁（按需保留）', note: '' },
      { rule: '', note: '' },
    ],
  },
  {
    id: 'rust',
    labelKey: 'pages.scaffold.ignoreGroupRust',
    hintKey: 'pages.scaffold.ignoreGroupRustHint',
    defaultOn: false,
    entries: [
      { rule: 'target/' },
      { rule: '**/*.rs.bk' },
      { rule: 'Cargo.lock', note: '库项目建议入库，二进制项目可忽略' },
      { rule: '*.pdb' },
    ],
  },
  {
    id: 'env',
    labelKey: 'pages.scaffold.ignoreGroupEnv',
    hintKey: 'pages.scaffold.ignoreGroupEnvHint',
    defaultOn: true,
    entries: [
      { rule: '# 环境变量', note: '' },
      { rule: '.env' },
      { rule: '.env.local' },
      { rule: '.env.*.local' },
      { rule: '.env.development.local' },
      { rule: '.env.production.local' },
      { rule: '!.env.example', note: '示例文件应当入库，供他人复制' },
      { rule: '', note: '' },
      { rule: '# 密钥与证书', note: '' },
      { rule: '*.pem' },
      { rule: '*.key' },
      { rule: '*.p12' },
      { rule: '*.jks' },
      { rule: '*.keystore' },
      { rule: 'cert.b64' },
      { rule: 'secrets.*' },
    ],
  },
  {
    id: 'ide',
    labelKey: 'pages.scaffold.ignoreGroupIde',
    hintKey: 'pages.scaffold.ignoreGroupIdeHint',
    defaultOn: false,
    entries: [
      { rule: '.idea/**/workspace.xml' },
      { rule: '.idea/**/usage.statistics.xml' },
      { rule: '.idea/**/shelf/' },
      { rule: '.idea/**/contentModel.xml' },
      { rule: '.idea/**/dataSources/' },
      { rule: '.idea/**/dataSources.local.xml' },
      { rule: '*.sln.iml' },
    ],
  },
]

export interface IgnoreBuildOptions {
  selectedGroups: readonly string[]
  /** 末尾统一换行 */
  trailingNewline: boolean
}

/**
 * 合并生成 .gitignore。
 * 规则：按 group 顺序输出，组内保持原顺序；
 * **空规则 + 空说明**的行视为段落分隔，输出一个空行；
 * 相同规则只保留首次出现（用户在多个组重复勾选时不至于刷屏）。
 */
export function buildGitignore(options: IgnoreBuildOptions): string {
  const seen = new Set<string>()
  const blocks: string[] = []

  for (const group of IGNORE_GROUPS) {
    if (!options.selectedGroups.includes(group.id)) {
      continue
    }
    const lines: string[] = []
    for (const entry of group.entries) {
      if (!entry.rule) {
        // 段落分隔：避免连续空行
        if (lines.length && lines[lines.length - 1] !== '') {
          lines.push('')
        }
        continue
      }
      if (seen.has(entry.rule)) {
        continue
      }
      seen.add(entry.rule)
      if (entry.note) {
        lines.push(`${entry.rule}  # ${entry.note}`)
      } else {
        lines.push(entry.rule)
      }
    }
    // 去掉尾部空行
    while (lines.length && lines[lines.length - 1] === '') {
      lines.pop()
    }
    if (lines.length) {
      blocks.push(lines.join('\n'))
    }
  }

  const text = blocks.join('\n\n')
  return options.trailingNewline ? `${text}\n` : text
}

/** 选中组的总规则数（不含注释与空行），用于标题栏计数 */
export function countRules(selectedGroups: readonly string[]): number {
  const seen = new Set<string>()
  for (const group of IGNORE_GROUPS) {
    if (!selectedGroups.includes(group.id)) {
      continue
    }
    for (const entry of group.entries) {
      if (entry.rule && !entry.rule.startsWith('#')) {
        seen.add(entry.rule)
      }
    }
  }
  return seen.size
}

/* -------------------------------------------------------------------------- */
/* .env                                                                        */
/* -------------------------------------------------------------------------- */

export interface EnvEntry {
  key: string
  /** 示例值 */
  value: string
  /** 行尾注释 */
  note?: string
  /** 提前输出而不占位（如分组标题） */
  header?: string
}

export interface EnvGroup {
  id: string
  /** i18n 词条 key（`pages.scaffold.envGroup*`），视图里用 `t(group.labelKey)` 取值 */
  labelKey: string
  /** 写进生成的 .env 注释里的分组标题 —— 产物内容是数据，不随 UI 语言变 */
  outputLabel: string
  /** 同上：分组说明 */
  outputHint: string
  defaultOn: boolean
  entries: EnvEntry[]
}

export const ENV_GROUPS: readonly EnvGroup[] = [
  {
    id: 'app',
    labelKey: 'pages.scaffold.envGroupApp',
    outputLabel: '应用基础',
    outputHint: '运行时、端口、环境标识',
    defaultOn: true,
    entries: [
      { key: 'NODE_ENV', value: 'development', note: 'development / production / test' },
      { key: 'APP_NAME', value: 'my-app' },
      { key: 'APP_PORT', value: '8868' },
      { key: 'APP_BASE_URL', value: 'http://localhost:8868' },
      { key: 'VITE_APP_TITLE', value: 'Yuandl 工具箱', note: 'Vite 必须以 VITE_ 前缀才会注入前端' },
    ],
  },
  {
    id: 'api',
    labelKey: 'pages.scaffold.envGroupApi',
    outputLabel: '接口地址',
    outputHint: '后端 / 网关 / 第三方 API',
    defaultOn: true,
    entries: [
      { key: 'API_BASE_URL', value: 'https://api.example.com' },
      { key: 'API_TIMEOUT', value: '15000', note: '毫秒' },
      { key: 'API_VERSION', value: 'v1' },
      { key: 'WS_URL', value: 'wss://api.example.com/ws' },
    ],
  },
  {
    id: 'db',
    labelKey: 'pages.scaffold.envGroupDb',
    outputLabel: '数据库',
    outputHint: 'MySQL / PostgreSQL / Redis',
    defaultOn: true,
    entries: [
      { key: 'DB_HOST', value: '127.0.0.1' },
      { key: 'DB_PORT', value: '3306' },
      { key: 'DB_NAME', value: 'app_db' },
      { key: 'DB_USER', value: 'root' },
      { key: 'DB_PASSWORD', value: 'change_me', note: '不要提交真实密码' },
      { key: 'DB_POOL_SIZE', value: '10' },
      { key: 'REDIS_URL', value: 'redis://127.0.0.1:6379/0' },
    ],
  },
  {
    id: 'auth',
    labelKey: 'pages.scaffold.envGroupAuth',
    outputLabel: '认证',
    outputHint: 'JWT / Session / OAuth',
    defaultOn: true,
    entries: [
      { key: 'JWT_SECRET', value: 'please-generate-a-32-byte-secret' },
      { key: 'JWT_EXPIRES_IN', value: '7d' },
      { key: 'SESSION_SECRET', value: 'change_me' },
      { key: 'OAUTH_CLIENT_ID', value: '' },
      { key: 'OAUTH_CLIENT_SECRET', value: '' },
      { key: 'OAUTH_REDIRECT_URI', value: 'http://localhost:8868/auth/callback' },
    ],
  },
  {
    id: 'mail',
    labelKey: 'pages.scaffold.envGroupMail',
    outputLabel: '邮件 / 短信',
    outputHint: 'SMTP 与国内常见短信服务',
    defaultOn: false,
    entries: [
      { key: 'SMTP_HOST', value: 'smtp.qq.com' },
      { key: 'SMTP_PORT', value: '465' },
      { key: 'SMTP_USER', value: '' },
      { key: 'SMTP_PASSWORD', value: '', note: 'QQ 邮箱这里是授权码，不是登录密码' },
      { key: 'SMTP_FROM', value: 'noreply@example.com' },
      { key: 'SMS_ACCESS_KEY_ID', value: '' },
      { key: 'SMS_ACCESS_KEY_SECRET', value: '' },
      { key: 'SMS_SIGN_NAME', value: '' },
    ],
  },
  {
    id: 'storage',
    labelKey: 'pages.scaffold.envGroupStorage',
    outputLabel: '对象存储 / CDN',
    outputHint: 'OSS / COS / S3',
    defaultOn: false,
    entries: [
      { key: 'OSS_ENDPOINT', value: 'oss-cn-shenzhen.aliyuncs.com' },
      { key: 'OSS_BUCKET', value: '' },
      { key: 'OSS_ACCESS_KEY_ID', value: '' },
      { key: 'OSS_ACCESS_KEY_SECRET', value: '' },
      { key: 'CDN_BASE_URL', value: 'https://cdn.example.com' },
    ],
  },
  {
    id: 'ai',
    labelKey: 'pages.scaffold.envGroupAi',
    outputLabel: 'AI 服务',
    outputHint: '大模型 API Key',
    defaultOn: false,
    entries: [
      { key: 'OPENAI_API_KEY', value: '' },
      { key: 'OPENAI_BASE_URL', value: 'https://api.openai.com/v1' },
      { key: 'OPENAI_MODEL', value: 'gpt-4o-mini' },
      { key: 'DASHSCOPE_API_KEY', value: '', note: '阿里通义千问' },
      { key: 'DEEPSEEK_API_KEY', value: '' },
    ],
  },
  {
    id: 'log',
    labelKey: 'pages.scaffold.envGroupLog',
    outputLabel: '日志与监控',
    outputHint: '日志级别、Sentry',
    defaultOn: false,
    entries: [
      { key: 'LOG_LEVEL', value: 'debug', note: 'debug / info / warn / error' },
      { key: 'LOG_DIR', value: './logs' },
      { key: 'SENTRY_DSN', value: '' },
      { key: 'SENTRY_ENV', value: 'development' },
    ],
  },
]

export interface EnvBuildOptions {
  selectedGroups: readonly string[]
  /** 头部注释：项目名与生成时间说明 */
  projectName: string
  /** 输出真实值还是全部留空（模板化） */
  blankValues: boolean
}

/** 生成 .env */
export function buildEnv(options: EnvBuildOptions): string {
  const lines: string[] = []
  const project = options.projectName.trim() || 'my-app'

  lines.push(`# ${project} — 环境变量模板`)
  lines.push('# 由 Yuandl 开发者工具箱生成；复制为 .env 后修改实际值')
  lines.push('# .env 已在 .gitignore 中，不要提交到仓库')
  lines.push('')

  for (const group of ENV_GROUPS) {
    if (!options.selectedGroups.includes(group.id)) {
      continue
    }
    lines.push(`# ---------- ${group.outputLabel} ----------`)
    if (group.outputHint) {
      lines.push(`# ${group.outputHint}`)
    }
    for (const entry of group.entries) {
      const value = options.blankValues ? '' : entry.value
      lines.push(entry.note ? `${entry.key}=${value}  # ${entry.note}` : `${entry.key}=${value}`)
    }
    lines.push('')
  }

  return lines.join('\n')
}

/** 生成配套的 .env.example（值全部留空，可入库） */
export function buildEnvExample(options: Omit<EnvBuildOptions, 'blankValues'>): string {
  return buildEnv({ ...options, blankValues: true })
}
