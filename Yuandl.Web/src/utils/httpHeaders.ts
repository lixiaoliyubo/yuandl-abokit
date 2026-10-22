/**
 * HTTP 头诊断（纯函数）
 * ----------------------------------------------------------------------------
 * 解决的是联调里最高频的那三个问题：
 *   1. **CORS 为什么不通** —— 不是"有 Access-Control-Allow-Origin 就行"，
 *      预检（OPTIONS）与实际请求的判定规则不同，凭据请求还不许 `*`；
 *   2. **缓存为什么没生效** —— `Cache-Control` 与 `Expires` 谁优先、`no-store` 与
 *      `no-cache` 差在哪，很多人反着记；
 *   3. **安全头缺了什么** —— CSP / HSTS / X-Content-Type-Options / Referrer-Policy 等的
 *      最低要求，扫一遍就能给出"该加哪条"。
 *
 * 实现要点：响应头可以有多条同名（`Set-Cookie`），所以内部一律存成
 * `Map<lowercase-name, string[]>`，不用 `Record<string, string>` —— 后者会丢值。
 */

/* -------------------------------------------------------------------------- */
/* 解析                                                                        */
/* -------------------------------------------------------------------------- */

/** 一条头 */
export interface HeaderEntry {
  /** 原样名称（保留大小写，展示用） */
  name: string
  /** 小写名称（判定用） */
  lower: string
  value: string
}

/** 解析结果 */
export interface ParsedHeaders {
  entries: HeaderEntry[]
  /** 小写名 → 值数组（同名多条） */
  map: Map<string, string[]>
  /** 状态行（若有） */
  statusLine: string
  /** 解析过程中的提示（如某行没有冒号） */
  problems: string[]
}

/**
 * 解析一段 HTTP 头文本。
 *
 * 容错点（都是真实粘贴场景）：
 *   - 整段带状态行（`HTTP/1.1 200 OK`）；
 *   - 行首行尾多余空白、`CRLF`/`LF` 混用；
 *   - 折行续行（以空格/tab 开头的行接到上一行）；
 *   - 多行重复（`Set-Cookie`）。
 */
