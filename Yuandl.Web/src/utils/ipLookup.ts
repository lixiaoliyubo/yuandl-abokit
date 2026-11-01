/**
 * IP 归属地查询（纯前端，多源回退）
 * 🔴 早期版本只用了 `ipapi.co` 一家。它对**免费/未注册**来源限制到
 *    "每天 1000 次 / 每分钟 30 次"，超额直接返回 429 或干脆拦掉 ——
 *    用户点了刷新只会看到「获取本机公网 IP 失败」，而且国内访问它的
 *    延迟本来就高。这里改成「国内可达源优先 + 国际源兜底」。
 *
 * 两类需求分开处理：
 *   1. **本机公网 IP**：只需要一个能回显来源 IP 的轻量接口，字段越少越快；
 *   2. **任意 IP 归属地**：需要国家/省/市/运营商/ASN/时区等结构化字段。
 * 两者可用的服务不同，所以分成两个数据源列表。
 *
 * 🔴 语言跟随界面：接口的 `lang` 参数由调用方传入（见 {@link IpLang}），
 *    否则英文界面下拿回来的仍是中文地名（国家/省/市），看着很别扭。
 *
 * 🔴 本文件**不写死任何面向用户的文案** —— 失败原因一律用结构化的
 *    {@link IpLookupError} 抛出，由页面按当前语言拼提示
 *    （与 `utils/jsonYaml.ts` 的 `JsonYamlParseError` 同一套路）。
 */

/** 接口返回内容的语言（对应各家的 `lang` 参数） */
export type IpLang = 'zh-CN' | 'en'

/** 归一化后的归属地信息（字段统一，缺失为 undefined） */
export interface IpLocation {
  /** 被查询的 IP 地址原文（查本机时为接口回显的公网出口 IP） */
  ip: string
  /** 国家/地区名称，已按请求的 `lang` 本地化，如 `中国` */
  country?: string
  /** 两位大写国家代码（ISO 3166-1 alpha-2），如 `CN`；与语言无关 */
  countryCode?: string
  /** 省/州级行政区名称 */
  region?: string
  /** 城市名称 */
  city?: string
  /** 运营商或所属机构名称（各源给的字段不同，优先运营商） */
  org?: string
  /** 自治系统号，统一为 `AS` + 数字的形式，如 `AS4134` */
  asn?: string
  /** 该 IP 所在时区标识，如 `Asia/Shanghai` */
  timezone?: string
  /** 纬度（十进制度，北纬为正） */
  latitude?: number
  /** 经度（十进制度，东经为正） */
  longitude?: number
}

/** 单个数据源的失败信息（**技术信息**，不含面向用户的文案） */
export interface IpFailure {
  /** 数据源名称（ipwho.is 等，技术名词不翻译） */
  source: string
  /** 失败原因原文；为空表示接口没给出说明（如网络不通） */
  reason: string
}

/**
 * 所有数据源都失败 —— 携带逐源失败原因，由页面按当前语言拼提示。
 *
 * 🔴 工具里不写死语言：中文文案在 `locales/pages/ipLookup.ts`。
 */
export class IpLookupError extends Error {
  constructor(readonly failures: IpFailure[]) {
    super('IP_LOOKUP_ALL_SOURCES_FAILED')
    this.name = 'IpLookupError'
  }
}

interface FetchContext {
  /** 超时中止信号，由 {@link runWithFallback} 的计时器触发 abort */
  signal: AbortSignal
  /** 接口返回内容的语言 */
  lang: IpLang
}

/** 一个数据源：把该源的原始应答翻译成 {@link IpLocation} */
interface IpSource {
  /** 数据源稳定标识（`ipwho` / `ip-api` / `ipapi-co`），用于内部区分，不展示给用户 */
  id: string
  /** 展示名称，即域名，如 `ipwho.is`；也会作为结果里的 `source` 回传 */
  label: string
  /** 本机查询用（空参=查自己） */
  self?: (ctx: FetchContext) => Promise<IpLocation>
  /** 指定 IP 查询 */
  lookup?: (ip: string, ctx: FetchContext) => Promise<IpLocation>
}

/** 带超时的 fetch + JSON 解析（各家格式不同，解析交给调用方） */
async function fetchJson<T>(url: string, ctx: FetchContext): Promise<T> {
  const res = await fetch(url, { signal: ctx.signal })
  if (!res.ok) {
    throw new Error(`HTTP ${res.status}`)
  }
  return (await res.json()) as T
}

/* 各源适配 */

