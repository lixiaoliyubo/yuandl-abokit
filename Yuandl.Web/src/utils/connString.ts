/**
 * 数据库连接串解析 / 反向拼装 —— 纯函数
 * 支持两类格式：URL 式（scheme://user:pass@host:port/db?params）与键值式（key=value;... / key=value 空格分隔）
 *
 * 🔴 i18n：本文件**不产出面向用户的文案**，只产出**词条 key**。
 *    - 固定字段名（类型 / 主机 / 端口 …）→ `labelKey`，由视图 `t(labelKey)` 取值；
 *    - 额外参数（`SslMode=Required` 里的参数名）→ `label` 原样透出，是数据不翻译；
 *    - 种类名（达梦 / 未知）→ `kindKey`；产品名（MySQL / Oracle …）不翻译。
 */

/** 解析出的一行字段（固定字段或额外参数） */
export interface ConnField {
  /** 字段标识：固定字段用 `scheme` / `host` / `port` …，额外参数用原始参数名（小写） */
  key: string
  /** 字段名 —— 额外参数直接用原始参数名；固定字段用 `labelKey` */
  label?: string
  /** 字段名对应的词条 key（固定字段用，视图 `t(labelKey)` 取值） */
  labelKey?: string
  /** 字段值（URL 式已做过 decodeURIComponent） */
  value: string
  /** 值的展示需要翻译时给词条 key（目前只有「类型」行） */
  valueKey?: string
  /** 密码类字段默认打码 */
  secret: boolean
}

export interface ConnInfo {
  /** 种类展示名（产品名如 `MySQL`，或稳定标识 `dm` / `unknown`） */
  kind: string
  /** 种类名需要翻译时的词条 key（产品名类不需要） */
  kindKey?: string
  /** 固定字段：类型 / 主机 / 端口 / 用户 / 密码 / 库名，按固定顺序 */
  fields: ConnField[]
  /** 未归入固定字段的额外参数（如 `SslMode`、`charset`） */
  extras: ConnField[]
  /** 原始输入串，用于页面回显 */
  raw: string
}

/** 方案（scheme）→ 种类展示名（数据库产品名，中英文一致，不翻译） */
const KIND_LABELS: Record<string, string> = {
  mysql: 'MySQL',
  mariadb: 'MariaDB',
  postgresql: 'PostgreSQL',
  postgres: 'PostgreSQL',
  sqlserver: 'SQL Server',
  mssql: 'SQL Server',
  mongodb: 'MongoDB',
  'mongodb+srv': 'MongoDB (SRV)',
  redis: 'Redis',
  rediss: 'Redis (TLS)',
  sqlite: 'SQLite',
  oracle: 'Oracle',
  dm: 'DM',
}

/** 种类标识 → 需要翻译的词条 key（只有非产品名的两类才需要） */
const KIND_I18N_KEYS: Record<string, string> = {
  dm: 'pages.connString.kind.dameng',
  unknown: 'pages.connString.kind.unknown',
}

/** 固定字段名 → 词条 key */
const FIELD_KEYS = {
  type: 'pages.connString.field.type',
  host: 'pages.connString.field.host',
  port: 'pages.connString.field.port',
  user: 'pages.connString.field.user',
  password: 'pages.connString.field.password',
  database: 'pages.connString.field.database',
} as const

/**
 * 种类 → 展示信息。
 * 产品名直接用 `KIND_LABELS`；达梦 / 未知这类中文名给 `kindKey`，由视图翻译。
 */
function kindInfo(kind: string): { kind: string; kindKey?: string } {
  const kindKey = KIND_I18N_KEYS[kind]
  return { kind: kindKey ? kind : (KIND_LABELS[kind] ?? kind), kindKey }
}

/** URL 式解析 */
function parseUrlLike(raw: string): ConnInfo | null {
  const m = /^([a-zA-Z][\w+.-]*):\/\/(?:([^:@/\s]*)(?::([^@/\s]*))?@)?([^:/\s]+)(?::(\d+))?(?:\/([^?\s]*))?(?:\?(.*))?$/.exec(raw.trim())
  if (!m) return null
  const [, scheme, user, pass, host, port, db, query] = m
  const ki = kindInfo(scheme.toLowerCase())
  const fields: ConnField[] = [
    { key: 'scheme', labelKey: FIELD_KEYS.type, value: ki.kind, valueKey: ki.kindKey, secret: false },
    { key: 'host', labelKey: FIELD_KEYS.host, value: host, secret: false },
    { key: 'port', labelKey: FIELD_KEYS.port, value: port ?? defaultPort(scheme), secret: false },
    { key: 'user', labelKey: FIELD_KEYS.user, value: user ? decodeURIComponent(user) : '', secret: false },
    { key: 'password', labelKey: FIELD_KEYS.password, value: pass ? decodeURIComponent(pass) : '', secret: true },
    { key: 'database', labelKey: FIELD_KEYS.database, value: db ? decodeURIComponent(db) : '', secret: false },
  ]
  const extras: ConnField[] = []
  if (query) {
    for (const kv of query.split('&')) {
      const i = kv.indexOf('=')
      if (i <= 0) continue
      const k = kv.slice(0, i)
      const v = decodeURIComponent(kv.slice(i + 1))
      const secret = /password|pwd|secret/i.test(k)
      extras.push({ key: k, label: k, value: v, secret })
    }
  }
  return { kind: ki.kind, kindKey: ki.kindKey, fields, extras, raw }
}

