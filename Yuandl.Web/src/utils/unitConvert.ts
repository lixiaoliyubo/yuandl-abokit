/**
 * 单位换算 —— 各域换算系数表（以域基准单位为 1）+ 人民币大写 + 大小写转换
 */
import { hostApi, isHostAvailable } from '@/api/host'
import { HostMessageNames, type ApiClientResponsePayload } from '@/api/messages'
import { onHostEvent } from '@/api/bridge'

/**
 * 🔴 label 用**词条 key** 而非中文原文 —— 这是数据常量，视图层用 `$t()` 取值，
 *    才能随界面语言切换（否则 en-US 下拉里仍是中文）。
 */
export interface UnitDef {
  id: string
  labelKey: string
  /** 相对基准单位的系数：值 = 数量 × 系数（基准单位系数为 1） */
  factor: number
}

export interface UnitDomain {
  id: string
  labelKey: string
  units: UnitDef[]
}

export const UNIT_DOMAINS: UnitDomain[] = [
  {
    id: 'length', labelKey: 'pages.unitConvert.domain.length',
    units: [
      { id: 'km', labelKey: 'pages.unitConvert.unit.length.km', factor: 1000 },
      { id: 'm', labelKey: 'pages.unitConvert.unit.length.m', factor: 1 },
      { id: 'dm', labelKey: 'pages.unitConvert.unit.length.dm', factor: 0.1 },
      { id: 'cm', labelKey: 'pages.unitConvert.unit.length.cm', factor: 0.01 },
      { id: 'mm', labelKey: 'pages.unitConvert.unit.length.mm', factor: 0.001 },
      { id: 'um', labelKey: 'pages.unitConvert.unit.length.um', factor: 1e-6 },
      { id: 'mi', labelKey: 'pages.unitConvert.unit.length.mi', factor: 1609.344 },
      { id: 'yd', labelKey: 'pages.unitConvert.unit.length.yd', factor: 0.9144 },
      { id: 'ft', labelKey: 'pages.unitConvert.unit.length.ft', factor: 0.3048 },
      { id: 'in', labelKey: 'pages.unitConvert.unit.length.in', factor: 0.0254 },
      { id: 'nmi', labelKey: 'pages.unitConvert.unit.length.nmi', factor: 1852 },
      { id: 'li', labelKey: 'pages.unitConvert.unit.length.li', factor: 500 },
      { id: 'chi', labelKey: 'pages.unitConvert.unit.length.chi', factor: 1 / 3 },
    ],
  },
  {
    id: 'weight', labelKey: 'pages.unitConvert.domain.weight',
    units: [
      { id: 't', labelKey: 'pages.unitConvert.unit.weight.t', factor: 1000 },
      { id: 'kg', labelKey: 'pages.unitConvert.unit.weight.kg', factor: 1 },
      { id: 'g', labelKey: 'pages.unitConvert.unit.weight.g', factor: 0.001 },
      { id: 'mg', labelKey: 'pages.unitConvert.unit.weight.mg', factor: 1e-6 },
      { id: 'lb', labelKey: 'pages.unitConvert.unit.weight.lb', factor: 0.45359237 },
      { id: 'oz', labelKey: 'pages.unitConvert.unit.weight.oz', factor: 0.028349523125 },
      { id: 'jin', labelKey: 'pages.unitConvert.unit.weight.jin', factor: 0.5 },
      { id: 'liang', labelKey: 'pages.unitConvert.unit.weight.liang', factor: 0.05 },
      { id: 'ct', labelKey: 'pages.unitConvert.unit.weight.ct', factor: 0.0002 },
    ],
  },
  {
    id: 'area', labelKey: 'pages.unitConvert.domain.area',
    units: [
      { id: 'km2', labelKey: 'pages.unitConvert.unit.area.km2', factor: 1e6 },
      { id: 'ha', labelKey: 'pages.unitConvert.unit.area.ha', factor: 1e4 },
      { id: 'mu', labelKey: 'pages.unitConvert.unit.area.mu', factor: 2000 / 3 },
      { id: 'm2', labelKey: 'pages.unitConvert.unit.area.m2', factor: 1 },
      { id: 'dm2', labelKey: 'pages.unitConvert.unit.area.dm2', factor: 0.01 },
      { id: 'cm2', labelKey: 'pages.unitConvert.unit.area.cm2', factor: 1e-4 },
      { id: 'mi2', labelKey: 'pages.unitConvert.unit.area.mi2', factor: 2589988.110336 },
      { id: 'acre', labelKey: 'pages.unitConvert.unit.area.acre', factor: 4046.8564224 },
      { id: 'ft2', labelKey: 'pages.unitConvert.unit.area.ft2', factor: 0.09290304 },
    ],
  },
  {
    id: 'volume', labelKey: 'pages.unitConvert.domain.volume',
    units: [
      { id: 'm3', labelKey: 'pages.unitConvert.unit.volume.m3', factor: 1 },
      { id: 'L', labelKey: 'pages.unitConvert.unit.volume.L', factor: 0.001 },
      { id: 'mL', labelKey: 'pages.unitConvert.unit.volume.mL', factor: 1e-6 },
      { id: 'gal_us', labelKey: 'pages.unitConvert.unit.volume.gal_us', factor: 0.003785411784 },
      { id: 'gal_uk', labelKey: 'pages.unitConvert.unit.volume.gal_uk', factor: 0.00454609 },
      { id: 'qt', labelKey: 'pages.unitConvert.unit.volume.qt', factor: 0.000946352946 },
      { id: 'pt', labelKey: 'pages.unitConvert.unit.volume.pt', factor: 0.000473176473 },
      { id: 'floz', labelKey: 'pages.unitConvert.unit.volume.floz', factor: 2.95735295625e-5 },
      { id: 'cup', labelKey: 'pages.unitConvert.unit.volume.cup', factor: 0.0002365882365 },
      { id: 'dou', labelKey: 'pages.unitConvert.unit.volume.dou', factor: 0.01 },
    ],
  },
  {
    id: 'speed', labelKey: 'pages.unitConvert.domain.speed',
    units: [
      { id: 'kmh', labelKey: 'pages.unitConvert.unit.speed.kmh', factor: 1 },
      { id: 'ms', labelKey: 'pages.unitConvert.unit.speed.ms', factor: 3.6 },
      { id: 'mph', labelKey: 'pages.unitConvert.unit.speed.mph', factor: 1.609344 },
      { id: 'kn', labelKey: 'pages.unitConvert.unit.speed.kn', factor: 1.852 },
      { id: 'ftps', labelKey: 'pages.unitConvert.unit.speed.ftps', factor: 1.09728 },
      { id: 'mach', labelKey: 'pages.unitConvert.unit.speed.mach', factor: 1225.06 },
    ],
  },
  {
    id: 'pressure', labelKey: 'pages.unitConvert.domain.pressure',
    units: [
      { id: 'Pa', labelKey: 'pages.unitConvert.unit.pressure.Pa', factor: 1 },
      { id: 'kPa', labelKey: 'pages.unitConvert.unit.pressure.kPa', factor: 1000 },
      { id: 'MPa', labelKey: 'pages.unitConvert.unit.pressure.MPa', factor: 1e6 },
      { id: 'bar', labelKey: 'pages.unitConvert.unit.pressure.bar', factor: 1e5 },
      { id: 'atm', labelKey: 'pages.unitConvert.unit.pressure.atm', factor: 101325 },
      { id: 'mmHg', labelKey: 'pages.unitConvert.unit.pressure.mmHg', factor: 133.322387415 },
      { id: 'kgfcm2', labelKey: 'pages.unitConvert.unit.pressure.kgfcm2', factor: 98066.5 },
      { id: 'psi', labelKey: 'pages.unitConvert.unit.pressure.psi', factor: 6894.757293168 },
    ],
  },
  {
    id: 'power', labelKey: 'pages.unitConvert.domain.power',
    units: [
      { id: 'W', labelKey: 'pages.unitConvert.unit.power.W', factor: 1 },
      { id: 'kW', labelKey: 'pages.unitConvert.unit.power.kW', factor: 1000 },
      { id: 'MW', labelKey: 'pages.unitConvert.unit.power.MW', factor: 1e6 },
      { id: 'hp', labelKey: 'pages.unitConvert.unit.power.hp', factor: 745.699872 },
      { id: 'ps', labelKey: 'pages.unitConvert.unit.power.ps', factor: 735.49875 },
      { id: 'kcalh', labelKey: 'pages.unitConvert.unit.power.kcalh', factor: 1.163 },
      { id: 'btuh', labelKey: 'pages.unitConvert.unit.power.btuh', factor: 0.29307107 },
    ],
  },
  {
    id: 'energy', labelKey: 'pages.unitConvert.domain.energy',
    units: [
      { id: 'J', labelKey: 'pages.unitConvert.unit.energy.J', factor: 1 },
      { id: 'kJ', labelKey: 'pages.unitConvert.unit.energy.kJ', factor: 1000 },
      { id: 'cal', labelKey: 'pages.unitConvert.unit.energy.cal', factor: 4.184 },
      { id: 'kcal', labelKey: 'pages.unitConvert.unit.energy.kcal', factor: 4184 },
      { id: 'Wh', labelKey: 'pages.unitConvert.unit.energy.Wh', factor: 3600 },
      { id: 'kWh', labelKey: 'pages.unitConvert.unit.energy.kWh', factor: 3.6e6 },
      { id: 'BTU', labelKey: 'pages.unitConvert.unit.energy.BTU', factor: 1055.05585262 },
      { id: 'ev', labelKey: 'pages.unitConvert.unit.energy.ev', factor: 1.602176634e-19 },
    ],
  },
  {
    id: 'data', labelKey: 'pages.unitConvert.domain.data',
    units: [
      { id: 'bit', labelKey: 'pages.unitConvert.unit.data.bit', factor: 1 },
      { id: 'B', labelKey: 'pages.unitConvert.unit.data.B', factor: 8 },
      { id: 'KB', labelKey: 'pages.unitConvert.unit.data.KB', factor: 8 * 1024 },
      { id: 'MB', labelKey: 'pages.unitConvert.unit.data.MB', factor: 8 * 1024 ** 2 },
      { id: 'GB', labelKey: 'pages.unitConvert.unit.data.GB', factor: 8 * 1024 ** 3 },
      { id: 'TB', labelKey: 'pages.unitConvert.unit.data.TB', factor: 8 * 1024 ** 4 },
      { id: 'kB10', labelKey: 'pages.unitConvert.unit.data.kB10', factor: 8000 },
      { id: 'Mb', labelKey: 'pages.unitConvert.unit.data.Mb', factor: 1e6 },
      { id: 'Gb', labelKey: 'pages.unitConvert.unit.data.Gb', factor: 1e9 },
    ],
  },
  {
    id: 'angle', labelKey: 'pages.unitConvert.domain.angle',
    units: [
      { id: 'deg', labelKey: 'pages.unitConvert.unit.angle.deg', factor: 1 },
      { id: 'rad', labelKey: 'pages.unitConvert.unit.angle.rad', factor: 180 / Math.PI },
      { id: 'grad', labelKey: 'pages.unitConvert.unit.angle.grad', factor: 0.9 },
      { id: 'arcmin', labelKey: 'pages.unitConvert.unit.angle.arcmin', factor: 1 / 60 },
      { id: 'arcsec', labelKey: 'pages.unitConvert.unit.angle.arcsec', factor: 1 / 3600 },
      { id: 'turn', labelKey: 'pages.unitConvert.unit.angle.turn', factor: 360 },
    ],
  },
  {
    id: 'time', labelKey: 'pages.unitConvert.domain.time',
    units: [
      { id: 'ms', labelKey: 'pages.unitConvert.unit.time.ms', factor: 0.001 },
      { id: 's', labelKey: 'pages.unitConvert.unit.time.s', factor: 1 },
      { id: 'min', labelKey: 'pages.unitConvert.unit.time.min', factor: 60 },
      { id: 'h', labelKey: 'pages.unitConvert.unit.time.h', factor: 3600 },
      { id: 'd', labelKey: 'pages.unitConvert.unit.time.d', factor: 86400 },
      { id: 'wk', labelKey: 'pages.unitConvert.unit.time.wk', factor: 604800 },
      { id: 'mo', labelKey: 'pages.unitConvert.unit.time.mo', factor: 2592000 },
      { id: 'yr', labelKey: 'pages.unitConvert.unit.time.yr', factor: 31536000 },
    ],
  },
  {
    id: 'temp', labelKey: 'pages.unitConvert.domain.temp',
    units: [
      { id: 'C', labelKey: 'pages.unitConvert.unit.temp.C', factor: 1 },
      { id: 'F', labelKey: 'pages.unitConvert.unit.temp.F', factor: 1 },
      { id: 'K', labelKey: 'pages.unitConvert.unit.temp.K', factor: 1 },
    ],
  },
]

