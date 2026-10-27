/**
 * ipLookup 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 归属地数据本身（国家 / 省 / 市 / 运营商等）是接口返回的**内容**，不翻译；
 * - 接口请求语言跟随界面语言（`utils/ipLookup.ts` 的 `lang` 参数），
 *   所以英文态下国家名也是英文，不会出现「中文地名混在英文界面里」。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  selfTitle: "本机公网 IP",
  refresh: "刷新",
  copyIpTitle: "复制 IP",
  fromSource: "来自 {source}",
  selfFailedTitle: "获取本机公网 IP 失败",
  notLoaded: "尚未获取",
  lookupTitle: "归属地查询",
  ipPlaceholder: "输入 IPv4，如 8.8.8.8",
  search: "查询",
  dataSource: "数据来源",
  queryFailedTitle: "查询失败",
  lookupHint: "支持任意公网 IPv4 的归属地 / 运营商 / ASN / 时区；免费接口有限速，请勿高频查询",
  copied: "已复制",
  copyFailed: "复制失败",
  selfFailed: "获取本机公网 IP 失败：{msg}",
  invalidIp: "请输入合法的 IPv4 地址",
  queryFailed: "查询失败：{msg}",
  rows: {
    country: "国家 / 地区",
    region: "省 / 市",
    coords: "经纬度",
    timezone: "时区",
    isp: "运营商 / 组织",
  },
  errors: {
    allSourcesFailed: "所有接口均不可用：{detail}",
    unknown: "查询失败：{msg}",
  },
} as const

const en: PageMessages<typeof zh> = {
  selfTitle: "Public IP",
  refresh: "Refresh",
  copyIpTitle: "Copy IP",
  fromSource: "from {source}",
  selfFailedTitle: "Failed to fetch the public IP",
  notLoaded: "Not fetched yet",
  lookupTitle: "Geolocation lookup",
  ipPlaceholder: "Enter an IPv4 address, e.g. 8.8.8.8",
  search: "Search",
  dataSource: "Data source",
  queryFailedTitle: "Lookup failed",
  lookupHint: "Geolocation / ISP / ASN / time zone for any public IPv4; the free APIs are rate-limited, so please avoid frequent queries",
  copied: "Copied",
  copyFailed: "Copy failed",
  selfFailed: "Failed to fetch the public IP: {msg}",
  invalidIp: "Please enter a valid IPv4 address",
  queryFailed: "Lookup failed: {msg}",
  rows: {
    country: "Country / Region",
    region: "State / City",
    coords: "Coordinates",
    timezone: "Time zone",
    isp: "ISP / Organization",
  },
  errors: {
    allSourcesFailed: "All lookup services are unavailable: {detail}",
    unknown: "Lookup failed: {msg}",
  },
}

export default { zh, en }
