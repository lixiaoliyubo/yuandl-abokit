/**
 * Docker Compose 片段生成 —— **纯逻辑**，不碰文件系统、不跑 docker。
 * 只做「常用服务的本地开发编排」这一件事，不追求覆盖 Compose 规范：
 * 选预设 → 改镜像/端口/卷/环境变量 → 出一份 `docker-compose.yml`，并在保存前把
 * **会让 `docker compose up` 直接失败**的问题挑出来。
 *
 * ## 三个刻意的取舍
 *
 * 1. **端口一律加双引号**：`3306:3306` 在 YAML 1.1 里是六十进制整数（= 117966），
 *    不加引号 Compose 会报 `port should be a string` 或算出离谱端口。
 * 2. **命名卷自动补到顶层 `volumes:`**：用户填 `mysql-data:/var/lib/mysql` 时不该
 *    还要记得去下面声明一次；绑定挂载（`./x.conf:/...`、`C:\x:/...`）不声明。
 * 3. **`version:` 不写**：Compose v2 已弃用该字段，写了只会得到一条警告。
 *    需要 Compose v1 兼容时由用户自己在输出里加。
 */

/** 重启策略（字面量，不翻译）。 */
export type ComposeRestart = 'no' | 'always' | 'on-failure' | 'unless-stopped'

/** 健康检查配置。 */
export interface ComposeHealthcheck {
  /** 是否写 healthcheck 段 */
  enabled: boolean
  /** 容器内执行的命令（以 `CMD-SHELL` 方式执行） */
  test: string
  /** 间隔，如 `10s` */
  interval: string
  /** 超时，如 `5s` */
  timeout: string
  /** 重试次数 */
  retries: number
}

/** 一条环境变量。 */
export interface ComposeEnvVar {
  /** 变量名 */
  key: string
  /** 变量值（可空，空值写成 `KEY:` 由容器取默认） */
  value: string
}

/** 一个 compose 服务。 */
export interface ComposeService {
  /** 服务名（YAML 的 key，也是 `depends_on` 的目标） */
  name: string
  /** 镜像，如 `mysql:8.4` */
  image: string
  /** 容器名（空则不写） */
  containerName: string
  /** 端口映射，每项 `宿主:容器` 或仅 `容器` */
  ports: string[]
  /** 卷映射，每项 `卷或路径:容器路径[:ro]` */
  volumes: string[]
  /** 环境变量列表，按填写顺序输出 */
  environment: ComposeEnvVar[]
  /** 覆盖镜像 CMD 的命令（空则不写） */
  command: string
  /** 重启策略（Compose 的 `restart:` 取值） */
  restart: ComposeRestart
  /** 依赖的服务名 */
  dependsOn: string[]
  /** 健康检查；`enabled: false` 时整段不输出 */
  healthcheck: ComposeHealthcheck
}

/** 整份编排。 */
export interface ComposeProject {
  /** 项目名（写进顶层 `name:`；空则不写） */
  name: string
  /** 全部服务，按输出顺序排列 */
  services: ComposeService[]
}

/** 一个问题（`code` 由页面翻成文案）。 */
export interface ComposeIssue {
  /** 问题码 */
  code: string
  /** 出问题的服务名（没有则空） */
  service?: string
  /** 补充信息（端口号、卷名等） */
  detail?: string
  /** 严重级别：error 会直接起不来，warn 只是不可靠 */
  level: 'error' | 'warn'
}

/** 默认健康检查参数（够用且不激进：10s 一次、5s 超时、5 次失败才判死）。 */
const DEFAULT_HEALTHCHECK: ComposeHealthcheck = {
  enabled: false,
  test: '',
  interval: '10s',
  timeout: '5s',
  retries: 5,
}