/** 温度特殊处理，其余走系数表 */
export function convert(value: number, domainId: string, from: string, to: string): number | null {
  if (domainId === 'temp') {
    const c = from === 'C' ? value : from === 'F' ? (value - 32) * 5 / 9 : value - 273.15
    return to === 'C' ? c : to === 'F' ? c * 9 / 5 + 32 : c + 273.15
  }
  const d = UNIT_DOMAINS.find((x) => x.id === domainId)
  if (!d) return null
  const f = d.units.find((u) => u.id === from)
  const t = d.units.find((u) => u.id === to)
  if (!f || !t) return null
  return (value * f.factor) / t.factor
}

// ---------------------------------------------------------------------------
// 人民币大写
// ---------------------------------------------------------------------------

export function rmbUppercase(amount: number): string {
  if (!Number.isFinite(amount)) return ''
  const DIGITS = '零壹贰叁肆伍陆柒捌玖'
  const UNITS = ['', '拾', '佰', '仟']
  const GROUPS = ['', '万', '亿', '兆']
  if (amount === 0) return '零元整'
  let s = amount < 0 ? '负' : ''
  const abs = Math.abs(amount)
  let fen = Math.round(abs * 100)
  const jiao = Math.floor(fen / 10) % 10
  const fenOnly = fen % 10
  const yuan = Math.floor(fen / 100)
  if (yuan === 0 && jiao === 0 && fenOnly > 0) s += fenOnlyPart(fenOnly) + '分'
  else {
    // 整数部分按 4 位一组
    let y = yuan
    const groups: number[] = []
    while (y > 0) {
      groups.push(y % 10000)
      y = Math.floor(y / 10000)
    }
    let out = ''
    for (let i = groups.length - 1; i >= 0; i--) {
      const g = groups[i]
      if (g === 0) {
        // 该组全零，若中间还有组需要补零由后续处理；这里记录跳过
        if (i > 0 && groups[i - 1] > 0 && out) out += '零'
        continue
      }
      let gOut = ''
      let zeroPending = false
      for (let pos = 3; pos >= 0; pos--) {
        const digit = Math.floor(g / 10 ** pos) % 10
        if (digit === 0) {
          if (gOut) zeroPending = true
        } else {
          if (zeroPending) {
            gOut += '零'
            zeroPending = false
          }
          gOut += DIGITS[digit] + UNITS[pos]
        }
      }
      out += gOut + GROUPS[i]
      if (i > 0 && groups[i - 1] > 0 && groups[i - 1] < 1000) out += '零'
    }
    s += (out || '零') + '元'
    if (jiao === 0 && fenOnly === 0) s += '整'
    else {
      if (jiao === 0) s += '零'
      else s += DIGITS[jiao] + '角'
      if (fenOnly > 0) s += fenOnlyPart(fenOnly) + '分'
      else if (jiao !== 0) s += '整'
    }
  }
  return s
}

