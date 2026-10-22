/**
 * 数据库连接串解析 / 反向拼装 —— 纯函数
 * 支持两类格式：URL 式（scheme://user:pass@host:port/db?params）与键值式（key=value;... / key=value 空格分隔）
 */

export interface ConnField {
  key: string
  label: string
  value: string
  /** 密码类字段默认打码 */
  secret: boolean
}

export interface ConnInfo {
  kind: string
  fields: ConnField[]
  extras: ConnField[]
  raw: string
}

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
  dm: '达梦',
}

/** URL 式解析 */
function parseUrlLike(raw: string): ConnInfo | null {
  const m = /^([a-zA-Z][\w+.-]*):\/\/(?:([^:@/\s]*)(?::([^@/\s]*))?@)?([^:/\s]+)(?::(\d+))?(?:\/([^?\s]*))?(?:\?(.*))?$/.exec(raw.trim())
  if (!m) return null
  const [, scheme, user, pass, host, port, db, query] = m
  const fields: ConnField[] = [
    { key: 'scheme', label: '类型', value: KIND_LABELS[scheme.toLowerCase()] ?? scheme, secret: false },
    { key: 'host', label: '主机', value: host, secret: false },
    { key: 'port', label: '端口', value: port ?? defaultPort(scheme), secret: false },
    { key: 'user', label: '用户', value: user ? decodeURIComponent(user) : '', secret: false },
    { key: 'password', label: '密码', value: pass ? decodeURIComponent(pass) : '', secret: true },
    { key: 'database', label: '数据库', value: db ? decodeURIComponent(db) : '', secret: false },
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
  return { kind: KIND_LABELS[scheme.toLowerCase()] ?? scheme, fields, extras, raw }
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
  const get = (...keys: string[]) => {
    for (const k of keys) if (pairs.get(k)) return pairs.get(k)!
    return ''
  }
  const host = get('server', 'host', 'data source', 'addr', 'hostname')
  if (!host) return null
  const kindGuess = guessKind(raw)
  const fields: ConnField[] = [
    { key: 'kind', label: '类型', value: kindGuess, secret: false },
    { key: 'host', label: '主机', value: host, secret: false },
    { key: 'port', label: '端口', value: get('port', 'initial catalog') || defaultPort(kindGuess), secret: false },
    { key: 'user', label: '用户', value: get('uid', 'user', 'user id', 'username', 'userid'), secret: false },
    { key: 'password', label: '密码', value: get('password', 'pwd', 'pass'), secret: true },
    { key: 'database', label: '数据库', value: get('database', 'db', 'initial catalog', 'catalog'), secret: false },
  ]
  const used = new Set(['server', 'host', 'data source', 'addr', 'hostname', 'port', 'uid', 'user', 'user id', 'username', 'userid', 'password', 'pwd', 'pass', 'database', 'db', 'initial catalog', 'catalog'])
  const extras: ConnField[] = []
  for (const [k, v] of pairs) {
    if (used.has(k)) continue
    extras.push({ key: k, label: k, value: v, secret: /password|pwd|secret/i.test(k) })
  }
  return { kind: kindGuess, fields, extras, raw }
}

function guessKind(raw: string): string {
  const s = raw.toLowerCase()
  if (/mysql|uid=|unix_socket/i.test(s)) return 'MySQL'
  if (/postgres|pgsql/i.test(s)) return 'PostgreSQL'
  if (/sqlserver|mssql|initial catalog|trusted_connection/i.test(s)) return 'SQL Server'
  if (/mongo/i.test(s)) return 'MongoDB'
  if (/redis/i.test(s)) return 'Redis'
  if (/oracle/i.test(s)) return 'Oracle'
  if (/dm\.|dameng/i.test(s)) return '达梦'
  return '未知'
}

function defaultPort(scheme: string): string {
  return ({ mysql: '3306', mariadb: '3306', postgresql: '5432', postgres: '5432', sqlserver: '1433', mssql: '1433', mongodb: '27017', 'mongodb+srv': '27017', redis: '6379', rediss: '6379', oracle: '1521' } as Record<string, string>)[scheme.toLowerCase()] ?? ''
}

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
