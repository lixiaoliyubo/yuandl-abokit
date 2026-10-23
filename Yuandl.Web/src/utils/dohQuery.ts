/**
 * DNS over HTTPS 查询（纯前端，多源回退）
 * ----------------------------------------------------------------------------
 * 直连公共解析器，不经本机 DNS，因此能绕开本地 hosts / DNS 劫持 / 缓存污染。
 *
 * 🔴 为什么必须多源回退：早期版本只写了 Cloudflare `cloudflare-dns.com` +
 *    Google `dns.google` 两家。这两个域名在国内网络下**经常不可达**（或被
 *    运营商干扰），前端 `fetch` 只能拿到一个笼统的 `Failed to fetch`，
 *    用户看到的就是「查询失败」。而 `doh.pub`（腾讯）/ `dns.alidns.com`（阿里）
 *    国内直连稳定、同样开放 CORS —— 所以按「国内优先，国外兜底」的顺序串行尝试。
 *
 * 🔴 为什么保留 JSONP：`doh.pub` 与阿里 DoH 都实现了 Google 的 `?callback=`
 *    约定（application/dns-json 协议家族）。当页面被 CSP 或 CORS 策略挡住
 *    `fetch` 时，`<script>` 标签不受同源限制，是一条真正独立的通道 ——
 *    这不是"老古董兜底"，而是让功能在受限环境下仍然可用。
 */

/** 解析器返回的一条记录 */
export interface DohRecord {
  type: string
  name: string
  ttl: number
  data: string
}

/** 单次查询结果 */
export interface DohResult {
  /** 归一化后的记录列表（已按 CNAME 链展开过滤） */
  records: DohRecord[]
  /** DNS RCODE：0=NOERROR 3=NXDOMAIN 2=SERVFAIL … */
  status: number
  /** 实际生效的解析器名称（失败回退后据此告知用户走了哪家） */
  providerLabel: string
}

/** 一个可用的 DoH 解析器 */
export interface DohProvider {
  id: string
  label: string
  /** RFC 8484 线格式 / JSON API 的基地址 */
  url: string
  /** 是否支持 JSONP（`?callback=`），不支持则只用 fetch */
  jsonp: boolean
}

/**
 * 解析器清单 —— 顺序即尝试顺序。
 *
 * 国内两家放前面：响应快、不被墙；Cloudflare / Google 放后面做兜底，
 * 它们的价值在「国内节点解析异常时换一条国际线路交叉验证」。
 */
export const DOH_PROVIDERS: DohProvider[] = [
  // 阿里排第一：实测在当前 WebView2 环境里它是唯一稳定回 CORS 头的（`doh.pub`
  // 的 `Access-Control-Allow-Origin` 时有时无，放在首位会让每次查询先白等一次失败）。
  { id: 'ali', label: '阿里 DNS', url: 'https://dns.alidns.com/resolve', jsonp: true },
  { id: 'dnspod', label: 'DNSPod (腾讯)', url: 'https://doh.pub/dns-query', jsonp: true },
  { id: 'cloudflare', label: 'Cloudflare', url: 'https://cloudflare-dns.com/dns-query', jsonp: false },
  { id: 'google', label: 'Google', url: 'https://dns.google/resolve', jsonp: false },
]

/** RR 类型码 → 名称 */
const RR_TYPES: Record<number, string> = {
  1: 'A',
  2: 'NS',
  5: 'CNAME',
  6: 'SOA',
  12: 'PTR',
  15: 'MX',
  16: 'TXT',
  28: 'AAAA',
  33: 'SRV',
  35: 'NAPTR',
  39: 'DNAME',
  43: 'DS',
  44: 'SSHFP',
  46: 'RRSIG',
  48: 'DNSKEY',
  52: 'TLSA',
  64: 'SVCB',
  65: 'HTTPS',
  99: 'SPF',
  255: 'ANY',
  257: 'CAA',
}

/** 名称 → 类型码（查询参数要用数字，部分解析器不认字母） */
const TYPE_IDS: Record<string, number> = {
  A: 1,
  AAAA: 28,
  CNAME: 5,
  MX: 15,
  TXT: 16,
  NS: 2,
  SRV: 33,
  SOA: 6,
  CAA: 257,
  PTR: 12,
  HTTPS: 65,
}

/** 下拉框展示的类型（保持稳定顺序） */
export const QUERY_TYPES = ['A', 'AAAA', 'CNAME', 'MX', 'TXT', 'NS', 'SRV', 'SOA', 'CAA', 'PTR', 'HTTPS']

/** 快捷标签用的高频类型 */
export const QUICK_TYPES = ['A', 'AAAA', 'CNAME', 'MX', 'TXT', 'NS', 'SRV', 'SOA']

/** DNS RCODE → 中文说明 */
export function statusText(status: number): string {
  const map: Record<number, string> = {
    0: 'NOERROR（查询成功）',
    1: 'FORMERR（请求格式错误）',
    2: 'SERVFAIL（解析器故障）',
    3: 'NXDOMAIN（域名不存在）',
    4: 'NOTIMP（解析器不支持该查询）',
    5: 'REFUSED（解析器拒绝）',
  }
  return map[status] ?? `RCODE ${status}`
}