/** 返回 fen Part。 */
function fenOnlyPart(d: number): string {
  return '零壹贰叁肆伍陆柒捌玖'[d]
}

// ---------------------------------------------------------------------------
// 人民币金额的英文写法（英文支票 / 合同惯用格式）
// ---------------------------------------------------------------------------

/**
 * 英文金额写法 —— `rmbUppercase` 的英文对照。
 *
 * 「壹贰叁…元整」是中文特有的记法，英文界面改用英文金额写法：
 * `One Thousand Two Hundred Thirty-Four Yuan and Fifty Fen Only`
 * （整数部分用英文数词，角分折成「Fen」，末尾 Only 表示「整」）。
 *
 * @param amount 金额（元），支持负数；小数按分四舍五入。
 */
export function rmbAmountEnglish(amount: number): string {
  if (!Number.isFinite(amount)) return ''
  const negative = amount < 0
  const abs = Math.abs(amount)
  const totalFen = Math.round(abs * 100)
  const yuan = Math.floor(totalFen / 100)
  const fen = totalFen % 100

  const parts: string[] = []
  if (yuan > 0) parts.push(`${intToEnglishWords(yuan)} Yuan`)
  if (fen > 0) parts.push(`${intToEnglishWords(fen)} Fen`)
  if (parts.length === 0) parts.push('Zero Yuan')

  return `${negative ? 'Minus ' : ''}${parts.join(' and ')} Only`
}