/** 预设服务：`id` 同时作为默认服务名与默认卷名前缀。 */
export interface ComposePreset {
  /** 稳定标识（也是默认服务名） */
  id: string
  /** 显示名（产品名，不翻译） */
  title: string
  /** 默认镜像 */
  image: string
  /** 默认端口 */
  ports: string[]
  /** 默认卷 */
  volumes: string[]
  /** 默认环境变量 */
  environment: ComposeEnvVar[]
  /** 默认命令 */
  command: string
  /** 默认健康检查命令 */
  healthcheck: string
}

/** 预设表（只收本地开发最常起的七个）。 */
export const COMPOSE_PRESETS: readonly ComposePreset[] = [
  {
    id: 'mysql',
    title: 'MySQL',
    image: 'mysql:8.4',
    ports: ['3306:3306'],
    volumes: ['mysql-data:/var/lib/mysql'],
    environment: [
      { key: 'MYSQL_ROOT_PASSWORD', value: 'root' },
      { key: 'MYSQL_DATABASE', value: 'app' },
    ],
    command: '',
    healthcheck: 'mysqladmin ping -h 127.0.0.1 -uroot -proot',
  },
  {
    id: 'redis',
    title: 'Redis',
    image: 'redis:7-alpine',
    ports: ['6379:6379'],
    volumes: ['redis-data:/data'],
    environment: [],
    command: 'redis-server --appendonly yes',
    healthcheck: 'redis-cli ping',
  },
  {
    id: 'postgres',
    title: 'PostgreSQL',
    image: 'postgres:16-alpine',
    ports: ['5432:5432'],
    volumes: ['postgres-data:/var/lib/postgresql/data'],
    environment: [{ key: 'POSTGRES_PASSWORD', value: 'postgres' }],
    command: '',
    healthcheck: 'pg_isready -U postgres',
  },
  {
    id: 'nginx',
    title: 'Nginx',
    image: 'nginx:1.27-alpine',
    ports: ['8080:80'],
    volumes: ['./nginx.conf:/etc/nginx/nginx.conf:ro'],
    environment: [],
    command: '',
    healthcheck: 'nginx -t',
  },
  {
    id: 'minio',
    title: 'MinIO',
    image: 'minio/minio:latest',
    ports: ['9000:9000', '9001:9001'],
    volumes: ['minio-data:/data'],
    environment: [
      { key: 'MINIO_ROOT_USER', value: 'minioadmin' },
      { key: 'MINIO_ROOT_PASSWORD', value: 'minioadmin' },
    ],
    command: 'server /data --console-address ":9001"',
    // MinIO 镜像里既没有 curl 也没有 mc，写个跑不通的健康检查只会让容器永远 unhealthy
    healthcheck: '',
  },
  {
    id: 'rabbitmq',
    title: 'RabbitMQ',
    image: 'rabbitmq:3.13-management',
    ports: ['5672:5672', '15672:15672'],
    volumes: ['rabbitmq-data:/var/lib/rabbitmq'],
    environment: [
      { key: 'RABBITMQ_DEFAULT_USER', value: 'guest' },
      { key: 'RABBITMQ_DEFAULT_PASS', value: 'guest' },
    ],
    command: '',
    healthcheck: 'rabbitmq-diagnostics -q ping',
  },
  {
    id: 'elasticsearch',
    title: 'Elasticsearch',
    image: 'docker.elastic.co/elasticsearch/elasticsearch:8.15.0',
    ports: ['9200:9200'],
    volumes: ['es-data:/usr/share/elasticsearch/data'],
    environment: [
      { key: 'discovery.type', value: 'single-node' },
      { key: 'xpack.security.enabled', value: 'false' },
      { key: 'ES_JAVA_OPTS', value: '-Xms512m -Xmx512m' },
    ],
    command: '',
    healthcheck: 'curl -f http://127.0.0.1:9200/_cluster/health',
  },
]

/**
 * 由预设创建一个服务。
 *
 * @param preset 预设
 * @param name   服务名（重名时由调用方加序号，避免覆盖已有服务）
 */