/** ip-api.com：免费、无需密钥，字段最全，支持 lang 参数指定返回语言 */
interface IpApiResponse {
  /** 查询状态，`success` 为成功、`fail` 为失败（失败细节在 `message`） */
  status: string
  /** 失败时的原因文案，由接口按其 `lang` 参数本地化 */
  message?: string
  /** 被查询的 IP 地址 */
  query: string
  /** 国家/地区名称 */
  country?: string
  /** 两位国家代码（alpha-2） */
  countryCode?: string
  /** 省/州名称（该源字段名叫 `regionName`，与归一化后的 `region` 对应） */
  regionName?: string
  /** 城市名称 */
  city?: string
  /** 运营商名称；该源与 `org` 可能同时给出，值常有重叠 */
  isp?: string
  /** 所属机构名称，作 `isp` 缺失时的备用 */
  org?: string
  /** 自治系统信息，形如 `AS4134 Chinanet`（含运营商后缀，需原样透传） */
  as?: string
  /** 时区标识，如 `Asia/Shanghai` */
  timezone?: string
  /** 纬度 */
  lat?: number
  /** 经度 */
  lon?: number
}

const IP_API_FIELDS =
  'status,message,query,country,countryCode,regionName,city,isp,org,as,timezone,lat,lon'

/** 由 IP 接口。 */
function fromIpApi(json: IpApiResponse): IpLocation {
  if (json.status === 'fail') {
    // 接口没给说明时留空 —— 由页面补「未知原因」
    throw new Error(json.message ?? '')
  }
  return {
    ip: json.query,
    country: json.country,
    countryCode: json.countryCode,
    region: json.regionName,
    city: json.city,
    org: json.org ?? json.isp,
    asn: json.as,
    timezone: json.timezone,
    latitude: json.lat,
    longitude: json.lon,
  }
}

/** ipwho.is：免费、CORS 开放、无需密钥，且支持 HTTPS（ip-api 免费版只有 HTTP） */
interface IpWhoResponse {
  /** 查询是否成功；`false` 时原因在 `message` */
  success: boolean
  /** 失败原因文案（如私有地址、接口限流） */
  message?: string
  /** 被查询的 IP 地址 */
  ip?: string
  /** 国家/地区名称 */
  country?: string
  /** 两位国家代码（alpha-2）；该源用下划线命名 */
  country_code?: string
  /** 省/州名称 */
  region?: string
  /** 城市名称 */
  city?: string
  /** 连接与运营商信息分组：`asn` 为纯数字（归一化后拼成 `ASxxx`），`isp` 优先于 `org` */
  connection?: { asn?: number; org?: string; isp?: string }
  /** 时区信息分组，`id` 为时区标识，如 `Asia/Shanghai` */
  timezone?: { id?: string }
  /** 纬度 */
  latitude?: number
  /** 经度 */
  longitude?: number
}

/** 由 IP Who。 */
function fromIpWho(json: IpWhoResponse): IpLocation {
  if (!json.success) {
    throw new Error(json.message ?? '')
  }
  return {
    ip: json.ip ?? '',
    country: json.country,
    countryCode: json.country_code,
    region: json.region,
    city: json.city,
    org: json.connection?.isp ?? json.connection?.org,
    asn: json.connection?.asn ? `AS${json.connection.asn}` : undefined,
    timezone: json.timezone?.id,
    latitude: json.latitude,
    longitude: json.longitude,
  }
}

/** ipapi.co：老牌服务，字段名自成一格；保留作最末兜底 */
interface IpApiCoResponse {
  /** 被查询的 IP 地址 */
  ip?: string
  /** 国家/地区名称；该源用 `_name` 后缀，且地名固定英文 */
  country_name?: string
  /** 两位国家代码（alpha-2） */
  country_code?: string
  /** 省/州名称 */
  region?: string
  /** 城市名称 */
  city?: string
  /** 运营商 / 所属机构名称（该源不细分 isp 与 org） */
  org?: string
  /** 自治系统号，形如 `AS4134` */
  asn?: string
  /** 时区标识，如 `Asia/Shanghai` */
  timezone?: string
  /** 纬度 */
  latitude?: number
  /** 经度 */
  longitude?: number
  /** 是否为错误应答；`true` 时原因在 `reason` */
  error?: boolean
  /** 失败原因原文（英文） */
  reason?: string
}

/** 由 IP 接口 Co。 */
function fromIpApiCo(json: IpApiCoResponse): IpLocation {
  if (json.error) {
    throw new Error(json.reason ?? '')
  }
  return {
    ip: json.ip ?? '',
    country: json.country_name,
    countryCode: json.country_code,
    region: json.region,
    city: json.city,
    org: json.org,
    asn: json.asn,
    timezone: json.timezone,
    latitude: json.latitude,
    longitude: json.longitude,
  }
}

