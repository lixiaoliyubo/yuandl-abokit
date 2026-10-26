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
 *
 * 🔴 i18n 说明：本文件的诊断文案走 `translate()`（非组件翻译入口）取词条。
 *    `translate()` 内部调 `i18n.global.t()`，而它在响应式上下文（computed）里
 *    会**跟踪 locale** —— 所以诊断结果能随语言切换即时刷新。
 */

import { translate } from '@/locales'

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
      problems.push(translate('pages.httpHeaders.parse.noColon', { line: line.slice(0, 80) }))
      continue
    }
    const name = line.slice(0, colon).trim()
    const value = line.slice(colon + 1).trim()
    if (!/^[!#$%&'*+\-.^_`|~0-9A-Za-z]+$/.test(name)) {
      problems.push(translate('pages.httpHeaders.parse.illegalName', { name: name.slice(0, 40) }))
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
      title: translate('pages.httpHeaders.diag.corsMissingOriginTitle'),
      detail: translate('pages.httpHeaders.diag.corsMissingOriginDetail'),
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
        title: translate('pages.httpHeaders.diag.corsWildcardWithCredentialsTitle'),
        detail: translate('pages.httpHeaders.diag.corsWildcardWithCredentialsDetail'),
        headers: ['access-control-allow-origin', 'access-control-allow-credentials'],
      })
    } else {
      out.push({
        group: 'cors',
        severity: 'warn',
        title: translate('pages.httpHeaders.diag.corsWildcardTitle'),
        detail: translate('pages.httpHeaders.diag.corsWildcardDetail'),
        headers: ['access-control-allow-origin'],
      })
    }
  } else if (requestOrigin && allowOrigin !== requestOrigin) {
    out.push({
      group: 'cors',
      severity: 'error',
      title: translate('pages.httpHeaders.diag.corsOriginMismatchTitle', { value: allowOrigin }),
      detail: translate('pages.httpHeaders.diag.corsOriginMismatchDetail', { origin: requestOrigin, value: allowOrigin }),
      headers: ['access-control-allow-origin'],
    })
  } else if (!requestOrigin) {
    out.push({
      group: 'cors',
      severity: 'info',
      title: translate('pages.httpHeaders.diag.corsOriginValueTitle', { value: allowOrigin }),
      detail: translate('pages.httpHeaders.diag.corsOriginValueDetail'),
      headers: ['access-control-allow-origin'],
    })
  }

  if (allowCredentials === 'true') {
    out.push({
      group: 'cors',
      severity: allowOrigin === '*' ? 'error' : 'ok',
      title: translate('pages.httpHeaders.diag.corsCredentialsTitle'),
      detail: allowOrigin === '*'
        ? translate('pages.httpHeaders.diag.corsCredentialsDetailWildcard')
        : translate('pages.httpHeaders.diag.corsCredentialsDetailOk'),
      headers: ['access-control-allow-credentials'],
    })
  }

  if (allowMethods) {
    const methods = allowMethods.split(',').map((item) => item.trim().toUpperCase()).filter(Boolean)
    if (methods.includes('*')) {
      out.push({
        group: 'cors',
        severity: 'warn',
        title: translate('pages.httpHeaders.diag.corsMethodsWildcardTitle'),
        detail: translate('pages.httpHeaders.diag.corsMethodsWildcardDetail'),
        headers: ['access-control-allow-methods'],
      })
    } else {
      out.push({
        group: 'cors',
        severity: 'ok',
        title: translate('pages.httpHeaders.diag.corsMethodsListTitle', { methods: methods.join(', ') }),
        detail: translate('pages.httpHeaders.diag.corsMethodsListDetail'),
        headers: ['access-control-allow-methods'],
      })
    }
  } else {
    out.push({
      group: 'cors',
      severity: 'warn',
      title: translate('pages.httpHeaders.diag.corsMethodsMissingTitle'),
      detail: translate('pages.httpHeaders.diag.corsMethodsMissingDetail'),
      headers: ['access-control-allow-methods'],
    })
  }

  if (allowHeaders) {
    const headers = allowHeaders.split(',').map((item) => item.trim())
    out.push({
      group: 'cors',
      severity: 'ok',
      title: translate('pages.httpHeaders.diag.corsHeadersListTitle', {
        headers: `${headers.slice(0, 8).join(', ')}${headers.length > 8 ? ' …' : ''}`,
      }),
      detail: translate('pages.httpHeaders.diag.corsHeadersListDetail'),
      headers: ['access-control-allow-headers'],
    })
  }

  if (exposeHeaders) {
    out.push({
      group: 'cors',
      severity: 'info',
      title: translate('pages.httpHeaders.diag.corsExposeTitle', { value: exposeHeaders }),
      detail: translate('pages.httpHeaders.diag.corsExposeDetail'),
      headers: ['access-control-expose-headers'],
    })
  } else {
    out.push({
      group: 'cors',
      severity: 'info',
      title: translate('pages.httpHeaders.diag.corsNoExposeTitle'),
      detail: translate('pages.httpHeaders.diag.corsNoExposeDetail'),
      headers: ['access-control-expose-headers'],
    })
  }

  if (maxAge) {
    const seconds = Number.parseInt(maxAge, 10)
    out.push({
      group: 'cors',
      severity: seconds > 86400 ? 'warn' : 'info',
      title: translate('pages.httpHeaders.diag.corsMaxAgeTitle', { seconds: maxAge }),
      detail: seconds > 86400
        ? translate('pages.httpHeaders.diag.corsMaxAgeDetailLong')
        : translate('pages.httpHeaders.diag.corsMaxAgeDetailShort'),
      headers: ['access-control-max-age'],
    })
  }

  // Vary: Origin
  if (allowOrigin !== '*' && !(varyHeader ?? '').toLowerCase().includes('origin')) {
    out.push({
      group: 'cors',
      severity: 'warn',
      title: translate('pages.httpHeaders.diag.corsVaryTitle'),
      detail: translate('pages.httpHeaders.diag.corsVaryDetail'),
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
    /** 判断是否有。 */
    const has = (name: string) => directives.some((item) => item === name || item.startsWith(`${name}=`))

    if (has('no-store')) {
      out.push({
        group: 'cache',
        severity: 'ok',
        title: translate('pages.httpHeaders.diag.cacheNoStoreTitle'),
        detail: translate('pages.httpHeaders.diag.cacheNoStoreDetail'),
        headers: ['cache-control'],
      })
    } else if (has('no-cache')) {
      out.push({
        group: 'cache',
        severity: 'ok',
        title: translate('pages.httpHeaders.diag.cacheNoCacheTitle'),
        detail: translate('pages.httpHeaders.diag.cacheNoCacheDetail'),
        headers: ['cache-control'],
      })
    }

    const maxAgeMatch = /max-age\s*=\s*(\d+)/.exec(cacheControl)
    if (maxAgeMatch) {
      const seconds = Number(maxAgeMatch[1])
      out.push({
        group: 'cache',
        severity: 'info',
        title: translate('pages.httpHeaders.diag.cacheMaxAgeTitle', {
          seconds,
          hours: (seconds / 3600).toFixed(1),
        }),
        detail: seconds === 0
          ? translate('pages.httpHeaders.diag.cacheMaxAgeDetailZero')
          : translate('pages.httpHeaders.diag.cacheMaxAgeDetailNormal'),
        headers: ['cache-control'],
      })
    }

    if (has('private')) {
      out.push({
        group: 'cache',
        severity: 'info',
        title: translate('pages.httpHeaders.diag.cachePrivateTitle'),
        detail: translate('pages.httpHeaders.diag.cachePrivateDetail'),
        headers: ['cache-control'],
      })
    }
    if (has('immutable')) {
      out.push({
        group: 'cache',
        severity: 'ok',
        title: translate('pages.httpHeaders.diag.cacheImmutableTitle'),
        detail: translate('pages.httpHeaders.diag.cacheImmutableDetail'),
        headers: ['cache-control'],
      })
    }
    if (has('must-revalidate')) {
      out.push({
        group: 'cache',
        severity: 'info',
        title: translate('pages.httpHeaders.diag.cacheMustRevalidateTitle'),
        detail: translate('pages.httpHeaders.diag.cacheMustRevalidateDetail'),
        headers: ['cache-control'],
      })
    }
  } else if (!expires) {
    out.push({
      group: 'cache',
      severity: 'warn',
      title: translate('pages.httpHeaders.diag.cacheNoDirectiveTitle'),
      detail: translate('pages.httpHeaders.diag.cacheNoDirectiveDetail'),
      headers: ['cache-control', 'expires'],
    })
  }

  if (cacheControl && expires) {
    out.push({
      group: 'cache',
      severity: 'info',
      title: translate('pages.httpHeaders.diag.cacheBothTitle'),
      detail: translate('pages.httpHeaders.diag.cacheBothDetail'),
      headers: ['cache-control', 'expires'],
    })
  }

  if (etag) {
    out.push({
      group: 'cache',
      severity: 'ok',
      title: translate('pages.httpHeaders.diag.cacheEtagTitle', { value: etag }),
      detail: translate('pages.httpHeaders.diag.cacheEtagDetail'),
      headers: ['etag'],
    })
  } else if (lastModified) {
    out.push({
      group: 'cache',
      severity: 'info',
      title: translate('pages.httpHeaders.diag.cacheLastModifiedTitle', { value: lastModified }),
      detail: translate('pages.httpHeaders.diag.cacheLastModifiedDetail'),
      headers: ['last-modified'],
    })
  }

  if (age) {
    out.push({
      group: 'cache',
      severity: 'info',
      title: translate('pages.httpHeaders.diag.cacheAgeTitle', { value: age, seconds: age }),
      detail: translate('pages.httpHeaders.diag.cacheAgeDetail'),
      headers: ['age'],
    })
  }

  if (vary && !vary.toLowerCase().includes('accept-encoding') && /gzip|br|deflate/i.test(vary)) {
    out.push({
      group: 'cache',
      severity: 'warn',
      title: translate('pages.httpHeaders.diag.cacheVaryEncodingTitle'),
      detail: translate('pages.httpHeaders.diag.cacheVaryEncodingDetail'),
      headers: ['vary'],
    })
  }

  if (pragma && !cacheControl) {
    out.push({
      group: 'cache',
      severity: 'info',
      title: translate('pages.httpHeaders.diag.cachePragmaOnlyTitle'),
      detail: translate('pages.httpHeaders.diag.cachePragmaOnlyDetail'),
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
  /** 规则名（词条 key 后缀，拼在 `pages.httpHeaders.security.` 之后） */
  titleKey: string
  /** 推荐值（技术字面量，原样展示） */
  recommend: string
  /**
   * 推荐值的**完整成品文案**（词条 key 后缀，拼在 `pages.httpHeaders.security.` 之后）。
   * 有它时优先于 `recommend` —— 用于推荐值本身带说明的情况（如「0 或不发」）。
   */
  recommendKey?: string
  /** 为什么要加（词条 key 后缀，拼在 `pages.httpHeaders.security.` 之后） */
  whyKey: string
  /** 逐条校验（返回问题描述的词条 key 后缀，null 表示通过） */
  check?: (value: string) => string | null
  /** 适用于页面响应还是 API 响应 */
  scope: 'page' | 'api' | 'both'
}

const SECURITY_RULES: SecurityRule[] = [
  {
    header: 'content-security-policy',
    missing: 'warn',
    titleKey: 'cspTitle',
    recommend: "default-src 'self'; img-src 'self' data:; script-src 'self' 'nonce-…'",
    whyKey: 'cspWhy',
    scope: 'page',
    check: (value) => {
      if (/unsafe-inline/i.test(value) && /script-src/i.test(value)) {
        return 'cspUnsafeInline'
      }
      if (/unsafe-eval/i.test(value)) {
        return 'cspUnsafeEval'
      }
      if (!/default-src|script-src/i.test(value)) {
        return 'cspNoDirective'
      }
      return null
    },
  },
  {
    header: 'strict-transport-security',
    missing: 'warn',
    titleKey: 'hstsTitle',
    recommend: 'max-age=31536000; includeSubDomains',
    whyKey: 'hstsWhy',
    scope: 'page',
    check: (value) => {
      const match = /max-age\s*=\s*(\d+)/i.exec(value)
      if (!match) {
        return 'hstsNoMaxAge'
      }
      const seconds = Number(match[1])
      if (seconds < 15552000) {
        return 'hstsMaxAgeShort'
      }
      return null
    },
  },
  {
    header: 'x-content-type-options',
    missing: 'warn',
    titleKey: 'nosniffTitle',
    recommend: 'nosniff',
    whyKey: 'nosniffWhy',
    scope: 'both',
    check: (value) => (value.trim().toLowerCase() === 'nosniff' ? null : 'nosniffBadValue'),
  },
  {
    header: 'x-frame-options',
    missing: 'warn',
    titleKey: 'frameTitle',
    recommend: 'DENY or SAMEORIGIN',
    whyKey: 'frameWhy',
    scope: 'page',
    check: (value) => {
      const lower = value.trim().toLowerCase()
      if (lower === 'allowall' || lower === 'allow-from *') {
        return 'frameAllowAll'
      }
      if (!['deny', 'sameorigin', 'allow-from'].some((item) => lower.startsWith(item))) {
        return 'frameUnknownValue'
      }
      return null
    },
  },
  {
    header: 'referrer-policy',
    missing: 'info',
    titleKey: 'referrerTitle',
    recommend: 'strict-origin-when-cross-origin',
    whyKey: 'referrerWhy',
    scope: 'page',
    check: (value) => (/(unsafe-url|no-referrer-when-downgrade)/i.test(value) ? 'referrerUnsafe' : null),
  },
  {
    header: 'permissions-policy',
    missing: 'info',
    titleKey: 'permissionsTitle',
    recommend: 'geolocation=(), camera=(), microphone=()',
    whyKey: 'permissionsWhy',
    scope: 'page',
  },
  {
    header: 'cross-origin-opener-policy',
    missing: 'info',
    titleKey: 'coopTitle',
    recommend: 'same-origin',
    whyKey: 'coopWhy',
    scope: 'page',
  },
  {
    header: 'x-xss-protection',
    missing: 'ok',
    titleKey: 'xssTitle',
    recommend: '0',
    recommendKey: 'xssRecommend',
    whyKey: 'xssWhy',
    scope: 'page',
    check: (value) => (/^\s*1/.test(value) ? 'xssDeprecated' : null),
  },
]

/** 安全头诊断 */
export function diagnoseSecurity(parsed: ParsedHeaders): Diagnosis[] {
  const out: Diagnosis[] = []
  for (const rule of SECURITY_RULES) {
    const ruleTitle = translate(`pages.httpHeaders.security.${rule.titleKey}`)
    const ruleWhy = translate(`pages.httpHeaders.security.${rule.whyKey}`)
    const recommend = rule.recommendKey
      ? translate(`pages.httpHeaders.security.${rule.recommendKey}`)
      : rule.recommend
    const value = headerValue(parsed, rule.header)
    if (!value) {
      if (rule.missing === 'ok') {
        continue
      }
      out.push({
        group: 'security',
        severity: rule.missing,
        title: translate('pages.httpHeaders.diag.securityMissingTitle', { rule: ruleTitle }),
        detail: translate('pages.httpHeaders.diag.securityMissingDetail', { recommend, why: ruleWhy }),
        headers: [rule.header],
      })
      continue
    }
    const problemKey = rule.check?.(value) ?? null
    if (problemKey) {
      out.push({
        group: 'security',
        severity: 'warn',
        title: translate('pages.httpHeaders.diag.securityImproveTitle', { rule: ruleTitle }),
        detail: translate('pages.httpHeaders.diag.securityImproveDetail', {
          problem: translate(`pages.httpHeaders.security.${problemKey}`, { value }),
          recommend,
        }),
        headers: [rule.header],
      })
    } else {
      out.push({
        group: 'security',
        severity: 'ok',
        title: translate('pages.httpHeaders.diag.securityConfiguredTitle', { rule: ruleTitle }),
        detail: translate('pages.httpHeaders.diag.securityConfiguredDetail', { value }),
        headers: [rule.header],
      })
    }
  }

  // 泄露类头
  const leaks: Array<{ header: string; whyKey: string }> = [
    { header: 'server', whyKey: 'leakServer' },
    { header: 'x-powered-by', whyKey: 'leakPoweredBy' },
    { header: 'x-aspnet-version', whyKey: 'leakAspNetVersion' },
    { header: 'x-aspnetmvc-version', whyKey: 'leakAspNetMvcVersion' },
  ]
  const found = leaks.filter((item) => headerValue(parsed, item.header))
  if (found.length > 0) {
    out.push({
      group: 'security',
      severity: 'info',
      title: translate('pages.httpHeaders.diag.securityLeaksTitle', { count: found.length }),
      detail: translate('pages.httpHeaders.diag.securityLeaksDetail', {
        list: found
          .map((item) => translate('pages.httpHeaders.diag.securityLeaksItem', {
            header: item.header,
            why: translate(`pages.httpHeaders.security.${item.whyKey}`),
          }))
          .join(translate('pages.httpHeaders.diag.securityLeaksSeparator')),
      }),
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
        title: translate('pages.httpHeaders.diag.generalCharsetTitle', { value: contentType }),
        detail: translate('pages.httpHeaders.diag.generalCharsetDetail'),
        headers: ['content-type'],
      })
    } else {
      out.push({
        group: 'general',
        severity: 'ok',
        title: translate('pages.httpHeaders.diag.generalContentTypeTitle', { value: contentType }),
        detail: translate('pages.httpHeaders.diag.generalContentTypeDetail'),
        headers: ['content-type'],
      })
    }
  }

  if (contentEncoding) {
    out.push({
      group: 'general',
      severity: 'info',
      title: translate('pages.httpHeaders.diag.generalEncodingTitle', { value: contentEncoding }),
      detail: translate('pages.httpHeaders.diag.generalEncodingDetail'),
      headers: ['content-encoding'],
    })
  }

  if (contentLength && transferEncoding) {
    out.push({
      group: 'general',
      severity: 'warn',
      title: translate('pages.httpHeaders.diag.generalLengthConflictTitle'),
      detail: translate('pages.httpHeaders.diag.generalLengthConflictDetail'),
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
        title: translate('pages.httpHeaders.diag.generalCookieNoSecureTitle', { count: insecure.length }),
        detail: translate('pages.httpHeaders.diag.generalCookieNoSecureDetail'),
        headers: ['set-cookie'],
      })
    }
    if (noHttpOnly.length > 0) {
      out.push({
        group: 'security',
        severity: 'warn',
        title: translate('pages.httpHeaders.diag.generalCookieNoHttpOnlyTitle', { count: noHttpOnly.length }),
        detail: translate('pages.httpHeaders.diag.generalCookieNoHttpOnlyDetail'),
        headers: ['set-cookie'],
      })
    }
    if (noSameSite.length > 0) {
      out.push({
        group: 'security',
        severity: 'info',
        title: translate('pages.httpHeaders.diag.generalCookieNoSameSiteTitle', { count: noSameSite.length }),
        detail: translate('pages.httpHeaders.diag.generalCookieNoSameSiteDetail'),
        headers: ['set-cookie'],
      })
    }
  }

  if (location && !parsed.statusLine) {
    out.push({
      group: 'general',
      severity: 'info',
      title: translate('pages.httpHeaders.diag.generalLocationTitle', { value: location }),
      detail: translate('pages.httpHeaders.diag.generalLocationDetail'),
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