export function createServiceFromPreset(preset: ComposePreset, name: string): ComposeService {
  return {
    name,
    image: preset.image,
    containerName: '',
    ports: [...preset.ports],
    volumes: [...preset.volumes],
    environment: preset.environment.map((item) => ({ ...item })),
    command: preset.command,
    restart: 'unless-stopped',
    dependsOn: [],
    // 预设给了健康检查命令才默认开启；没给的（MinIO）留关闭，避免写出一条跑不通的检查
    healthcheck: {
      ...DEFAULT_HEALTHCHECK,
      enabled: preset.healthcheck.trim().length > 0,
      test: preset.healthcheck,
    },
  }
}

/** YAML 里需要加引号的保留字（裸写会被解析成布尔 / null）。 */
const RESERVED_SCALARS = new Set([
  'true',
  'false',
  'yes',
  'no',
  'on',
  'off',
  'null',
  '~',
])

/**
 * 标量序列化：能用裸标量就裸写，否则走 JSON 双引号转义。
 *
 * 白名单而非黑名单：YAML 裸标量的雷（`#` 注释、`:` 后空格、`@` 保留、前导 `-`、`&`/`*` 引用）
 * 太多，只放行「字母数字开头 + 常见安全字符」最稳。
 */
function yamlScalar(value: string): string {
  if (value.length === 0) {
    return '""'
  }
  if (/^[A-Za-z0-9_][A-Za-z0-9_.:/-]*$/.test(value) && !RESERVED_SCALARS.has(value.toLowerCase())) {
    return value
  }
  return JSON.stringify(value)
}

/**
 * 判断卷映射的第一段是不是**命名卷**（需要写进顶层 `volumes:`）。
 *
 * 绑定挂载的特征：以 `.` / `/` / `~` / `$` 开头，或形如 `C:\` `C:/` 的盘符。
 */
function isNamedVolume(source: string): boolean {
  if (source.length === 0) {
    return false
  }
  if (/^[A-Za-z]:[\\/]/.test(source)) {
    return false
  }
  return !['.', '/', '~', '$'].some((prefix) => source.startsWith(prefix))
}

/** 取卷映射的第一段（`mysql-data:/var/lib/mysql:ro` → `mysql-data`）。 */
function volumeSource(spec: string): string {
  return spec.split(':')[0]?.trim() ?? ''
}

/** 解析端口映射 → `{ host, container }`；仅有容器端口时 `host` 为空串。 */
function parsePort(spec: string): { host: string; container: string } | null {
  const parts = spec.split(':')
  if (parts.length === 1) {
    return /^\d+$/.test(parts[0]!.trim()) ? { host: '', container: parts[0]!.trim() } : null
  }
  if (parts.length !== 2) {
    return null
  }
  const host = parts[0]!.trim()
  const container = parts[1]!.trim()
  return /^\d+$/.test(host) && /^\d+$/.test(container) ? { host, container } : null
}