/**
 * 数据源顺序：ipwho.is 第一（唯一「免费 + HTTPS + CORS 全开 + 无需密钥」组合），
 * ip-api 第二（中文友好，但免费版只走 http，被混合内容策略挡住时会自动落到下一家），
 * ipapi.co 最后（限速严，只当兜底）。
 *
 * 🔴 `lang` 由调用方决定：ipwho.is / ip-api 支持 `lang=zh-CN` / `lang=en`；
 *    ipapi.co 不支持语言参数，返回的地名固定为英文。
 */
const SOURCES: IpSource[] = [
  {
    id: 'ipwho',
    label: 'ipwho.is',
    // lang=zh-CN：ipwho.is 原生支持多语言，国家/地区直接返回中文
    self: (ctx) =>
      fetchJson<IpWhoResponse>(`https://ipwho.is/?lang=${ctx.lang}`, ctx).then(fromIpWho),
    lookup: (ip, ctx) =>
      fetchJson<IpWhoResponse>(`https://ipwho.is/${encodeURIComponent(ip)}?lang=${ctx.lang}`, ctx).then(
        fromIpWho,
      ),
  },
  {
    id: 'ip-api',
    label: 'ip-api.com',
    self: (ctx) =>
      fetchJson<IpApiResponse>(
        `https://ip-api.com/json/?fields=${IP_API_FIELDS}&lang=${ctx.lang}`,
        ctx,
      ).then(fromIpApi),
    lookup: (ip, ctx) =>
      fetchJson<IpApiResponse>(
        `https://ip-api.com/json/${encodeURIComponent(ip)}?fields=${IP_API_FIELDS}&lang=${ctx.lang}`,
        ctx,
      ).then(fromIpApi),
  },
  {
    id: 'ipapi-co',
    label: 'ipapi.co',
    self: (ctx) => fetchJson<IpApiCoResponse>('https://ipapi.co/json/', ctx).then(fromIpApiCo),
    lookup: (ip, ctx) =>
      fetchJson<IpApiCoResponse>(`https://ipapi.co/${encodeURIComponent(ip)}/json/`, ctx).then(
        fromIpApiCo,
      ),
  },
]

/** 结果里附带「是哪家给的」 */
export interface IpLookupResult extends IpLocation {
  /** 实际给出本次结果的数据源展示名（`IpSource.label`），用于界面标注来源 */
  source: string
}

/** 查询参数 */
export interface IpLookupOptions {
  /** 单源超时（毫秒） */
  timeoutMs?: number
  /** 接口返回内容的语言（跟随界面语言） */
  lang?: IpLang
}

/**
 * 通用回退执行器：按 {@link SOURCES} 顺序串行尝试，第一家成功即返回。
 *
 * `invoke` 拿到「源 + 超时上下文」，返回该源的数据；失败原因全部收集到
 * 最终错误里 —— 只抛最后一家的 `HTTP 429` 会让用户误判问题所在。
 */
async function runWithFallback(
  invoke: (source: IpSource, ctx: FetchContext) => Promise<IpLocation | undefined>,
  timeoutMs: number,
  lang: IpLang,
): Promise<IpLookupResult> {
  const failures: IpFailure[] = []
  for (const source of SOURCES) {
    const controller = new AbortController()
    const timer = window.setTimeout(() => controller.abort(), timeoutMs)
    try {
      const data = await invoke(source, { signal: controller.signal, lang })
      if (data) {
        return { ...data, source: source.label }
      }
    } catch (cause: unknown) {
      const reason = cause instanceof Error ? cause.message : String(cause)
      failures.push({ source: source.label, reason })
    } finally {
      window.clearTimeout(timer)
    }
  }
  throw new IpLookupError(failures)
}

/** 查本机公网 IP */
export function lookupSelfIp(options: IpLookupOptions = {}): Promise<IpLookupResult> {
  const { timeoutMs = 8000, lang = 'zh-CN' } = options
  return runWithFallback(async (source, ctx) => (source.self ? await source.self(ctx) : undefined), timeoutMs, lang)
}

/** 查指定 IP */
export function lookupIp(ip: string, options: IpLookupOptions = {}): Promise<IpLookupResult> {
  const { timeoutMs = 8000, lang = 'zh-CN' } = options
  return runWithFallback(
    async (source, ctx) => (source.lookup ? await source.lookup(ip, ctx) : undefined),
    timeoutMs,
    lang,
  )
}

/** 数据源名称（界面提示用） */
export const IP_SOURCE_LABELS = SOURCES.map((s) => s.label)