export function parseHeaders(text: string): ParsedHeaders {
  const entries: HeaderEntry[] = []
  const problems: string[] = []
  let statusLine = ''

  const lines = text.replace(/\r\n/g, '\n').replace(/\r/g, '\n').split('\n')
  let pending: HeaderEntry | null = null

  for (const rawLine of lines) {
    const line = rawLine.replace(/\s+$/, '')
    if (!line.trim()) {
      continue
    }
    // 续行
    if (/^[ \t]/.test(rawLine) && pending) {
      pending.value = `${pending.value} ${line.trim()}`
      continue
    }
    if (/^HTTP\/\d(?:\.\d)?\s+\d{3}/i.test(line.trim())) {
      statusLine = line.trim()
      continue
    }
    const colon = line.indexOf(':')
    if (colon <= 0) {
      problems.push(`这一行没有冒号，已忽略：${line.slice(0, 80)}`)
      continue
    }
    const name = line.slice(0, colon).trim()
    const value = line.slice(colon + 1).trim()
    if (!/^[!#$%&'*+\-.^_`|~0-9A-Za-z]+$/.test(name)) {
      problems.push(`头名含非法字符，已忽略：${name.slice(0, 40)}`)
      continue
    }
    pending = { name, lower: name.toLowerCase(), value }
    entries.push(pending)
  }

  const map = new Map<string, string[]>()
  for (const entry of entries) {
    const list = map.get(entry.lower) ?? []
    list.push(entry.value)
    map.set(entry.lower, list)
  }

  return { entries, map, statusLine, problems }
}

/** 取第一个值（不存在返回 undefined） */
export function headerValue(parsed: ParsedHeaders, name: string): string | undefined {
  return parsed.map.get(name.toLowerCase())?.[0]
}

/* -------------------------------------------------------------------------- */
/* 诊断项                                                                      */
/* -------------------------------------------------------------------------- */

export type Severity = 'error' | 'warn' | 'info' | 'ok'

/** 一条诊断结论 */
export interface Diagnosis {
  /** 分组：cors / cache / security / general */
  group: 'cors' | 'cache' | 'security' | 'general'
  severity: Severity
  /** 标题（一句话结论） */
  title: string
  /** 详细解释（为什么、怎么改） */
  detail: string
  /** 相关头名 */
  headers: string[]
}

/* -------------------------------------------------------------------------- */
/* CORS                                                                        */
/* -------------------------------------------------------------------------- */

/**
 * CORS 判定。
 *
 * @param parsed       头
 * @param requestOrigin 本次请求的来源（如 `https://app.example.com`），留空则只做"配置自查"
 * @param credentials  请求是否带凭据（cookie / Authorization）
 */
export function diagnoseCors(parsed: ParsedHeaders, requestOrigin: string, credentials: boolean): Diagnosis[] {
  const out: Diagnosis[] = []
  const allowOrigin = headerValue(parsed, 'access-control-allow-origin')
  const allowCredentials = headerValue(parsed, 'access-control-allow-credentials')
  const allowMethods = headerValue(parsed, 'access-control-allow-methods')
  const allowHeaders = headerValue(parsed, 'access-control-allow-headers')
  const exposeHeaders = headerValue(parsed, 'access-control-expose-headers')
  const maxAge = headerValue(parsed, 'access-control-max-age')
  const varyHeader = headerValue(parsed, 'vary')

  if (!allowOrigin) {
    out.push({
      group: 'cors',
      severity: 'error',
      title: '缺少 Access-Control-Allow-Origin —— 浏览器会拦掉整个响应',
      detail:
        '跨域请求必须由服务端显式回这条头。注意：如果是预检（OPTIONS）响应，也要带；' +
        '只在 200 响应里加、预检不带，是最常见的错法。',
      headers: ['access-control-allow-origin'],
    })
    return out
  }

  // `*` 与凭据互斥
  if (allowOrigin === '*') {
    if (credentials) {
      out.push({
        group: 'cors',
        severity: 'error',
        title: '通配 `*` 与「带凭据」不能同时用',
        detail:
          '带 cookie / Authorization 时，Allow-Origin 必须是**具体来源**（如 https://app.example.com），' +
          '不能是 `*`，否则浏览器直接判失败。推荐做法：服务端回显请求的 Origin 并加 `Vary: Origin`。',
        headers: ['access-control-allow-origin', 'access-control-allow-credentials'],
      })
    } else {
      out.push({
        group: 'cors',
        severity: 'warn',
        title: 'Allow-Origin 用了通配 `*`',
        detail: '公开 API 没问题；只要以后要支持登录态（cookie），就必须改成回显具体 Origin。',
        headers: ['access-control-allow-origin'],
      })
    }
  } else if (requestOrigin && allowOrigin !== requestOrigin) {
    out.push({
      group: 'cors',
      severity: 'error',
      title: `Allow-Origin 与请求来源不一致（回的是 ${allowOrigin}）`,
      detail: `请求来自 ${requestOrigin}，服务端只允许 ${allowOrigin}。检查白名单配置是否漏了这个域名（含协议与端口，http/https、80/443 都算不同来源）。`,
      headers: ['access-control-allow-origin'],
    })
  } else if (!requestOrigin) {
    out.push({
      group: 'cors',
      severity: 'info',
      title: `Allow-Origin = ${allowOrigin}`,
      detail: '填入「请求来源」可以自动比对是否匹配（含协议与端口）。',
      headers: ['access-control-allow-origin'],
    })
  }

  if (allowCredentials === 'true') {
    out.push({
      group: 'cors',
      severity: allowOrigin === '*' ? 'error' : 'ok',
      title: '允许携带凭据（credentials: true）',
      detail:
        allowOrigin === '*'
          ? '如上报：改 Allow-Origin 为具体来源。'
          : '前端需要同时设置 `credentials: "include"`（fetch）或 `withCredentials = true`（axios），否则 cookie 依旧不带。',
      headers: ['access-control-allow-credentials'],
    })
  }

  if (allowMethods) {
    const methods = allowMethods.split(',').map((item) => item.trim().toUpperCase()).filter(Boolean)
    if (methods.includes('*')) {
      out.push({
        group: 'cors',
        severity: 'warn',
        title: 'Allow-Methods 写成 `*`',
        detail: '规范里 `*` 在带凭据请求下无效，且并非所有浏览器都支持。请逐项列出（GET, POST, PUT, DELETE…）。',
        headers: ['access-control-allow-methods'],
      })
    } else {
      out.push({
        group: 'cors',
        severity: 'ok',
        title: `预检允许方法：${methods.join(', ')}`,
        detail: '自定义方法（如 PATCH）要在这里列出，否则预检不放行。',
        headers: ['access-control-allow-methods'],
      })
    }
  } else {
    out.push({
      group: 'cors',
      severity: 'warn',
      title: '没有 Access-Control-Allow-Methods',
      detail:
        '简单请求（GET/POST + 常见头）不需要它；一旦用了 PUT/PATCH/DELETE，或自定义头，' +
        '浏览器会先发 OPTIONS 预检，这时必须回这条。',
      headers: ['access-control-allow-methods'],
    })
  }

  if (allowHeaders) {
    const headers = allowHeaders.split(',').map((item) => item.trim())
    out.push({
      group: 'cors',
      severity: 'ok',
      title: `预检允许请求头：${headers.slice(0, 8).join(', ')}${headers.length > 8 ? ' …' : ''}`,
      detail: '带 `Authorization` 或自定义头（如 `X-Tenant`）时，必须在这里列出，大小写不敏感。',
      headers: ['access-control-allow-headers'],
    })
  }

  if (exposeHeaders) {
    out.push({
      group: 'cors',
      severity: 'info',
      title: `前端可读的响应头：${exposeHeaders}`,
      detail:
        '默认情况下 JS 只能读到 6 个"安全"头（Cache-Control / Content-Language / Content-Type / Expires / Last-Modified / Pragma）。' +
        '读不到自定义头（如 X-Total-Count、Content-Disposition）就是漏了这条。',
      headers: ['access-control-expose-headers'],
    })
  } else {
    out.push({
      group: 'cors',
      severity: 'info',
      title: '未暴露自定义响应头（Expose-Headers 缺失）',
      detail: '如果前端需要读 X-Total-Count / Content-Disposition 之类的头，必须显式暴露，否则在 JS 里拿到 null。',
      headers: ['access-control-expose-headers'],
    })
  }

  if (maxAge) {
    const seconds = Number.parseInt(maxAge, 10)
    out.push({
      group: 'cors',
      severity: seconds > 86400 ? 'warn' : 'info',
      title: `预检结果缓存 ${maxAge} 秒`,
      detail:
        seconds > 86400
          ? '超过 24 小时的缓存会让"改了 CORS 配置却不生效"变成排查噩梦，建议不超过 86400。'
          : '缓存期间浏览器不会再发 OPTIONS，改配置后需要清缓存才生效。',
      headers: ['access-control-max-age'],
    })
  }

  // Vary: Origin
  if (allowOrigin !== '*' && !(varyHeader ?? '').toLowerCase().includes('origin')) {
    out.push({
      group: 'cors',
      severity: 'warn',
      title: '回显了具体 Origin 但没加 `Vary: Origin`',
      detail:
        '中间有 CDN / Nginx 缓存时，不同来源会拿到同一份（别人的）Origin，表现为"我这边好、同事那边 403"。' +
        '回显 Origin 就必须同时回 `Vary: Origin`。',
      headers: ['vary', 'access-control-allow-origin'],
    })
  }

  return out
}

/* -------------------------------------------------------------------------- */
/* 缓存                                                                        */
/* -------------------------------------------------------------------------- */

/** 缓存诊断 */
export function diagnoseCache(parsed: ParsedHeaders): Diagnosis[] {
  const out: Diagnosis[] = []
  const cacheControl = headerValue(parsed, 'cache-control')
  const expires = headerValue(parsed, 'expires')
  const etag = headerValue(parsed, 'etag')
  const lastModified = headerValue(parsed, 'last-modified')
  const age = headerValue(parsed, 'age')
  const vary = headerValue(parsed, 'vary')
  const pragma = headerValue(parsed, 'pragma')

  if (cacheControl) {
    const directives = cacheControl
      .split(',')
      .map((item) => item.trim().toLowerCase())
      .filter(Boolean)
    const has = (name: string) => directives.some((item) => item === name || item.startsWith(`${name}=`))

    if (has('no-store')) {
      out.push({
        group: 'cache',
        severity: 'ok',
        title: 'no-store —— 完全不缓存',
        detail: '敏感接口（登录、支付、个人信息）应当用它，比 no-cache 更彻底。',
        headers: ['cache-control'],
      })
    } else if (has('no-cache')) {
      out.push({
        group: 'cache',
        severity: 'ok',
        title: 'no-cache —— 可以存，但每次都要回源验证',
        detail:
          '⚠️ 常见误解：no-cache **不是**"不缓存"。它允许本地存副本，只是每次使用前必须带 ETag/Last-Modified 去问服务端。' +
          '要真的不存，用 no-store。',
        headers: ['cache-control'],
      })
    }

    const maxAgeMatch = /max-age\s*=\s*(\d+)/.exec(cacheControl)
    if (maxAgeMatch) {
      const seconds = Number(maxAgeMatch[1])
      out.push({
        group: 'cache',
        severity: 'info',
        title: `max-age = ${seconds} 秒（约 ${(seconds / 3600).toFixed(1)} 小时）`,
        detail:
          seconds === 0
            ? 'max-age=0 等同于每次都回源验证，但比不上 no-cache 语义明确。'
            : '页面 HTML 通常 0–300 秒，带指纹的静态资源可以一年（31536000）+ immutable。',
        headers: ['cache-control'],
      })
    }

    if (has('private')) {
      out.push({
        group: 'cache',
        severity: 'info',
        title: 'private —— 只允许浏览器缓存，CDN 不能存',
        detail: '用户相关的响应必须带 private，否则会被 CDN 缓存给别人看。',
        headers: ['cache-control'],
      })
    }
    if (has('immutable')) {
      out.push({
        group: 'cache',
        severity: 'ok',
        title: 'immutable —— 有效期内连刷新都不回源',
        detail: '只适合带内容指纹的文件名（app.3f2a1b.js）。文件名不变时千万别加。',
        headers: ['cache-control'],
      })
    }
    if (has('must-revalidate')) {
      out.push({ group: 'cache', severity: 'info', title: 'must-revalidate', detail: '过期后必须回源验证，不允许用过期副本。', headers: ['cache-control'] })
    }
  } else if (!expires) {
    out.push({
      group: 'cache',
      severity: 'warn',
      title: '既没有 Cache-Control 也没有 Expires',
      detail:
        '浏览器会按启发式规则（通常是 Last-Modified 距今的 10%）自行决定缓存多久，行为不可控。' +
        '生产环境应当显式声明。',
      headers: ['cache-control', 'expires'],
    })
  }

  if (cacheControl && expires) {
    out.push({
      group: 'cache',
      severity: 'info',
      title: 'Cache-Control 与 Expires 同时存在',
      detail: '两者并存时 Cache-Control 优先，Expires 是给老代理看的兜底，可以保留但别指望它生效。',
      headers: ['cache-control', 'expires'],
    })
  }

  if (etag) {
    out.push({
      group: 'cache',
      severity: 'ok',
      title: `ETag 存在（${etag}）`,
      detail: '强校验器，支持 304 协商缓存。注意：多台机器生成的 ETag 要一致，否则负载均衡下会反复 200。',
      headers: ['etag'],
    })
  } else if (lastModified) {
    out.push({
      group: 'cache',
      severity: 'info',
      title: `只有 Last-Modified（${lastModified}）`,
      detail: '弱校验器，精度只到秒。文件系统写入太频繁时容易被误判"没改"，建议同时给 ETag。',
      headers: ['last-modified'],
    })
  }

  if (age) {
    out.push({
      group: 'cache',
      severity: 'info',
      title: `Age: ${age} —— 这份响应已在缓存里放了 ${age} 秒`,
      detail: '有 Age 说明命中了 CDN / 反向缓存，排查"内容没更新"时先看它。',
      headers: ['age'],
    })
  }

  if (vary && !vary.toLowerCase().includes('accept-encoding') && /gzip|br|deflate/i.test(vary)) {
    out.push({
      group: 'cache',
      severity: 'warn',
      title: 'Vary 里疑似把 Accept-Encoding 写错',
      detail: '按 Accept-Encoding 变体缓存会撑爆缓存键。若服务端已按 Content-Encoding 处理，Vary 一般不需要它。',
      headers: ['vary'],
    })
  }

  if (pragma && !cacheControl) {
    out.push({
      group: 'cache',
      severity: 'info',
      title: '只有 Pragma: no-cache（HTTP/1.0 遗留）',
      detail: '现代客户端优先看 Cache-Control。只写 Pragma 在部分 CDN 上不生效。',
      headers: ['pragma'],
    })
  }

  return out
}

/* -------------------------------------------------------------------------- */
/* 安全头                                                                      */
/* -------------------------------------------------------------------------- */

interface SecurityRule {
  header: string
  /** 缺失时的严重级别 */
  missing: Severity
  /** 标题 */
  title: string
  /** 推荐值 */
  recommend: string
  /** 为什么要加 */
  why: string
  /** 逐条校验（返回问题描述，null 表示通过） */
  check?: (value: string) => string | null
  /** 适用于页面响应还是 API 响应 */
  scope: 'page' | 'api' | 'both'
}

const SECURITY_RULES: SecurityRule[] = [
  {
    header: 'content-security-policy',
    missing: 'warn',
    title: 'CSP（内容安全策略）',
    recommend: "default-src 'self'; img-src 'self' data:; script-src 'self' 'nonce-…'",
    why: 'XSS 的最后一道闸。没有 CSP 时，一个注入点就能执行任意脚本。',
    scope: 'page',
    check: (value) => {
      if (/unsafe-inline/i.test(value) && /script-src/i.test(value)) {
        return "script-src 里含 'unsafe-inline' —— 基本抵消了对内联脚本的防护"
      }
      if (/unsafe-eval/i.test(value)) {
        return "含 'unsafe-eval' —— 允许 eval/new Function，风险显著"
      }
      if (!/default-src|script-src/i.test(value)) {
        return '没有 default-src 或 script-src，策略几乎不起作用'
      }
      return null
    },
  },
  {
    header: 'strict-transport-security',
    missing: 'warn',
    title: 'HSTS（强制 HTTPS）',
    recommend: 'max-age=31536000; includeSubDomains',
    why: '告诉浏览器"以后这个域名只用 HTTPS"，防止降级劫持与证书错误时的"继续访问"。',
    scope: 'page',
    check: (value) => {
      const match = /max-age\s*=\s*(\d+)/i.exec(value)
      if (!match) {
        return '缺少 max-age'
      }
      const seconds = Number(match[1])
      if (seconds < 15552000) {
        return `max-age=${seconds} 偏短（HSTS 预加载要求至少 31536000，一年）`
      }
      return null
    },
  },
  {
    header: 'x-content-type-options',
    missing: 'warn',
    title: 'X-Content-Type-Options: nosniff',
    recommend: 'nosniff',
    why: '阻止浏览器"猜"内容类型 —— 否则一个被上传的 .txt 可能被当 HTML/JS 执行。',
    scope: 'both',
    check: (value) => (value.trim().toLowerCase() === 'nosniff' ? null : `值为 ${value}，应当就是 nosniff`),
  },
  {
    header: 'x-frame-options',
    missing: 'warn',
    title: 'X-Frame-Options / CSP frame-ancestors',
    recommend: 'DENY 或 SAMEORIGIN',
    why: '防点击劫持（把站点嵌进攻击者的 iframe 里诱导点击）。CSP 的 frame-ancestors 更新，两者可并存。',
    scope: 'page',
    check: (value) => {
      const lower = value.trim().toLowerCase()
      if (lower === 'allowall' || lower === 'allow-from *') {
        return '设成允许任何来源，等于没设'
      }
      if (!['deny', 'sameorigin', 'allow-from'].some((item) => lower.startsWith(item))) {
        return `无法识别的值 ${value}`
      }
      return null
    },
  },
  {
    header: 'referrer-policy',
    missing: 'info',
    title: 'Referrer-Policy',
    recommend: 'strict-origin-when-cross-origin',
    why: '控制跳转时泄露多少来源信息；默认值会带完整 URL（含查询串里的 token）。',
    scope: 'page',
    check: (value) => (/(unsafe-url|no-referrer-when-downgrade)/i.test(value) ? `当前值 ${value} 会在降级时泄露完整 URL` : null),
  },
  {
    header: 'permissions-policy',
    missing: 'info',
    title: 'Permissions-Policy',
    recommend: 'geolocation=(), camera=(), microphone=()',
    why: '显式关掉不需要的浏览器能力（定位/摄像头/麦克风），缩小被利用面。',
    scope: 'page',
  },
  {
    header: 'cross-origin-opener-policy',
    missing: 'info',
    title: 'Cross-Origin-Opener-Policy（COOP）',
    recommend: 'same-origin',
    why: '隔离浏览上下文，防 Spectre 类侧信道；也是启用 SharedArrayBuffer 的前提之一。',
    scope: 'page',
  },
  {
    header: 'x-xss-protection',
    missing: 'ok',
    title: 'X-XSS-Protection',
    recommend: '0（或不发）',
    why: '已被废弃；设成 1 反而在某些旧浏览器引入新问题。如果看到 `1; mode=block`，建议改成 `0`。',
    scope: 'page',
    check: (value) => (/^\s*1/.test(value) ? '值以 1 开头 —— 这个头已废弃，建议改 0 或移除' : null),
  },
]

/** 安全头诊断 */
export function diagnoseSecurity(parsed: ParsedHeaders): Diagnosis[] {
  const out: Diagnosis[] = []
  for (const rule of SECURITY_RULES) {
    const value = headerValue(parsed, rule.header)
    if (!value) {
      if (rule.missing === 'ok') {
        continue
      }
      out.push({
        group: 'security',
        severity: rule.missing,
        title: `缺少 ${rule.title}`,
        detail: `建议：\`${rule.recommend}\`。${rule.why}`,
        headers: [rule.header],
      })
      continue
    }
    const problem = rule.check?.(value) ?? null
    if (problem) {
      out.push({
        group: 'security',
        severity: 'warn',
        title: `${rule.title} 配置有待改进`,
        detail: `${problem}。建议：\`${rule.recommend}\`。`,
        headers: [rule.header],
      })
    } else {
      out.push({
        group: 'security',
        severity: 'ok',
        title: `${rule.title} 已配置`,
        detail: `当前值：\`${value}\``,
        headers: [rule.header],
      })
    }
  }

  // 泄露类头
  const leaks: Array<{ header: string; why: string }> = [
    { header: 'server', why: '会暴露服务器软件与版本，攻击者据此挑对应漏洞' },
    { header: 'x-powered-by', why: '暴露框架（Express / ASP.NET），同样给了攻击者线索' },
    { header: 'x-aspnet-version', why: '暴露 .NET 版本' },
    { header: 'x-aspnetmvc-version', why: '暴露 MVC 版本' },
  ]
  const found = leaks.filter((item) => headerValue(parsed, item.header))
  if (found.length > 0) {
    out.push({
      group: 'security',
      severity: 'info',
      title: `有 ${found.length} 个响应头泄露了技术栈`,
      detail: found.map((item) => `${item.header}：${item.why}`).join('；') + '。生产环境建议关掉或在网关层删掉。',
      headers: found.map((item) => item.header),
    })
  }

  return out
}

/* -------------------------------------------------------------------------- */
/* 通用 / 内容协商                                                              */
/* -------------------------------------------------------------------------- */

export function diagnoseGeneral(parsed: ParsedHeaders): Diagnosis[] {
  const out: Diagnosis[] = []
  const contentType = headerValue(parsed, 'content-type')
  const contentEncoding = headerValue(parsed, 'content-encoding')
  const contentLength = headerValue(parsed, 'content-length')
  const transferEncoding = headerValue(parsed, 'transfer-encoding')
  const setCookie = parsed.map.get('set-cookie') ?? []
  const location = headerValue(parsed, 'location')

  if (contentType) {
    if (!/charset=/i.test(contentType) && /^text\/|application\/(json|javascript|xml)/i.test(contentType)) {
      out.push({
        group: 'general',
        severity: 'warn',
        title: `Content-Type 缺少 charset（${contentType}）`,
        detail:
          '中文乱码最常见的成因。浏览器会按启发式猜（常常猜成 windows-1252/GBK）。' +
          'JSON 虽然规范要求 UTF-8，但显式写 `application/json; charset=utf-8` 更稳。',
        headers: ['content-type'],
      })
    } else {
      out.push({ group: 'general', severity: 'ok', title: `Content-Type: ${contentType}`, detail: '类型声明完整。', headers: ['content-type'] })
    }
  }

  if (contentEncoding) {
    out.push({
      group: 'general',
      severity: 'info',
      title: `已压缩：${contentEncoding}`,
      detail: '`br` 比 `gzip` 平均再省 15–20%，现代浏览器都支持；不要对图片/视频再压（已经压过了）。',
      headers: ['content-encoding'],
    })
  }

  if (contentLength && transferEncoding) {
    out.push({
      group: 'general',
      severity: 'warn',
      title: 'Content-Length 与 Transfer-Encoding 同时存在',
      detail: '按 RFC 两者互斥（Transfer-Encoding 优先，Content-Length 必须被忽略）。同时出现常是中间代理把两者都透传了，' +
        '极端情况下可能导致请求走私，建议在网关层去掉其一。',
      headers: ['content-length', 'transfer-encoding'],
    })
  }

  const cookies = setCookie
  if (cookies.length > 0) {
    const insecure = cookies.filter((item) => !/;\s*secure/i.test(item))
    const noHttpOnly = cookies.filter((item) => !/;\s*httponly/i.test(item))
    const noSameSite = cookies.filter((item) => !/;\s*samesite/i.test(item))
    if (insecure.length > 0) {
      out.push({
        group: 'security',
        severity: 'warn',
        title: `${insecure.length} 个 Set-Cookie 没加 Secure`,
        detail: '没有 Secure 的 cookie 会在 http 请求里明文发送。生产环境（HTTPS）必须加。',
        headers: ['set-cookie'],
      })
    }
    if (noHttpOnly.length > 0) {
      out.push({
        group: 'security',
        severity: 'warn',
        title: `${noHttpOnly.length} 个 Set-Cookie 没加 HttpOnly`,
        detail: '不加 HttpOnly 的 cookie 能被 JS 读到，XSS 一旦成功就能直接偷走会话。会话 cookie 必须加。',
        headers: ['set-cookie'],
      })
    }
    if (noSameSite.length > 0) {
      out.push({
        group: 'security',
        severity: 'info',
        title: `${noSameSite.length} 个 Set-Cookie 没显式写 SameSite`,
        detail:
          '未声明时 Chrome 默认按 Lax 处理（跨站 POST 不带 cookie）。如果前端是跨域调接口，需要 `SameSite=None; Secure`，' +
          '否则会表现为"登录了但接口 401"。',
        headers: ['set-cookie'],
      })
    }
  }

  if (location && !parsed.statusLine) {
    out.push({
      group: 'general',
      severity: 'info',
      title: `存在 Location：${location}`,
      detail: '说明这是重定向响应（3xx）。前端 fetch 默认会自动跟随，跨域重定向需要服务端在最终响应上也带 CORS 头。',
      headers: ['location'],
    })
  }

  return out
}

/* -------------------------------------------------------------------------- */
/* 汇总                                                                        */
/* -------------------------------------------------------------------------- */

/** 一次诊断的全部结论 */
export interface DiagnoseResult {
  parsed: ParsedHeaders
  diagnoses: Diagnosis[]
  /** 各严重级别计数 */
  counts: Record<Severity, number>
  /** 用到的头名集合（用于"已识别 N / 共 M 条"） */
  knownHeaders: string[]
  unknownHeaders: string[]
}

/** 常见头名（用于区分"认得的头"与"自定义头"） */
const KNOWN_HEADERS = new Set([
  'content-type', 'content-length', 'content-encoding', 'content-language', 'content-disposition', 'content-range',
  'transfer-encoding', 'connection', 'keep-alive', 'date', 'server', 'vary', 'age', 'via', 'cache-control', 'pragma',
  'expires', 'etag', 'last-modified', 'location', 'set-cookie', 'www-authenticate', 'retry-after', 'allow',
  'access-control-allow-origin', 'access-control-allow-credentials', 'access-control-allow-methods',
  'access-control-allow-headers', 'access-control-expose-headers', 'access-control-max-age',
  'access-control-request-method', 'access-control-request-headers',
  'strict-transport-security', 'content-security-policy', 'x-content-type-options', 'x-frame-options',
  'referrer-policy', 'permissions-policy', 'cross-origin-opener-policy', 'cross-origin-embedder-policy',
  'cross-origin-resource-policy', 'x-xss-protection', 'x-powered-by', 'x-aspnet-version',
])

/**
 * 全面诊断。
 *
 * @param text          粘贴的头文本
 * @param requestOrigin 请求来源（用于 CORS 比对；留空只做配置自查）
 * @param credentials   是否带凭据
 */
export function diagnose(text: string, requestOrigin = '', credentials = false): DiagnoseResult {
  const parsed = parseHeaders(text)
  const diagnoses = [
    ...diagnoseCors(parsed, requestOrigin.trim(), credentials),
    ...diagnoseCache(parsed),
    ...diagnoseSecurity(parsed),
    ...diagnoseGeneral(parsed),
  ]
  const counts: Record<Severity, number> = { error: 0, warn: 0, info: 0, ok: 0 }
  for (const item of diagnoses) {
    counts[item.severity]++
  }
  const knownHeaders: string[] = []
  const unknownHeaders: string[] = []
  for (const name of parsed.map.keys()) {
    if (KNOWN_HEADERS.has(name) || name.startsWith('x-')) {
      knownHeaders.push(name)
    } else {
      unknownHeaders.push(name)
    }
  }
  return { parsed, diagnoses, counts, knownHeaders, unknownHeaders }
}

/* -------------------------------------------------------------------------- */
/* 示例                                                                        */
/* -------------------------------------------------------------------------- */

export const DEMO_HEADERS_CORS_FAIL = `HTTP/1.1 200 OK
Content-Type: application/json
Access-Control-Allow-Origin: *
Access-Control-Allow-Credentials: true
Cache-Control: no-cache
Server: nginx/1.18.0
X-Powered-By: Express

`

export const DEMO_HEADERS_GOOD = `HTTP/1.1 200 OK
Content-Type: application/json; charset=utf-8
Content-Encoding: br
Cache-Control: private, max-age=0, must-revalidate
ETag: W/"3f2a1b9c"
Vary: Accept-Encoding, Origin
Access-Control-Allow-Origin: https://app.example.com
Access-Control-Allow-Credentials: true
Access-Control-Allow-Methods: GET, POST, PUT, PATCH, DELETE, OPTIONS
Access-Control-Allow-Headers: Authorization, Content-Type, X-Tenant
Access-Control-Expose-Headers: X-Total-Count
Access-Control-Max-Age: 600
Strict-Transport-Security: max-age=31536000; includeSubDomains
X-Content-Type-Options: nosniff
X-Frame-Options: SAMEORIGIN
Referrer-Policy: strict-origin-when-cross-origin
Content-Security-Policy: default-src 'self'; script-src 'self'; object-src 'none'
Set-Cookie: session=abc123; Path=/; Secure; HttpOnly; SameSite=Lax

`
