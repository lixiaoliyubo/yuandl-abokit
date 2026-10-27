/**
 * whois 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - whois 返回的**字段名与字段值**是被展示的数据，不翻译、不入词条；
 * - 技术名词（Whois / IANA / TCP 43 / GDPR / DNS）保留原文。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  placeholder: "域名或 IP，如 example.com / 8.8.8.8",
  query: "查询",
  viewParsed: "结构化",
  viewRaw: "原文",
  copyRaw: "复制原文",
  requery: "重新查询",
  authServer: "权威服务器",
  resultTitle: "{query} 查询结果",
  fieldCount: "{count} 个字段",
  colField: "字段",
  colValue: "值",
  otherFields: "其它字段（{count}）",
  noCommonFields: "未识别出常见字段，请切到「原文」查看",
  tipIntro: "Whois 走 TCP 43 明文协议（浏览器发不出这种连接，故由宿主导航）：先问 IANA 拿到该后缀的权威服务器，再查一次。",
  tipFields: "常见字段：注册商、创建/到期时间、域名状态（clientTransferProhibited 等）、DNS 服务器、注册人国家",
  tipPrivacy: ".cn 等部分后缀注册局会隐藏注册人信息（GDPR/隐私政策）",
  tipFirewall: "公司网络/防火墙可能封 43 端口，失败时会明确提示原因",
  warnEmpty: "请输入域名或 IP",
  warnEmptyResponse: "服务器返回空内容",
  copied: "已复制原文",
  errQuery: "查询失败：{msg}",
  daysLeft: "剩余 {days} 天",
  daysExpired: "已过期 {days} 天",
} as const

const en: PageMessages<typeof zh> = {
  placeholder: "Domain or IP, e.g. example.com / 8.8.8.8",
  query: "Query",
  viewParsed: "Structured",
  viewRaw: "Raw",
  copyRaw: "Copy raw text",
  requery: "Query again",
  authServer: "Authoritative server",
  resultTitle: "Lookup result for {query}",
  fieldCount: "{count} fields",
  colField: "Field",
  colValue: "Value",
  otherFields: "Other fields ({count})",
  noCommonFields: "No common fields recognized — switch to “Raw” to view the full text",
  tipIntro: "Whois uses the plaintext TCP 43 protocol (browsers cannot open such connections, so the host handles it): it first asks IANA for the authoritative server of the suffix, then queries it once.",
  tipFields: "Common fields: registrar, creation/expiry date, domain status (clientTransferProhibited and so on), DNS servers, registrant country",
  tipPrivacy: "Some registries such as .cn hide registrant information (GDPR / privacy policy)",
  tipFirewall: "Corporate networks and firewalls may block port 43; the reason is reported explicitly when the query fails",
  warnEmpty: "Please enter a domain or IP",
  warnEmptyResponse: "The server returned empty content",
  copied: "Raw text copied",
  errQuery: "Lookup failed: {msg}",
  daysLeft: "{days} days left",
  daysExpired: "Expired {days} days ago",
}

export default { zh, en }
