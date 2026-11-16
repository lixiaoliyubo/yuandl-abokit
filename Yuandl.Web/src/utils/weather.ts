/**
 * 天气数据客户端（Open-Meteo，免 Key、支持浏览器直连）。
 *
 * 三个接口分工：
 *   1. `geocoding-api.open-meteo.com` —— 城市名 → 经纬度（中文可搜，村级同名点靠
 *      行政级别/人口排序压掉；中文库里缺地级市记录时自动按拼音回退查询）；
 *   2. `api.open-meteo.com/v1/forecast` —— 实况 + 逐小时 + 逐日；
 *   3. `air-quality-api.open-meteo.com` —— 空气质量（欧洲 AQI / PM2.5 / PM10）。
 *
 * 🔴 本文件**不写任何面向用户的文案**：失败一律抛 {@link WeatherRequestError}
 *    （只带技术细节），天气代码只给「条件枚举 / 词条 key」，文案在
 *    `locales/pages/utility/weather.ts` 的 `weather` 命名空间下。
 *
 * 🔴 接口返回的时间都是**不带时区偏移的当地时间**（如 `2026-11-15T23:45`），
 *    不能丢给 `new Date()` 解析 —— 那会按浏览器本地时区解释，跨时区查询会整体错位。
 *    本文件与页面一律按**字符串切片**处理时间，只做展示，不做时区换算。
 */
import Pinyin from 'tiny-pinyin'

/** 温度单位（直接对应接口的 `temperature_unit` 参数） */
export type TemperatureUnit = 'celsius' | 'fahrenheit'

/** 归一化后的天气现象（决定用哪张图标） */
export type WeatherCondition =
  | 'clear'
  | 'partly'
  | 'cloudy'
  | 'fog'
  | 'drizzle'
  | 'rain'
  | 'snow'
  | 'thunder'
  | 'unknown'

/** 城市/地点（来源：Open-Meteo Geocoding） */
export interface WeatherPlace {
  /** 稳定键（`纬度,经度`），供下拉框做 `value-key` 与本地存档 */
  key: string
  /** 地点名，如 `上海` */
  name: string
  /** 一级行政区，如 `上海市`；有些国家没有 */
  admin1?: string
  /** 国家/地区名，如 `中国` */
  country?: string
  /** 纬度（十进制度，北纬为正） */
  latitude: number
  /** 经度（十进制度，东经为正） */
  longitude: number
  /** 该地点时区标识，如 `Asia/Shanghai`（接口按 `timezone=auto` 返回） */
  timezone?: string
}

/** 实况 */
export interface CurrentWeather {
  /** 观测时间（当地时间，`YYYY-MM-DDTHH:mm`） */
  time: string
  /** 气温 */
  temperature: number
  /** 体感温度 */
  apparent: number
  /** 相对湿度（%） */
  humidity: number
  /** WMO 天气代码 */
  code: number
  /** 是否白天（0/1，接口给的是数字） */
  isDay: boolean
  /** 降水量（mm，前一小时） */
  precipitation: number
  /** 云量（%） */
  cloudCover: number
  /** 海平面气压（hPa） */
  pressure: number
  /** 10 米风速（km/h） */
  windSpeed: number
  /** 10 米风向（度，风的来向，0 = 北） */
  windDirection: number
}

/** 逐小时预报的一个点 */
export interface HourlyPoint {
  /** 时间（当地时间，`YYYY-MM-DDTHH:mm`） */
  time: string
  /** 气温 */
  temperature: number
  /** WMO 天气代码 */
  code: number
  /** 降水概率（%） */
  precipProb: number
}

/** 逐日预报的一天 */
export interface DailyPoint {
  /** 日期（`YYYY-MM-DD`） */
  date: string
  /** WMO 天气代码（当天最"重"的那个） */
  code: number
  /** 最高气温 */
  max: number
  /** 最低气温 */
  min: number
  /** 最大降水概率（%） */
  precipProb: number
  /** 日出（当地时间 `YYYY-MM-DDTHH:mm`） */
  sunrise: string
  /** 日落（当地时间 `YYYY-MM-DDTHH:mm`） */
  sunset: string
  /** 紫外线指数峰值 */
  uvMax: number
}

/** 空气质量（接口偶发缺失，字段可空） */
export interface AirQuality {
  /** 欧洲 AQI（0~100+，越大越差） */
  aqi: number | null
  /** PM2.5（μg/m³） */
  pm25: number | null
  /** PM10（μg/m³） */
  pm10: number | null
}