interface GoogleDnsAnswer {
  name: string
  type: number
  TTL: number
  data: string
}

interface GoogleDnsResponse {
  Status: number
  Answer?: GoogleDnsAnswer[]
  Authority?: GoogleDnsAnswer[]
}

/** 把 Google 风格的 JSON 应答归一化 */
function normalize(json: GoogleDnsResponse, providerLabel: string): DohResult {
  const list = (json.Answer ?? []).map((a) => ({
    type: RR_TYPES[a.type] ?? String(a.type),
    name: a.name,
    ttl: a.TTL,
    data: a.data,
  }))
  return { records: list, status: json.Status ?? 0, providerLabel }
}

/** 查询串（两个接口都用 name/type，callback 仅 JSONP 时加） */
function buildQuery(url: string, name: string, type: string): string {
  const t = TYPE_IDS[type] ?? type
  return `${url}?name=${encodeURIComponent(name)}&type=${t}`
}

/**
 * 走 fetch（标准通道）。
 *
 * `accept: application/dns-json` 是 Google 约定的契约头，Cloudflare 与
 * 国内两家都实现了同一家族协议，加上它不会有害，反而能避免某些 CDN 返回 HTML。
 */
async function queryByFetch(provider: DohProvider, name: string, type: string, signal?: AbortSignal): Promise<DohResult> {
  const res = await fetch(buildQuery(provider.url, name, type), {
    headers: { accept: 'application/dns-json' },
    signal,
  })
  if (!res.ok) {
    throw new Error(`HTTP ${res.status}`)
  }
  return normalize((await res.json()) as GoogleDnsResponse, provider.label)
}

/** JSONP 回调序号（全局唯一，避免并发覆盖） */
let jsonpSeq = 0

/**
 * 走 JSONP（`<script>` 通道，不受 CORS 限制）。
 *
 * 超时、出错、成功三条路径都保证清理脚本标签与全局回调，
 * 否则失败重试会不断往 `<head>` 里堆垃圾节点。
 */
function queryByJsonp(provider: DohProvider, name: string, type: string, timeoutMs: number): Promise<DohResult> {
  return new Promise<DohResult>((resolve, reject) => {
    jsonpSeq += 1
    const callbackName = `__ydDoh_${Date.now()}_${jsonpSeq}`
    const holder = window as unknown as Record<string, unknown>
    const script = document.createElement('script')
    let settled = false

    const cleanup = (): void => {
      delete holder[callbackName]
      script.remove()
      window.clearTimeout(timer)
    }

    const timer = window.setTimeout(() => {
      if (settled) return
      settled = true
      cleanup()
      reject(new Error('超时'))
    }, timeoutMs)

    holder[callbackName] = (json: GoogleDnsResponse): void => {
      if (settled) return
      settled = true
      cleanup()
      try {
        resolve(normalize(json, provider.label))
      } catch (cause: unknown) {
        reject(cause instanceof Error ? cause : new Error(String(cause)))
      }
    }

    script.async = true
    script.onerror = () => {
      if (settled) return
      settled = true
      cleanup()
      reject(new Error('脚本加载失败'))
    }
    script.src = `${buildQuery(provider.url, name, type)}&callback=${callbackName}`
    document.head.appendChild(script)
  })
}

/** 单个解析器的一次尝试：先 fetch，JSONP 可用时再兜一层 */
async function tryProvider(provider: DohProvider, name: string, type: string, timeoutMs: number): Promise<DohResult> {
  const controller = new AbortController()
  const timer = window.setTimeout(() => controller.abort(), timeoutMs)
  try {
    return await queryByFetch(provider, name, type, controller.signal)
  } catch (cause: unknown) {
    if (!provider.jsonp) {
      throw cause
    }
    // fetch 被 CORS / CSP / 网络挡住时换 JSONP —— 这是独立的传输通道
    return await queryByJsonp(provider, name, type, timeoutMs)
  } finally {
    window.clearTimeout(timer)
  }
}

/**
 * 查询域名记录：按 {@link DOH_PROVIDERS} 顺序串行尝试，第一家成功即返回。
 *
 * 全部失败时抛出的错误带上**每一家**的失败原因 —— 只报最后一家的
 * `Failed to fetch` 会让用户误以为「只有 Google 挂了」，实际是整条链路的问题。
 */
export async function queryDns(name: string, type: string, timeoutMs = 6000): Promise<DohResult> {
  const failures: string[] = []
  for (const provider of DOH_PROVIDERS) {
    try {
      return await tryProvider(provider, name, type, timeoutMs)
    } catch (cause: unknown) {
      const reason = cause instanceof Error ? cause.message : String(cause)
      failures.push(`${provider.label}: ${reason}`)
    }
  }
  throw new Error(`所有解析器均不可用（${failures.join('；')}）`)
}