/** 英文数词（0 ~ 10^15，够人民币金额用） */
function intToEnglishWords(n: number): string {
  const ONES = [
    'Zero', 'One', 'Two', 'Three', 'Four', 'Five', 'Six', 'Seven', 'Eight', 'Nine',
    'Ten', 'Eleven', 'Twelve', 'Thirteen', 'Fourteen', 'Fifteen', 'Sixteen',
    'Seventeen', 'Eighteen', 'Nineteen',
  ]
  const TENS = ['', '', 'Twenty', 'Thirty', 'Forty', 'Fifty', 'Sixty', 'Seventy', 'Eighty', 'Ninety']
  const SCALES = ['', 'Thousand', 'Million', 'Billion', 'Trillion', 'Quadrillion']

  /** 返回千位以下。 */
  function under1000(v: number): string {
    const out: string[] = []
    const hundred = Math.floor(v / 100)
    const rest = v % 100
    if (hundred > 0) out.push(`${ONES[hundred]} Hundred`)
    if (rest >= 20) {
      const t = TENS[Math.floor(rest / 10)]!
      const o = rest % 10
      out.push(o > 0 ? `${t}-${ONES[o]}` : t)
    } else if (rest > 0) {
      out.push(ONES[rest]!)
    }
    return out.join(' ')
  }

  if (n === 0) return 'Zero'
  const groups: number[] = []
  let rest = n
  while (rest > 0) {
    groups.push(rest % 1000)
    rest = Math.floor(rest / 1000)
  }
  const out: string[] = []
  for (let i = groups.length - 1; i >= 0; i--) {
    const g = groups[i]!
    if (g === 0) continue
    const words = under1000(g)
    const scale = SCALES[i]
    out.push(scale ? `${words} ${scale}` : words)
  }
  return out.join(' ')
}