/** 一次查询的全部结果 */
export interface WeatherBundle {
  /** 接口实际采用的时区（可能与地点时区不同，以它为准） */
  timezone: string
  /** 实况 */
  current: CurrentWeather
  /** 未来 24 小时（从当前整点开始） */
  hourly: HourlyPoint[]
  /** 未来 7 天 */
  daily: DailyPoint[]
  /** 空气质量；接口不可用时为 null（不影响主数据展示） */
  air: AirQuality | null
}

/**
 * 天气接口请求失败。
 *
 * 🔴 只携带技术细节（HTTP 状态、网络错误原文），面向用户的提示由页面按语言拼。
 */
export class WeatherRequestError extends Error {
  constructor(readonly detail: string) {
    super('WEATHER_REQUEST_FAILED')
    this.name = 'WeatherRequestError'
  }
}

/** IP 归属地查询的候选服务（字段名各不相同，见 {@link toIpPlace}）。 */
interface IpProvider {
  /** 服务标识（仅用于诊断） */
  name: string
  /** 查询地址 */
  url: string
}

/**
 * 按 IP 定位的候选服务链。
 *
 * 🔴 多挂几家是刻意的：免 Key 的 IP 服务没有 SLA，单家被限流/被墙/超时都会让"默认显示归属地天气"
 * 直接失效；上一家拿不到就换下一家，全挂才交给页面兜底（默认城市）。
 */
const IP_PROVIDERS: readonly IpProvider[] = [
  { name: 'ipwho.is', url: 'https://ipwho.is/?lang=zh-CN' },
  { name: 'ipapi.is', url: 'https://api.ipapi.is/' },
  { name: 'ipinfo.io', url: 'https://ipinfo.io/json' },
]

/** IP 定位单家的超时：定位只是"锦上添花"，不能把首屏拖到十几秒 */
const IP_TIMEOUT_MS = 6000

/** IP 归属地服务的应答（三家字段的并集） */
interface IpLookupRaw {
  success?: boolean
  city?: string
  region?: string
  country?: string
  country_name?: string
  latitude?: number | string
  longitude?: number | string
  /** ipapi.is 用短名 */
  lat?: number | string
  lon?: number | string
  /** ipinfo 的坐标是 `"31.22,121.48"` 字符串 */
  loc?: string
  timezone?: string | { id?: string }
}

/**
 * 把 IP 归属地应答归一化成 {@link WeatherPlace}。
 *
 * @param raw 服务原始应答
 * @returns 归一化地点；缺城市名或经纬度时返回 null
 */
function toIpPlace(raw: IpLookupRaw): WeatherPlace | null {
  const num = (value: number | string | undefined): number =>
    typeof value === 'string' ? Number(value) : (value ?? Number.NaN)
  let latitude = num(raw.latitude ?? raw.lat)
  let longitude = num(raw.longitude ?? raw.lon)

  if (!Number.isFinite(latitude) || !Number.isFinite(longitude)) {
    const parts = (raw.loc ?? '').split(',')
    if (parts.length === 2) {
      latitude = Number(parts[0])
      longitude = Number(parts[1])
    }
  }

  const name = (raw.city ?? raw.region ?? '').trim()
  if (!name || !Number.isFinite(latitude) || !Number.isFinite(longitude)) {
    return null
  }

  const timezone = typeof raw.timezone === 'string' ? raw.timezone : raw.timezone?.id
  return {
    key: `${latitude},${longitude}`,
    name,
    admin1: raw.region?.trim(),
    country: (raw.country_name ?? raw.country)?.trim(),
    latitude,
    longitude,
    timezone,
  }
}

/**
 * 按出口 IP 猜当前位置（用户 2026-11-16 需求：默认显示 IP 归属地的天气）。
 *
 * 逐家尝试 {@link IP_PROVIDERS}，第一家成功就返回；全部失败返回 null（页面回落到默认城市）。
 *
 * @param signal 中止信号（页面卸载时取消）
 * @returns 归一化地点；全部服务失败时为 null
 */