/** 校验整份编排。 */
export function validateCompose(project: ComposeProject): ComposeIssue[] {
  const issues: ComposeIssue[] = []

  if (project.services.length === 0) {
    issues.push({ code: 'noServices', level: 'error' })
  }

  /** 服务名 → 出现的次数（重名直接算错） */
  const nameCount = new Map<string, number>()
  /** 宿主端口 → 占用它的服务（跨服务冲突是本地开发最常见的启动失败原因） */
  const hostPorts = new Map<string, string>()

  for (const service of project.services) {
    const name = service.name.trim()

    if (name.length === 0) {
      issues.push({ code: 'serviceNameEmpty', service: name, level: 'error' })
    } else if (!/^[a-zA-Z0-9][a-zA-Z0-9_.-]*$/.test(name)) {
      issues.push({ code: 'serviceNameInvalid', service: name, level: 'error' })
    } else {
      nameCount.set(name, (nameCount.get(name) ?? 0) + 1)
    }

    if (service.image.trim().length === 0) {
      issues.push({ code: 'imageEmpty', service: name, level: 'error' })
    }

    for (const spec of service.ports.map((item) => item.trim()).filter((item) => item.length > 0)) {
      const port = parsePort(spec)
      if (!port) {
        issues.push({ code: 'portInvalid', service: name, detail: spec, level: 'error' })
        continue
      }
      /** 判断端口号是否落在 1 ~ 65535 的合法区间 */
      const inRange = (value: string): boolean => {
        const number = Number(value)
        return Number.isInteger(number) && number >= 1 && number <= 65535
      }
      if (!inRange(port.container) || (port.host.length > 0 && !inRange(port.host))) {
        issues.push({ code: 'portRange', service: name, detail: spec, level: 'error' })
        continue
      }
      if (port.host.length === 0) {
        continue
      }
      const holder = hostPorts.get(port.host)
      if (holder && holder !== name) {
        issues.push({
          code: 'portConflict',
          service: name,
          detail: `${port.host}（${holder}）`,
          level: 'error',
        })
      } else {
        hostPorts.set(port.host, name)
      }
    }

    for (const spec of service.volumes.map((item) => item.trim()).filter((item) => item.length > 0)) {
      if (!spec.includes(':')) {
        issues.push({ code: 'volumeInvalid', service: name, detail: spec, level: 'error' })
        continue
      }
      const source = volumeSource(spec)
      if (isNamedVolume(source) && !/^[a-zA-Z0-9][a-zA-Z0-9_.-]*$/.test(source)) {
        issues.push({ code: 'volumeNameInvalid', service: name, detail: source, level: 'error' })
      }
    }

    for (const env of service.environment.filter((item) => item.key.trim().length > 0)) {
      if (!/^[A-Za-z_][A-Za-z0-9_.]*$/.test(env.key.trim())) {
        issues.push({ code: 'envKeyInvalid', service: name, detail: env.key, level: 'error' })
      }
    }

    if (service.healthcheck.enabled && service.healthcheck.test.trim().length === 0) {
      issues.push({ code: 'healthcheckEmpty', service: name, level: 'error' })
      continue
    }
    // depends_on 只保证「先起」不保证「就绪」，缺健康检查时启动顺序不可靠 —— 提示而非报错
    if (!service.healthcheck.enabled && service.dependsOn.some((item) => item.trim().length > 0)) {
      issues.push({ code: 'healthcheckMissing', service: name, level: 'warn' })
    }
  }

  for (const [name, count] of nameCount) {
    if (count > 1) {
      issues.push({ code: 'serviceDuplicate', service: name, level: 'error' })
    }
  }

  const names = new Set(project.services.map((service) => service.name.trim()))

  for (const service of project.services) {
    for (const target of service.dependsOn
      .map((item) => item.trim())
      .filter((item) => item.length > 0)) {
      if (!names.has(target)) {
        issues.push({
          code: 'dependsMissing',
          service: service.name,
          detail: target,
          level: 'error',
        })
      }
    }
  }

  issues.push(...findDependencyCycles(project.services))

  return issues
}

/**
 * 找依赖环。
 *
 * compose 自身也不允许环（`dependency cycle detected`），这里提前报出来，
 * 并且只报**每条环一次**：从环上字典序最小的服务出发，避免 A→B→A 与 B→A→B 报两遍。
 */
function findDependencyCycles(services: ComposeService[]): ComposeIssue[] {
  const graph = new Map<string, string[]>()
  for (const service of services) {
    graph.set(
      service.name.trim(),
      service.dependsOn.map((item) => item.trim()).filter((item) => item.length > 0),
    )
  }

  const cycles: ComposeIssue[] = []
  const visited = new Set<string>()

  /** 深度优先找环，`stack` 记录当前路径 */
  const walk = (node: string, stack: string[]): void => {
    if (stack.includes(node)) {
      const start = stack.indexOf(node)
      const cycle = stack.slice(start)
      const smallest = [...cycle].sort()[0]!
      const key = `${smallest}:${cycle.length}`
      if (!visited.has(key)) {
        visited.add(key)
        cycles.push({
          code: 'dependsCycle',
          service: smallest,
          detail: [...cycle, node].join(' → '),
          level: 'error',
        })
      }
      return
    }
    for (const next of graph.get(node) ?? []) {
      walk(next, [...stack, node])
    }
  }

  for (const name of graph.keys()) {
    walk(name, [])
  }

  return cycles
}