// ---------------------------------------------------------------------------
// 大小写转换
// ---------------------------------------------------------------------------

export type CaseMode = 'upper' | 'lower' | 'capitalize' | 'camel' | 'pascal' | 'snake' | 'kebab' | 'constant'

/** 英文大小写/命名风格转换 */
export function convertCase(text: string, mode: CaseMode): string {
  switch (mode) {
    case 'upper': return text.toUpperCase()
    case 'lower': return text.toLowerCase()
    case 'capitalize': return text.replace(/\b\p{L}+/gu, (w) => w[0]!.toUpperCase() + w.slice(1).toLowerCase())
    case 'camel':
    case 'pascal': {
      const words = splitWords(text)
      const joined = words.map((w, i) => (i === 0 && mode === 'camel' ? w.toLowerCase() : w[0]!.toUpperCase() + w.slice(1).toLowerCase())).join('')
      return joined
    }
    case 'snake': return splitWords(text).map((w) => w.toLowerCase()).join('_')
    case 'kebab': return splitWords(text).map((w) => w.toLowerCase()).join('-')
    case 'constant': return splitWords(text).map((w) => w.toUpperCase()).join('_')
  }
}

/** 拆分单词。 */
function splitWords(text: string): string[] {
  return text
    .replace(/([a-z0-9])([A-Z])/g, '$1 $2')
    .replace(/[_\-\s]+/g, ' ')
    .trim()
    .split(/\s+/)
    .filter(Boolean)
}

export const CASE_MODES: { id: CaseMode; labelKey: string }[] = [
  { id: 'upper', labelKey: 'pages.unitConvert.case.upper' },
  { id: 'lower', labelKey: 'pages.unitConvert.case.lower' },
  { id: 'capitalize', labelKey: 'pages.unitConvert.case.capitalize' },
  { id: 'camel', labelKey: 'pages.unitConvert.case.camel' },
  { id: 'pascal', labelKey: 'pages.unitConvert.case.pascal' },
  { id: 'snake', labelKey: 'pages.unitConvert.case.snake' },
  { id: 'kebab', labelKey: 'pages.unitConvert.case.kebab' },
  { id: 'constant', labelKey: 'pages.unitConvert.case.constant' },
]

// ---------------------------------------------------------------------------
// 汇率换算
// ---------------------------------------------------------------------------

/** 汇率换算：frankfurter.app 免费无密钥、允许 CORS */
export interface RateResult { rate: number; date: string }

/** 宿主未提供该币种时的错误标识（页面据此给出本地化提示） */
export const ERR_RATE_UNSUPPORTED = 'ERR_RATE_UNSUPPORTED'