export async function locateByIp(signal?: AbortSignal): Promise<WeatherPlace | null> {
  for (const provider of IP_PROVIDERS) {
    if (signal?.aborted) {
      return null
    }

    try {
      const raw = await requestJson<IpLookupRaw>(provider.url, {
        signal,
        timeoutMs: IP_TIMEOUT_MS,
      })
      const place = toIpPlace(raw)
      if (place) {
        return place
      }
    } catch (cause) {
      // 外部主动取消：不再往下试
      if (cause instanceof WeatherRequestError && cause.detail === 'aborted') {
        return null
      }
      // 其余（超时 / 非 2xx / 结构不符）：换下一家
    }
  }

  return null
}

const FORECAST_URL = 'https://api.open-meteo.com/v1/forecast'
const GEOCODE_URL = 'https://geocoding-api.open-meteo.com/v1/search'
const AIR_URL = 'https://air-quality-api.open-meteo.com/v1/air-quality'

/** 默认超时：三家接口实测都在 1s 内返回，15s 足以覆盖国内网络抖动 */
const DEFAULT_TIMEOUT_MS = 15000

/** `requestJson` 的可选项 */
interface RequestOptions {
  /** 外部中止信号（页面卸载 / 快速切换城市时用） */
  signal?: AbortSignal
  /** 超时毫秒数 */
  timeoutMs?: number
}

/**
 * 请求 JSON 并统一错误口径。
 *
 * @param url 完整请求地址
 * @param options 中止信号与超时
 * @returns 解析后的应答体
 */
async function requestJson<T>(url: string, options: RequestOptions = {}): Promise<T> {
  const controller = new AbortController()
  const timeoutMs = options.timeoutMs ?? DEFAULT_TIMEOUT_MS
  let timedOut = false
  const timer = window.setTimeout(() => {
    timedOut = true
    controller.abort()
  }, timeoutMs)

  const outer = options.signal
  const onOuterAbort = (): void => controller.abort()
  if (outer) {
    if (outer.aborted) {
      controller.abort()
    } else {
      outer.addEventListener('abort', onOuterAbort)
    }
  }

  try {
    const response = await fetch(url, {
      signal: controller.signal,
      headers: { Accept: 'application/json' },
    })
    if (!response.ok) {
      throw new WeatherRequestError(`HTTP ${response.status}`)
    }
    return (await response.json()) as T
  } catch (cause) {
    if (cause instanceof WeatherRequestError) {
      throw cause
    }
    if (timedOut) {
      throw new WeatherRequestError('timeout')
    }
    // 外部主动取消：交给调用方按「已取消」静默丢弃
    if (controller.signal.aborted) {
      throw new WeatherRequestError('aborted')
    }
    throw new WeatherRequestError(cause instanceof Error ? cause.message : String(cause))
  } finally {
    window.clearTimeout(timer)
    outer?.removeEventListener('abort', onOuterAbort)
  }
}

/** 地理编码接口的一条原始结果（只声明用到的字段） */
interface GeocodeResult {
  name?: string
  latitude?: number
  longitude?: number
  admin1?: string
  country?: string
  timezone?: string
  /** 常住人口（大城市才有；村级同名点没有） */
  population?: number
  /** GeoNames 行政级别代码：PPLC 首都 / PPLA 省会级 / PPLA2 地级 / PPL 普通聚落 */
  feature_code?: string
}

/** 地理编码接口应答 */
interface GeocodeResponse {
  results?: GeocodeResult[]
}

/**
 * 按城市名搜索地点。
 *
 * @param keyword 城市名（跟随界面语言，如 `上海` / `Shanghai`）
 * @param lang 接口返回语言（`zh` / `en`）
 * @param signal 中止信号
 * @returns 归一化后的地点列表；无匹配返回空数组
 */
/** 一条候选结果：地点 + 排序依据（接口原始字段） */
interface PlaceCandidate {
  place: WeatherPlace
  item: GeocodeResult
}

/**
 * 给一条地理编码结果打分：人口越多、行政级别越高分越靠前。
 *
 * 🔴 Open-Meteo（GeoNames）的同名村级聚落常常排在地级市前面（实测：中文搜「北京」
 * 第 2 条就是重庆的村子），不排序会把村子顶到下拉第一位。
 */
function rankPlace(item: GeocodeResult): number {
  const level = { PPLC: 4, PPLA: 3, PPLA2: 2, PPLA3: 2, PPLA4: 2 }[item.feature_code ?? ''] ?? 0
  return (item.population ?? 0) + level * 1_000_000_000
}