/** 键值式解析（Server=...;Uid=...; 或 host=... port=...） */
function parseKeyValue(raw: string): ConnInfo | null {
  const pairs = new Map<string, string>()
  // 统一切分：; 或空格分隔的 k=v
  for (const seg of raw.split(/[;\n]+/)) {
    const i = seg.indexOf('=')
    if (i <= 0) {
      // 空格分隔 "host=x port=y" 已被 ;/换行 切不开——再按空格切
      for (const part of seg.split(/\s+/).filter((p) => p.includes('='))) {
        const j = part.indexOf('=')
        if (j > 0) pairs.set(part.slice(0, j).trim().toLowerCase(), part.slice(j + 1).trim())
      }
      continue
    }
    pairs.set(seg.slice(0, i).trim().toLowerCase(), seg.slice(i + 1).trim())
  }
  if (pairs.size < 2) return null
  /** 获取。 */
  const get = (...keys: string[]) => {
    for (const k of keys) if (pairs.get(k)) return pairs.get(k)!
    return ''
  }
  const host = get('server', 'host', 'data source', 'addr', 'hostname')
  if (!host) return null
  const kindGuess = guessKind(raw)
  const ki = kindInfo(kindGuess)
  const fields: ConnField[] = [
    { key: 'kind', labelKey: FIELD_KEYS.type, value: ki.kind, valueKey: ki.kindKey, secret: false },
    { key: 'host', labelKey: FIELD_KEYS.host, value: host, secret: false },
    { key: 'port', labelKey: FIELD_KEYS.port, value: get('port', 'initial catalog') || defaultPort(kindGuess), secret: false },
    { key: 'user', labelKey: FIELD_KEYS.user, value: get('uid', 'user', 'user id', 'username', 'userid'), secret: false },
    { key: 'password', labelKey: FIELD_KEYS.password, value: get('password', 'pwd', 'pass'), secret: true },
    { key: 'database', labelKey: FIELD_KEYS.database, value: get('database', 'db', 'initial catalog', 'catalog'), secret: false },
  ]
  const used = new Set(['server', 'host', 'data source', 'addr', 'hostname', 'port', 'uid', 'user', 'user id', 'username', 'userid', 'password', 'pwd', 'pass', 'database', 'db', 'initial catalog', 'catalog'])
  const extras: ConnField[] = []
  for (const [k, v] of pairs) {
    if (used.has(k)) continue
    extras.push({ key: k, label: k, value: v, secret: /password|pwd|secret/i.test(k) })
  }
  return { kind: ki.kind, kindKey: ki.kindKey, fields, extras, raw }
}

/**
 * 猜数据库种类。
 * 🔴 返回值里除产品名外，`dm` / `unknown` 是**稳定标识**（不是文案）——
 *    展示时经 `kindInfo()` 拿到 `kindKey` 再翻译。
 */
function guessKind(raw: string): string {
  const s = raw.toLowerCase()
  if (/mysql|uid=|unix_socket/i.test(s)) return 'MySQL'
  if (/postgres|pgsql/i.test(s)) return 'PostgreSQL'
  if (/sqlserver|mssql|initial catalog|trusted_connection/i.test(s)) return 'SQL Server'
  if (/mongo/i.test(s)) return 'MongoDB'
  if (/redis/i.test(s)) return 'Redis'
  if (/oracle/i.test(s)) return 'Oracle'
  if (/dm\.|dameng/i.test(s)) return 'dm'
  return 'unknown'
}

/** 返回默认值端口。 */
function defaultPort(scheme: string): string {
  return ({ mysql: '3306', mariadb: '3306', postgresql: '5432', postgres: '5432', sqlserver: '1433', mssql: '1433', mongodb: '27017', 'mongodb+srv': '27017', redis: '6379', rediss: '6379', oracle: '1521' } as Record<string, string>)[scheme.toLowerCase()] ?? ''
}

/** 解析连接字符串。 */
export function parseConnString(raw: string): ConnInfo | null {
  const t = raw.trim()
  if (!t) return null
  if (/^[a-zA-Z][\w+.-]*:\/\//.test(t)) {
    const r = parseUrlLike(t)
    if (r) return r
  }
  return parseKeyValue(t)
}

/** 反向拼装：按类型生成 URL 式连接串 */
export function buildConnString(kind: string, host: string, port: string, user: string, password: string, database: string): string {
  const schemeMap: Record<string, string> = {
    MySQL: 'mysql', MariaDB: 'mariadb', PostgreSQL: 'postgresql', 'SQL Server': 'sqlserver',
    MongoDB: 'mongodb', 'MongoDB (SRV)': 'mongodb+srv', Redis: 'redis', 'Redis (TLS)': 'rediss', Oracle: 'oracle',
  }
  const scheme = schemeMap[kind] ?? 'mysql'
  const auth = user ? `${encodeURIComponent(user)}${password ? ':' + encodeURIComponent(password) : ''}@` : ''
  const p = port ? `:${port}` : ''
  const db = database ? `/${database}` : ''
  return `${scheme}://${auth}${host}${p}${db}`
}