/**
 * 🔴 2026-10-30（UX 方案 #9）：汇率获取**必须经宿主 HTTP 通道**。
 *    页面源是 `https://app.yuandl/`，前端 `fetch` 任意第三方接口会被
 *    同源策略（CORS）拦死 —— 这正是「Failed to fetch」的根因
 *    （见 `NativeBridge.Http` 类注释与 `api/host.ts` 的网络域约定）。
 *    纯浏览器 `fetch` 仅作为「宿主不可用」时的最后兜底。
 */

/** 宿主 HTTP GET 一次并取响应正文（httpSend taskId → `apiclient.response` 一次性事件）。 */
async function hostGetText(url: string): Promise<string> {
  const { taskId } = await hostApi.apiClient.httpSend({
    method: 'GET',
    url,
    options: { timeoutMs: 8000, followRedirects: true },
  })
  return await new Promise<string>((resolve, reject) => {
    const off = onHostEvent<ApiClientResponsePayload>(HostMessageNames.ApiClientResponse, (payload) => {
      if (payload.taskId !== taskId) return
      off()
      const res = payload.response
      // 网络层失败（含超时/取消）也是「正常结论」：ok=false + errorCode
      if (!res.ok) {
        // 失败原因优先回词条 key（页面负责翻译），否则回宿主兜底原文
        reject(new Error(res.errorMessageKey || res.errorCode || 'pages.unitConvert.errRateNetwork'))
        return
      }
      resolve(res.bodyText ?? '')
    })
  })
}

/** 解析 frankfurter.app 的 `latest` 响应。 */
function parseFrankfurter(text: string, to: string): RateResult {
  const json = JSON.parse(text) as { rates?: Record<string, number>; date?: string }
  const rate = json.rates?.[to]
  if (!rate) throw new Error(ERR_RATE_UNSUPPORTED)
  return { rate, date: json.date ?? '' }
}

/** 解析 open.er-api.com 的 `latest` 响应（备用源，字段名不同）。 */
function parseErApi(text: string, to: string): RateResult {
  const json = JSON.parse(text) as {
    result?: string
    rates?: Record<string, number>
    time_last_update_unix?: number
  }
  const rate = json.rates?.[to]
  if (!rate) throw new Error(ERR_RATE_UNSUPPORTED)
  // 备用源只给 unix 时间戳，转成与 frankfurter 同构的日期串
  const date = json.time_last_update_unix
    ? new Date(json.time_last_update_unix * 1000).toISOString().slice(0, 10)
    : ''
  return { rate, date }
}

/**
 * 拉取 Rate（多源回退：frankfurter → er-api → 浏览器直连兜底）。
 *
 * 🔴 每个源失败都静默换下一个 —— 用户只关心「拿到没有」；
 *    全部失败才把最后一个错误抛给页面（词条 key 由页面翻译）。
 */
export async function fetchRate(from: string, to: string): Promise<RateResult> {
  let lastError: Error = new Error(ERR_RATE_UNSUPPORTED)

  // 源 1：frankfurter.app（ECB 数据，支持全部内置币种）
  try {
    return parseFrankfurter(await hostGetText(`https://api.frankfurter.app/latest?from=${from}&to=${to}`), to)
  } catch (error) {
    lastError = error instanceof Error ? error : new Error(ERR_RATE_UNSUPPORTED)
  }

  // 源 2：open.er-api.com（免费无密钥，币种更全）
  try {
    return parseErApi(await hostGetText(`https://open.er-api.com/v6/latest/${from}`), to)
  } catch (error) {
    lastError = error instanceof Error ? error : new Error(ERR_RATE_UNSUPPORTED)
  }

  // 兜底：宿主不在（纯浏览器调试）时直连试一次；宿主在时 CORS 必挂，跳过
  if (!isHostAvailable()) {
    try {
      const res = await fetch(`https://api.frankfurter.app/latest?from=${from}&to=${to}`)
      if (res.ok) return parseFrankfurter(await res.text(), to)
    } catch (error) {
      lastError = error instanceof Error ? error : new Error(ERR_RATE_UNSUPPORTED)
    }
  }

  throw lastError
}


export const CURRENCIES = ['CNY', 'USD', 'EUR', 'JPY', 'GBP', 'HKD', 'KRW', 'SGD', 'AUD', 'CAD', 'CHF', 'THB']