/** tiny-pinyin 多音字兜底不了的常见城市名（按词组整体修正） */
const PINYIN_FIX: Record<string, string> = {
  重庆: 'chongqing',
}

/**
 * 把中文关键词转成全拼（仅含中文时转换）；不含中文或转换失败返回 null。
 *
 * 🔴 这是搜索回退手段：Open-Meteo 中文库里不少地级市只存英文名记录。
 */
function toPinyin(keyword: string): string | null {
  if (!/[\u4e00-\u9fff]/.test(keyword)) {
    return null
  }
  const fixed = PINYIN_FIX[keyword]
  if (fixed) {
    return fixed
  }
  try {
    const pinyin = Pinyin.convertToPinyin(keyword, '', true).toLowerCase()
    return /^[a-z]+$/.test(pinyin) ? pinyin : null
  } catch {
    return null
  }
}

/**
 * 城市搜索（Open-Meteo Geocoding）。
 *
 * @param keyword 关键词（中英文名均可）
 * @param lang 界面语言（影响返回的地名字段）
 * @param signal 中止信号
 * @returns 候选地点（已按行政级别/人口排序）
 */
export async function searchPlaces(
  keyword: string,
  lang: string,
  signal?: AbortSignal,
): Promise<WeatherPlace[]> {
  const trimmed = keyword.trim()
  if (trimmed.length === 0) {
    return []
  }

  /** 把接口结果归一化成候选（带原始条目，供排序取人口/行政级别）。 */
  const toCandidates = (results: GeocodeResult[] | undefined): PlaceCandidate[] => {
    const candidates: PlaceCandidate[] = []
    for (const item of results ?? []) {
      if (typeof item.latitude !== 'number' || typeof item.longitude !== 'number') {
        continue
      }
      const name = item.name ?? trimmed
      candidates.push({
        item,
        place: {
          key: `${item.latitude},${item.longitude}`,
          name,
          admin1: item.admin1,
          country: item.country,
          latitude: item.latitude,
          longitude: item.longitude,
          timezone: item.timezone,
        },
      })
    }
    // 🔴 接口原始顺序不可信（同名村子常排在地级市前面），按行政级别/人口重排
    return candidates.sort((a, b) => rankPlace(b.item) - rankPlace(a.item))
  }

  const query = new URLSearchParams({
    name: trimmed,
    count: '8',
    language: lang,
    format: 'json',
  })
  const data = await requestJson<GeocodeResponse>(`${GEOCODE_URL}?${query}`, { signal })
  const candidates = toCandidates(data.results)

  // 🔴 拼音回退：中文库里不少地级市只存英文名（「东莞」的中文结果只有湛江/金华的同名村，
  //    连东莞市都搜不到），主查询结果全是村级（无人口、非行政中心）时，按拼音再查一次合并去重
  const hasCity = candidates.some((candidate) => rankPlace(candidate.item) >= 1_000_000_000)
  if (!hasCity && candidates.length > 0) {
    const pinyin = toPinyin(trimmed)
    if (pinyin) {
      const fallbackQuery = new URLSearchParams({
        name: pinyin,
        count: '8',
        language: lang,
        format: 'json',
      })
      const fallback = await requestJson<GeocodeResponse>(`${GEOCODE_URL}?${fallbackQuery}`, {
        signal,
      }).catch(() => null)
      if (fallback) {
        const known = new Set(candidates.map((candidate) => candidate.place.key))
        for (const candidate of toCandidates(fallback.results)) {
          if (!known.has(candidate.place.key)) {
            candidates.push(candidate)
          }
        }
        candidates.sort((a, b) => rankPlace(b.item) - rankPlace(a.item))
      }
    }
  }

  return candidates.map((candidate) => candidate.place)
}

/** 预报接口应答（只声明用到的字段） */
interface ForecastResponse {
  timezone?: string
  current?: {
    time?: string
    temperature_2m?: number
    apparent_temperature?: number
    relative_humidity_2m?: number
    weather_code?: number
    is_day?: number
    precipitation?: number
    cloud_cover?: number
    pressure_msl?: number
    wind_speed_10m?: number
    wind_direction_10m?: number
  }
  hourly?: {
    time?: string[]
    temperature_2m?: number[]
    weather_code?: number[]
    precipitation_probability?: number[]
  }
  daily?: {
    time?: string[]
    weather_code?: number[]
    temperature_2m_max?: number[]
    temperature_2m_min?: number[]
    precipitation_probability_max?: number[]
    sunrise?: string[]
    sunset?: string[]
    uv_index_max?: number[]
  }
}

