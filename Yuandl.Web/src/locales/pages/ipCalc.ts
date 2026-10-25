/**
 * ipCalc 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。 */

import type { PageMessages } from '../catalog-types/types'

const zh = {
  inputPlaceholder: "192.168.1.0/24 或 192.168.1.10 255.255.255.0",
  prepend: "IP / CIDR",
  example: "示例",
  /** 输入无法解析（utils/ipCalc.ts 抛出的 parseFailed） */
  parseFailed: "无法解析输入，示例：192.168.1.0/24 或 192.168.1.10 255.255.255.0",
  resultTitle: "计算结果",
  copyAll: "复制全部",
  labelNetwork: "网络地址",
  labelNetmask: "子网掩码",
  labelWildcard: "反掩码",
  labelBroadcast: "广播地址",
  labelHostRange: "可用主机范围",
  labelHostCount: "可用主机数",
  labelHex: "十六进制",
  labelNetworkBinary: "网络地址（二进制）",
  labelAddressType: "地址性质",
  /** 可用主机数：{usable}（总 {total}） */
  hostCount: "{usable}（总 {total}）",
  typeLoopback: "回环地址",
  typeLinkLocal: "链路本地",
  typePrivate: "私网地址",
  typePublic: "公网地址",
  splitTitle: "拆分子网",
  /** 「把 /24 拆为」中的前半句 */
  splitInto: "把 /{cidr} 拆为",
  /** 「，预览前」 */
  splitPreview: "，预览前",
  /** 「个」 */
  splitUnit: "个",
  colSubnet: "子网",
  colHostRange: "可用主机范围",
  newPrefixTip: "新前缀需大于当前前缀",
  convTitle: "换算小工具",
  convIp2Int: "IP → 整数",
  convInt2Ip: "整数 → IP",
  convMask2Cidr: "掩码 → 位数",
  convPlaceholderInt: "如 3232235786",
  convPlaceholderIp: "IP 或掩码",
  applyToTop: "应用到上方",
  invalidIp: "无效 IP",
  invalidInteger: "无效整数",
  nonContiguousMask: "非连续掩码",
  maskHint: "输入掩码如 255.255.255.0",
  invalidInput: "输入无效",
  /** 整数（十进制 + 十六进制） */
  intFormat: "{n}（0x{hex}）",
  copied: "已复制",
  copyFailed: "复制失败",
} as const

const en: PageMessages<typeof zh> = {
  inputPlaceholder: "192.168.1.0/24 or 192.168.1.10 255.255.255.0",
  prepend: "IP / CIDR",
  example: "Example",
  parseFailed: "Cannot parse the input, e.g. 192.168.1.0/24 or 192.168.1.10 255.255.255.0",
  resultTitle: "Result",
  copyAll: "Copy all",
  labelNetwork: "Network address",
  labelNetmask: "Subnet mask",
  labelWildcard: "Wildcard mask",
  labelBroadcast: "Broadcast address",
  labelHostRange: "Usable host range",
  labelHostCount: "Usable hosts",
  labelHex: "Hexadecimal",
  labelNetworkBinary: "Network address (binary)",
  labelAddressType: "Address type",
  hostCount: "{usable} (total {total})",
  typeLoopback: "Loopback",
  typeLinkLocal: "Link-local",
  typePrivate: "Private",
  typePublic: "Public",
  splitTitle: "Split subnets",
  splitInto: "Split /{cidr} into",
  splitPreview: ", preview the first",
  splitUnit: "subnets",
  colSubnet: "Subnet",
  colHostRange: "Usable host range",
  newPrefixTip: "The new prefix must be longer than the current one",
  convTitle: "Conversion helpers",
  convIp2Int: "IP → integer",
  convInt2Ip: "Integer → IP",
  convMask2Cidr: "Mask → prefix length",
  convPlaceholderInt: "e.g. 3232235786",
  convPlaceholderIp: "IP or mask",
  applyToTop: "Apply to the input above",
  invalidIp: "Invalid IP",
  invalidInteger: "Invalid integer",
  nonContiguousMask: "Non-contiguous mask",
  maskHint: "Enter a mask such as 255.255.255.0",
  invalidInput: "Invalid input",
  intFormat: "{n} (0x{hex})",
  copied: "Copied",
  copyFailed: "Copy failed",
}

export default { zh, en }