/**
 * 生成 `docker-compose.yml`。
 *
 * 行数组 + 显式缩进拼装（不用模板字符串嵌套）：缩进层级是这份文件唯一的结构，
 * 用字符串拼接能让「哪行属于哪个块」在源码里一眼看出。
 */
export function generateCompose(project: ComposeProject): string {
  const lines: string[] = []

  if (project.name.trim().length > 0) {
    lines.push(`name: ${yamlScalar(project.name.trim())}`)
  }

  lines.push('services:')

  /** 需要写进顶层 `volumes:` 的命名卷（按出现顺序去重） */
  const namedVolumes: string[] = []

  for (const service of project.services) {
    const name = service.name.trim()
    lines.push(`  ${name}:`)
    lines.push(`    image: ${yamlScalar(service.image.trim())}`)

    if (service.containerName.trim().length > 0) {
      lines.push(`    container_name: ${yamlScalar(service.containerName.trim())}`)
    }

    lines.push(`    restart: ${service.restart}`)

    const ports = service.ports.map((spec) => spec.trim()).filter((spec) => spec.length > 0)
    if (ports.length > 0) {
      lines.push('    ports:')
      // 端口必须加引号：裸写 `3306:3306` 会被 YAML 当成六十进制整数
      for (const spec of ports) {
        lines.push(`      - ${JSON.stringify(spec)}`)
      }
    }

    const volumes = service.volumes.map((spec) => spec.trim()).filter((spec) => spec.length > 0)
    if (volumes.length > 0) {
      lines.push('    volumes:')
      for (const spec of volumes) {
        lines.push(`      - ${yamlScalar(spec)}`)
        const source = volumeSource(spec)
        if (isNamedVolume(source) && !namedVolumes.includes(source)) {
          namedVolumes.push(source)
        }
      }
    }

    const environment = service.environment.filter((item) => item.key.trim().length > 0)
    if (environment.length > 0) {
      lines.push('    environment:')
      for (const env of environment) {
        const key = env.key.trim()
        lines.push(
          env.value.length > 0
            ? `      ${key}: ${yamlScalar(env.value)}`
            : `      ${key}: ""`,
        )
      }
    }

    if (service.command.trim().length > 0) {
      lines.push(`    command: ${yamlScalar(service.command.trim())}`)
    }

    const dependsOn = service.dependsOn.map((item) => item.trim()).filter((item) => item.length > 0)
    if (dependsOn.length > 0) {
      lines.push('    depends_on:')
      for (const target of dependsOn) {
        lines.push(`      - ${yamlScalar(target)}`)
      }
    }

    if (service.healthcheck.enabled && service.healthcheck.test.trim().length > 0) {
      const healthcheck = service.healthcheck
      lines.push('    healthcheck:')
      // 数组形式而不是 `test: "..."` 字符串：Compose 需要知道用 CMD-SHELL 还是 CMD 执行
      lines.push(`      test: ${JSON.stringify(['CMD-SHELL', healthcheck.test.trim()])}`)
      lines.push(`      interval: ${yamlScalar(healthcheck.interval.trim() || '10s')}`)
      lines.push(`      timeout: ${yamlScalar(healthcheck.timeout.trim() || '5s')}`)
      lines.push(`      retries: ${Math.max(1, Math.round(healthcheck.retries))}`)
    }

    lines.push('')
  }

  if (namedVolumes.length > 0) {
    lines.push('volumes:')
    for (const volume of namedVolumes) {
      lines.push(`  ${volume}:`)
    }
  }

  return `${lines.join('\n').replace(/\n+$/, '')}\n`
}