/** 空气质量接口应答 */
interface AirResponse {
  current?: {
    european_aqi?: number | null
    pm2_5?: number | null
    pm10?: number | null
  }
}

/** 数值缺失时的兜底（接口个别字段会是 null） */
function num(value: number | null | undefined, fallback = 0): number {
  return typeof value === 'number' && Number.isFinite(value) ? value : fallback
}

/**
 * 查空气质量；失败按 `null` 处理。
 *
 * 🔴 空气质量和天气是两个独立服务，单独挂掉不该让整页报错 —— 主数据优先。
 *
 * @param place 地点
 * @param signal 中止信号
 * @returns 空气质量；接口不可用时为 null
 */
async function fetchAir(place: WeatherPlace, signal?: AbortSignal): Promise<AirQuality | null> {
  const query = new URLSearchParams({
    latitude: place.latitude.toFixed(4),
    longitude: place.longitude.toFixed(4),
    current: 'european_aqi,pm2_5,pm10',
    timezone: 'auto',
  })
  const data = await requestJson<AirResponse>(`${AIR_URL}?${query}`, { signal })
  const current = data.current
  if (!current) {
    return null
  }
  return {
    aqi: typeof current.european_aqi === 'number' ? current.european_aqi : null,
    pm25: typeof current.pm2_5 === 'number' ? current.pm2_5 : null,
    pm10: typeof current.pm10 === 'number' ? current.pm10 : null,
  }
}

/**
 * 查某地的完整天气。
 *
 * @param place 地点（经纬度必需）
 * @param unit 温度单位
 * @param signal 中止信号
 * @returns 实况 + 未来 24 小时 + 未来 7 天 + 空气质量
 */
export async function fetchWeather(
  place: WeatherPlace,
  unit: TemperatureUnit,
  signal?: AbortSignal,
): Promise<WeatherBundle> {
  const query = new URLSearchParams({
    latitude: place.latitude.toFixed(4),
    longitude: place.longitude.toFixed(4),
    current: [
      'temperature_2m',
      'apparent_temperature',
      'relative_humidity_2m',
      'weather_code',
      'is_day',
      'precipitation',
      'cloud_cover',
      'pressure_msl',
      'wind_speed_10m',
      'wind_direction_10m',
    ].join(','),
    hourly: 'temperature_2m,weather_code,precipitation_probability',
    daily: [
      'weather_code',
      'temperature_2m_max',
      'temperature_2m_min',
      'precipitation_probability_max',
      'sunrise',
      'sunset',
      'uv_index_max',
    ].join(','),
    timezone: 'auto',
    forecast_days: '7',
    temperature_unit: unit,
    wind_speed_unit: 'kmh',
  })

  const [forecast, air] = await Promise.all([
    requestJson<ForecastResponse>(`${FORECAST_URL}?${query}`, { signal }),
    // 空气质量失败不该拖垮整页，吞掉异常按 null 处理
    fetchAir(place, signal).catch(() => null),
  ])

  const currentSrc = forecast.current ?? {}
  const current: CurrentWeather = {
    time: currentSrc.time ?? '',
    temperature: num(currentSrc.temperature_2m),
    apparent: num(currentSrc.apparent_temperature),
    humidity: num(currentSrc.relative_humidity_2m),
    code: num(currentSrc.weather_code),
    isDay: num(currentSrc.is_day) === 1,
    precipitation: num(currentSrc.precipitation),
    cloudCover: num(currentSrc.cloud_cover),
    pressure: num(currentSrc.pressure_msl),
    windSpeed: num(currentSrc.wind_speed_10m),
    windDirection: num(currentSrc.wind_direction_10m),
  }

  // 逐小时：从「当前整点」开始取 24 条 —— 接口从当日 00:00 给起，直接截会拿到过去的时段
  const hourlyTime = forecast.hourly?.time ?? []
  const hourPrefix = current.time.slice(0, 13)
  let start = hourlyTime.findIndex((t) => t.slice(0, 13) === hourPrefix)
  if (start < 0) {
    start = 0
  }
  const hourly: HourlyPoint[] = hourlyTime.slice(start, start + 24).map((time, i) => ({
    time,
    temperature: num(forecast.hourly?.temperature_2m?.[start + i]),
    code: num(forecast.hourly?.weather_code?.[start + i]),
    precipProb: num(forecast.hourly?.precipitation_probability?.[start + i]),
  }))

  const dailyTime = forecast.daily?.time ?? []
  const daily: DailyPoint[] = dailyTime.map((date, i) => ({
    date,
    code: num(forecast.daily?.weather_code?.[i]),
    max: num(forecast.daily?.temperature_2m_max?.[i]),
    min: num(forecast.daily?.temperature_2m_min?.[i]),
    precipProb: num(forecast.daily?.precipitation_probability_max?.[i]),
    sunrise: forecast.daily?.sunrise?.[i] ?? '',
    sunset: forecast.daily?.sunset?.[i] ?? '',
    uvMax: num(forecast.daily?.uv_index_max?.[i]),
  }))

  return {
    timezone: forecast.timezone ?? place.timezone ?? '',
    current,
    hourly,
    daily,
    air,
  }
}

