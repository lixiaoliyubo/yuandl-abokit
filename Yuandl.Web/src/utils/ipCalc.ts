/**
 * IPv4 / CIDR 子网计算 —— 纯函数，无副作用
 */

export interface SubnetInfo {
  /** 用户原始输入串（未做归一化，用于结果回显） */
  input: string
  /** 成功标志，恒为 true；失败走 `SubnetError` */
  valid: true
  /** 前缀长度（0~32） */
  cidr: number
  /** 网络地址（主机位全 0），点分十进制 */
  network: string
  /** 广播地址（主机位全 1），点分十进制 */
  broadcast: string
  /** 子网掩码，点分十进制 */
  netmask: string
  /** 反掩码（掩码取反，通配符地址） */
  wildcard: string
  /** 第一个可用主机地址；/31、/32 时退化为网络地址本身 */
  firstHost: string
  /** 最后一个可用主机地址；/31、/32 时退化为广播地址本身 */
  lastHost: string
  /** 地址总数 = 2^(32-cidr)，含网络与广播地址 */
  totalHosts: number
  /** 可用主机数 = totalHosts-2；/31、/32 不扣减，等于 totalHosts */
  usableHosts: number
  /** 是否私有地址（10/8、172.16/12、192.168/16） */
  isPrivate: boolean
  /** 是否回环地址（127/8） */
  isLoopback: boolean
  /** 是否链路本地地址（169.254/16） */
  isLinkLocal: boolean
  /** 网络地址的无符号 32 位整数形式，供后续位运算 */
  networkInt: number
  /** 二进制形式的网络地址（按 8 位分组便于阅读） */
  networkBinary: string
}

export interface SubnetError {
  /** 失败标志，恒为 false；用于与 `SubnetInfo` 做区分式联合 */
  valid: false
  /**
   * 🔴 错误文案用**词条 key** 而非中文原文 —— 该文案由视图直接显示在
   *    el-alert 上，视图按 `$t()` 取值才能随界面语言切换。
   */
  messageKey: string
}

const IPV4_RE = /^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})$/

/** 将 IP 转换为 Int。 */
export function ipToInt(ip: string): number | null {
  const m = IPV4_RE.exec(ip.trim())
  if (!m) return null
  let n = 0
  for (let i = 1; i <= 4; i++) {
    const oct = Number(m[i])
    if (oct > 255) return null
    n = n * 256 + oct
  }
  return n >>> 0
}

/** 将 int 转换为 IP。 */
export function intToIp(n: number): string {
  return [(n >>> 24) & 255, (n >>> 16) & 255, (n >>> 8) & 255, n & 255].join('.')
}

/** "192.168.1.10" / "192.168.1.0/24" / "192.168.1.10 255.255.255.0" → {ip, cidr} */
export function parseInput(input: string): { ip: string; cidr: number } | null {
  const s = input.trim()
  if (!s) return null
  const slash = s.indexOf('/')
  if (slash >= 0) {
    const ip = s.slice(0, slash)
    const cidr = Number(s.slice(slash + 1))
    if (ipToInt(ip) === null || !Number.isInteger(cidr) || cidr < 0 || cidr > 32) return null
    return { ip, cidr }
  }
  const parts = s.split(/[\s,]+/).filter(Boolean)
  if (parts.length === 2 && ipToInt(parts[0]) !== null) {
    // 掩码形式：转成位数
    const maskInt = ipToInt(parts[1])
    if (maskInt === null) return null
    const cidr = maskToCidr(maskInt)
    if (cidr === -1) return null
    return { ip: parts[0], cidr }
  }
  if (ipToInt(s) !== null) return { ip: s, cidr: 32 }
  return null
}

/** 连续掩码 → 位数；非连续返回 -1 */
export function maskToCidr(maskInt: number): number {
  let cidr = 0
  let m = maskInt >>> 0
  while (m & 0x80000000) {
    cidr++
    m = (m << 1) >>> 0
  }
  return m === 0 ? cidr : -1
}

/** 将 CIDR 转换为掩码 Int。 */
export function cidrToMaskInt(cidr: number): number {
  return cidr === 0 ? 0 : (0xffffffff << (32 - cidr)) >>> 0
}

/** 计算子网。 */
export function calcSubnet(input: string): SubnetInfo | SubnetError {
  const parsed = parseInput(input)
  if (!parsed) return { valid: false, messageKey: 'pages.ipCalc.parseFailed' }
  const { ip, cidr } = parsed
  const ipInt = ipToInt(ip)!
  const maskInt = cidrToMaskInt(cidr)
  const networkInt = (ipInt & maskInt) >>> 0
  const broadcastInt = (networkInt | (~maskInt >>> 0)) >>> 0
  const total = 2 ** (32 - cidr)
  const usable = cidr >= 31 ? total : total - 2
  return {
    input,
    valid: true,
    cidr,
    network: intToIp(networkInt),
    broadcast: intToIp(broadcastInt),
    netmask: intToIp(maskInt),
    wildcard: intToIp(~maskInt >>> 0),
    firstHost: cidr >= 31 ? intToIp(networkInt) : intToIp(networkInt + 1),
    lastHost: cidr >= 31 ? intToIp(broadcastInt) : intToIp(broadcastInt - 1),
    totalHosts: total,
    usableHosts: usable,
    isPrivate:
      (ipInt >>> 24) === 10 ||
      ((ipInt >>> 16) & 0xffff) >= 0xAC10 && ((ipInt >>> 16) & 0xffff) <= 0xAC1F ||
      ((ipInt >>> 16) & 0xffff) >= 0xC0A8 && ((ipInt >>> 16) & 0xffff) <= 0xC0A9,
    isLoopback: (ipInt >>> 24) === 127,
    isLinkLocal: (ipInt >>> 16) === 0xA9FE,
    networkInt,
    networkBinary: [24, 16, 8, 0].map((s) => ((networkInt >>> s) & 255).toString(2).padStart(8, '0')).join('.'),
  }
}

/** 按新前缀拆分子网，返回前 count 个 */
export function splitSubnets(baseNetwork: string, baseCidr: number, newCidr: number, count: number): { network: string; cidr: number; range: string }[] {
  if (newCidr <= baseCidr || newCidr > 32) return []
  const baseInt = ipToInt(baseNetwork) ?? 0
  const size = 2 ** (32 - newCidr)
  const out: { network: string; cidr: number; range: string }[] = []
  const total = 2 ** (newCidr - baseCidr)
  const n = Math.min(count, total)
  for (let i = 0; i < n; i++) {
    const netInt = (baseInt + i * size) >>> 0
    out.push({
      network: intToIp(netInt),
      cidr: newCidr,
      range: `${intToIp(netInt + 1)} - ${intToIp(netInt + size - 2)}`,
    })
  }
  return out
}

/** 十六进制形式（如 C0A8010A） */
export function ipToHex(ip: string): string {
  const n = ipToInt(ip)
  return n === null ? '' : (n >>> 0).toString(16).toUpperCase().padStart(8, '0').replace(/(..)(..)(..)(..)/, '$1 $2 $3 $4')
}
