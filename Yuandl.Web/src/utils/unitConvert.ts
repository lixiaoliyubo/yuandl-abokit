/**
 * 单位换算 —— 各域换算系数表（以域基准单位为 1）+ 人民币大写 + 大小写转换
 */

export interface UnitDef {
  id: string
  label: string
  /** 相对基准单位的系数：值 = 数量 × 系数（基准单位系数为 1） */
  factor: number
}

export interface UnitDomain {
  id: string
  label: string
  units: UnitDef[]
}

export const UNIT_DOMAINS: UnitDomain[] = [
  {
    id: 'length', label: '长度',
    units: [
      { id: 'km', label: '千米 km', factor: 1000 },
      { id: 'm', label: '米 m', factor: 1 },
      { id: 'dm', label: '分米 dm', factor: 0.1 },
      { id: 'cm', label: '厘米 cm', factor: 0.01 },
      { id: 'mm', label: '毫米 mm', factor: 0.001 },
      { id: 'um', label: '微米 μm', factor: 1e-6 },
      { id: 'mi', label: '英里 mi', factor: 1609.344 },
      { id: 'yd', label: '码 yd', factor: 0.9144 },
      { id: 'ft', label: '英尺 ft', factor: 0.3048 },
      { id: 'in', label: '英寸 in', factor: 0.0254 },
      { id: 'nmi', label: '海里 nmi', factor: 1852 },
      { id: 'li', label: '里（市里）', factor: 500 },
      { id: 'chi', label: '尺（市尺）', factor: 1 / 3 },
    ],
  },
  {
    id: 'weight', label: '重量',
    units: [
      { id: 't', label: '吨 t', factor: 1000 },
      { id: 'kg', label: '千克 kg', factor: 1 },
      { id: 'g', label: '克 g', factor: 0.001 },
      { id: 'mg', label: '毫克 mg', factor: 1e-6 },
      { id: 'lb', label: '磅 lb', factor: 0.45359237 },
      { id: 'oz', label: '盎司 oz', factor: 0.028349523125 },
      { id: 'jin', label: '斤', factor: 0.5 },
      { id: 'liang', label: '两', factor: 0.05 },
      { id: 'ct', label: '克拉 ct', factor: 0.0002 },
    ],
  },
  {
    id: 'area', label: '面积',
    units: [
      { id: 'km2', label: '平方千米 km²', factor: 1e6 },
      { id: 'ha', label: '公顷 ha', factor: 1e4 },
      { id: 'mu', label: '亩', factor: 2000 / 3 },
      { id: 'm2', label: '平方米 m²', factor: 1 },
      { id: 'dm2', label: '平方分米 dm²', factor: 0.01 },
      { id: 'cm2', label: '平方厘米 cm²', factor: 1e-4 },
      { id: 'mi2', label: '平方英里 mi²', factor: 2589988.110336 },
      { id: 'acre', label: '英亩 acre', factor: 4046.8564224 },
      { id: 'ft2', label: '平方英尺 ft²', factor: 0.09290304 },
    ],
  },
  {
    id: 'volume', label: '体积',
    units: [
      { id: 'm3', label: '立方米 m³', factor: 1 },
      { id: 'L', label: '升 L', factor: 0.001 },
      { id: 'mL', label: '毫升 mL', factor: 1e-6 },
      { id: 'gal_us', label: '加仑(美) gal', factor: 0.003785411784 },
      { id: 'gal_uk', label: '加仑(英) gal', factor: 0.00454609 },
      { id: 'qt', label: '夸脱(美) qt', factor: 0.000946352946 },
      { id: 'pt', label: '品脱(美) pt', factor: 0.000473176473 },
      { id: 'floz', label: '液量盎司(美) fl oz', factor: 2.95735295625e-5 },
      { id: 'cup', label: '杯 cup', factor: 0.0002365882365 },
      { id: 'dou', label: '斗（市斗）', factor: 0.01 },
    ],
  },
  {
    id: 'speed', label: '速度',
    units: [
      { id: 'kmh', label: '千米/时 km/h', factor: 1 },
      { id: 'ms', label: '米/秒 m/s', factor: 3.6 },
      { id: 'mph', label: '英里/时 mph', factor: 1.609344 },
      { id: 'kn', label: '节 kn', factor: 1.852 },
      { id: 'ftps', label: '英尺/秒 ft/s', factor: 1.09728 },
      { id: 'mach', label: '马赫 Mach(海平面)', factor: 1225.06 },
    ],
  },
  {
    id: 'pressure', label: '压力',
    units: [
      { id: 'Pa', label: '帕斯卡 Pa', factor: 1 },
      { id: 'kPa', label: '千帕 kPa', factor: 1000 },
      { id: 'MPa', label: '兆帕 MPa', factor: 1e6 },
      { id: 'bar', label: '巴 bar', factor: 1e5 },
      { id: 'atm', label: '标准大气压 atm', factor: 101325 },
      { id: 'mmHg', label: '毫米汞柱 mmHg', factor: 133.322387415 },
      { id: 'kgfcm2', label: '千克力/厘米²', factor: 98066.5 },
      { id: 'psi', label: '磅/英寸² psi', factor: 6894.757293168 },
    ],
  },
  {
    id: 'power', label: '功率',
    units: [
      { id: 'W', label: '瓦特 W', factor: 1 },
      { id: 'kW', label: '千瓦 kW', factor: 1000 },
      { id: 'MW', label: '兆瓦 MW', factor: 1e6 },
      { id: 'hp', label: '马力(机械) hp', factor: 745.699872 },
      { id: 'ps', label: '马力(公制) PS', factor: 735.49875 },
      { id: 'kcalh', label: '千卡/时 kcal/h', factor: 1.163 },
      { id: 'btuh', label: '英热/时 BTU/h', factor: 0.29307107 },
    ],
  },
  {
    id: 'energy', label: '能量',
    units: [
      { id: 'J', label: '焦耳 J', factor: 1 },
      { id: 'kJ', label: '千焦 kJ', factor: 1000 },
      { id: 'cal', label: '卡路里 cal', factor: 4.184 },
      { id: 'kcal', label: '千卡 kcal', factor: 4184 },
      { id: 'Wh', label: '瓦时 Wh', factor: 3600 },
      { id: 'kWh', label: '千瓦时(度) kWh', factor: 3.6e6 },
      { id: 'BTU', label: '英热单位 BTU', factor: 1055.05585262 },
      { id: 'ev', label: '电子伏 eV', factor: 1.602176634e-19 },
    ],
  },
  {
    id: 'data', label: '存储',
    units: [
      { id: 'bit', label: '比特 bit', factor: 1 },
      { id: 'B', label: '字节 B', factor: 8 },
      { id: 'KB', label: 'KB (1024)', factor: 8 * 1024 },
      { id: 'MB', label: 'MB', factor: 8 * 1024 ** 2 },
      { id: 'GB', label: 'GB', factor: 8 * 1024 ** 3 },
      { id: 'TB', label: 'TB', factor: 8 * 1024 ** 4 },
      { id: 'kB10', label: 'kB (1000)', factor: 8000 },
      { id: 'Mb', label: '兆比特 Mb', factor: 1e6 },
      { id: 'Gb', label: '吉比特 Gb', factor: 1e9 },
    ],
  },
  {
    id: 'angle', label: '角度',
    units: [
      { id: 'deg', label: '度 °', factor: 1 },
      { id: 'rad', label: '弧度 rad', factor: 180 / Math.PI },
      { id: 'grad', label: '梯度 gon', factor: 0.9 },
      { id: 'arcmin', label: '角分 ′', factor: 1 / 60 },
      { id: 'arcsec', label: '角秒 ″', factor: 1 / 3600 },
      { id: 'turn', label: '圈 turn', factor: 360 },
    ],
  },
  {
    id: 'time', label: '时间',
    units: [
      { id: 'ms', label: '毫秒 ms', factor: 0.001 },
      { id: 's', label: '秒 s', factor: 1 },
      { id: 'min', label: '分钟 min', factor: 60 },
      { id: 'h', label: '小时 h', factor: 3600 },
      { id: 'd', label: '天 d', factor: 86400 },
      { id: 'wk', label: '周 wk', factor: 604800 },
      { id: 'mo', label: '月(30天)', factor: 2592000 },
      { id: 'yr', label: '年(365天)', factor: 31536000 },
    ],
  },
  {
    id: 'temp', label: '温度',
    units: [
      { id: 'C', label: '摄氏度 °C', factor: 1 },
      { id: 'F', label: '华氏度 °F', factor: 1 },
      { id: 'K', label: '开尔文 K', factor: 1 },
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

/** 人民币数字大写（含负数/零/角分处理） */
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

function fenOnlyPart(d: number): string {
  return '零壹贰叁肆伍陆柒捌玖'[d]
}

/**
 * 人民币金额的**英文**写法（SAYING "… AND …" 风格）。
 *
 * 🔴 为什么需要：`rmbUppercase` 输出的是中文大写（壹贰叁…元整），
 *    那是**中文特有**的记法 —— 英文界面里显示它既看不懂也不该出现。
 *    英文按惯例写成 "One Hundred Twenty-Three Yuan and Fifty-Fen Only"。
 *
 * @param amount 金额（元）
 */
export function rmbAmountEnglish(amount: number): string {
  if (!Number.isFinite(amount)) return ''
  const ONES = [
    'Zero', 'One', 'Two', 'Three', 'Four', 'Five', 'Six', 'Seven', 'Eight', 'Nine',
    'Ten', 'Eleven', 'Twelve', 'Thirteen', 'Fourteen', 'Fifteen', 'Sixteen',
    'Seventeen', 'Eighteen', 'Nineteen',
  ]
  const TENS = ['', '', 'Twenty', 'Thirty', 'Forty', 'Fifty', 'Sixty', 'Seventy', 'Eighty', 'Ninety']

  /** 0–999 转英文 */
  function under1000(n: number): string {
    if (n === 0) return ''
    if (n < 20) return ONES[n]
    if (n < 100) {
      const t = TENS[Math.floor(n / 10)]
      const r = n % 10
      return r ? `${t}-${ONES[r]}` : t
    }
    const h = Math.floor(n / 100)
    const r = n % 100
    const head = `${ONES[h]} Hundred`
    return r ? `${head} ${under1000(r)}` : head
  }

  const sign = amount < 0 ? 'Minus ' : ''
  const abs = Math.abs(amount)
  const fenTotal = Math.round(abs * 100)
  const yuan = Math.floor(fenTotal / 100)
  const jiao = Math.floor(fenTotal / 10) % 10
  const fen = fenTotal % 10

  if (yuan === 0 && jiao === 0 && fen === 0) return `${sign}Zero Yuan Only`

  // 整数部分：按千位分组
  const groups: number[] = []
  let y = yuan
  while (y > 0) {
    groups.push(y % 1000)
    y = Math.floor(y / 1000)
  }
  const groupWords = ['Thousand', 'Million', 'Billion', 'Trillion']
  const parts: string[] = []
  for (let i = groups.length - 1; i >= 0; i--) {
    const g = groups[i]
    if (g === 0) continue
    parts.push(`${under1000(g)}${i > 0 ? ' ' + groupWords[i - 1] : ''}`)
  }
  let out = parts.length ? parts.join(' ') : 'Zero'

  const decimals: string[] = []
  if (jiao > 0) decimals.push(`${ONES[jiao]} Jiao`)
  if (fen > 0) decimals.push(`${ONES[fen]} Fen`)
  if (decimals.length) out += ` and ${decimals.join(' and ')} Only`
  else out += ' Only'

  return `${sign}${out}`
}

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

function splitWords(text: string): string[] {
  return text
    .replace(/([a-z0-9])([A-Z])/g, '$1 $2')
    .replace(/[_\-\s]+/g, ' ')
    .trim()
    .split(/\s+/)
    .filter(Boolean)
}

export const CASE_MODES: { id: CaseMode; label: string }[] = [
  { id: 'upper', label: '全大写' },
  { id: 'lower', label: '全小写' },
  { id: 'capitalize', label: '句首大写' },
  { id: 'camel', label: '小驼峰 camelCase' },
  { id: 'pascal', label: '大驼峰 PascalCase' },
  { id: 'snake', label: '下划线 snake_case' },
  { id: 'kebab', label: '中划线 kebab-case' },
  { id: 'constant', label: '常量 CONSTANT_CASE' },
]

/** 汇率换算：frankfurter.app 免费无密钥、允许 CORS */
export interface RateResult { rate: number; date: string }

export async function fetchRate(from: string, to: string): Promise<RateResult> {
  const res = await fetch(`https://api.frankfurter.app/latest?from=${from}&to=${to}`)
  if (!res.ok) throw new Error(`HTTP ${res.status}`)
  const json = (await res.json()) as { rates: Record<string, number>; date: string }
  const rate = json.rates[to]
  if (!rate) throw new Error('该币种不支持')
  return { rate, date: json.date }
}

export const CURRENCIES = ['CNY', 'USD', 'EUR', 'JPY', 'GBP', 'HKD', 'KRW', 'SGD', 'AUD', 'CAD', 'CHF', 'THB']