/**
 * WMO 天气代码 → 天气现象。
 *
 * 分组口径：只影响**图标**（太阳 / 云 / 雨 / 雪 / 雷 / 雾），
 * 具体描述（小雨 / 冻雨 / 强雷暴带冰雹）由词条按代码逐条给。
 */
const CONDITION_BY_CODE: Readonly<Record<number, WeatherCondition>> = {
  0: 'clear',
  1: 'partly',
  2: 'partly',
  3: 'cloudy',
  45: 'fog',
  48: 'fog',
  51: 'drizzle',
  53: 'drizzle',
  55: 'drizzle',
  56: 'drizzle',
  57: 'drizzle',
  61: 'rain',
  63: 'rain',
  65: 'rain',
  66: 'rain',
  67: 'rain',
  71: 'snow',
  73: 'snow',
  75: 'snow',
  77: 'snow',
  80: 'rain',
  81: 'rain',
  82: 'rain',
  85: 'snow',
  86: 'snow',
  95: 'thunder',
  96: 'thunder',
  99: 'thunder',
}

/**
 * 天气代码 → 现象枚举。
 *
 * @param code WMO 天气代码
 * @returns 天气现象；未知代码返回 `unknown`
 */
export function conditionOf(code: number): WeatherCondition {
  return CONDITION_BY_CODE[code] ?? 'unknown'
}

/**
 * 天气代码 → 词条 key 后缀（`code61` 等）。
 *
 * @param code WMO 天气代码
 * @returns 词条 key 后缀；未收录代码返回 `codeUnknown`
 */
export function weatherCodeKey(code: number): string {
  return code in CONDITION_BY_CODE ? `code${code}` : 'codeUnknown'
}

/** 八个方位（风向区间）对应的词条 key 后缀 */
const WIND_KEYS = ['n', 'ne', 'e', 'se', 's', 'sw', 'w', 'nw'] as const

/**
 * 风向角度（风的来向）→ 八方位词条 key 后缀。
 *
 * @param degrees 风向角度，0 = 北，顺时针
 * @returns `n` / `ne` / `e` / `se` / `s` / `sw` / `w` / `nw`
 */
export function windDirectionKey(degrees: number): string {
  const normalized = ((degrees % 360) + 360) % 360
  const index = Math.round(normalized / 45) % 8
  return WIND_KEYS[index]
}

/** 欧洲 AQI 分级词条 key 后缀 */
export type AqiLevel = 'good' | 'fair' | 'moderate' | 'poor' | 'veryPoor' | 'extremelyPoor'

/**
 * 欧洲 AQI → 分级（用于上色与文案）。
 *
 * @param aqi 欧洲 AQI 数值
 * @returns 分级 key 后缀
 */
export function aqiLevel(aqi: number): AqiLevel {
  if (aqi <= 20) return 'good'
  if (aqi <= 40) return 'fair'
  if (aqi <= 60) return 'moderate'
  if (aqi <= 80) return 'poor'
  if (aqi <= 100) return 'veryPoor'
  return 'extremelyPoor'
}

/**
 * 取时间字符串的 `HH:mm` 段。
 *
 * @param iso 当地时间字符串（`YYYY-MM-DDTHH:mm`）
 * @returns `HH:mm`；空串原样返回
 */
export function hhmm(iso: string): string {
  return iso.length >= 16 ? iso.slice(11, 16) : ''
}
