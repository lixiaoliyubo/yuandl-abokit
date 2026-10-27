/**
 * dnsQuery 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 界面文案（按钮 / 面板标题 / 提示）在本文件；
 * - 解析器的显示名在 `providers` 子树里 —— `utils/dohQuery.ts` 的
 *   `DOH_PROVIDERS` 只存**词条 key**，视图用 `t()` 取值；
 * - RCODE 说明在 `status` 子树里 —— 工具层只给语言中立的语义 id
 *   （`statusId()`），视图按 id 拼词条 key；
 * - 失败原因在 `reasons` 子树里 —— 工具层抛结构化的 `DohError`，
 *   视图按当前语言拼成一句话。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  title: "DNS 查询（DoH，不经本机 DNS，可绕开 hosts 与缓存污染）",
  autoFallback: "自动回退：{providers}",
  domainPlaceholder: "输入域名，如 example.com",
  domainLabel: "域名",
  query: "查询",
  clear: "清空",
  quick: "快捷：",
  recent: "最近：",
  queryFailed: "查询失败",
  queryFailedDetail:
    "{error}（已依次尝试 {count} 家解析器；若全部不可达，通常是当前网络屏蔽了 DoH 端口或代理未放行）",
  recordsTitle: "{domain} 的 {type} 记录（{count} 条 · 耗时 {elapsed}ms）",
  resolver: "解析器：{provider}",
  colType: "类型",
  colName: "名称",
  colData: "记录值",
  copyRecordTitle: "复制记录值",
  emptyHint: "输入域名开始查询；快捷标签可直接按类型查",
  needDomain: "请输入域名",
  statusCode: "DNS 状态码 {code}：{desc}",
  noRecords: "域名存在，但没有 {type} 记录",
  queryFailedToast: "查询失败：{msg}",
  copied: "已复制",
  copyFailed: "复制失败",
  allProvidersFailed: "所有解析器均不可用（{details}）",
  /** 解析器显示名（DOH_PROVIDERS 的 labelKey 指向这里） */
  providers: {
    ali: "阿里 DNS",
    dnspod: "DNSPod (腾讯)",
    cloudflare: "Cloudflare",
    google: "Google",
  },
  /** RCODE 说明（statusId() 的语义 id 指向这里） */
  status: {
    noerror: "NOERROR（查询成功）",
    formerr: "FORMERR（请求格式错误）",
    servfail: "SERVFAIL（解析器故障）",
    nxdomain: "NXDOMAIN（域名不存在）",
    notimp: "NOTIMP（解析器不支持该查询）",
    refused: "REFUSED（解析器拒绝）",
  },
  /** 单个解析器的失败原因（DohFailure.reason 指向这里） */
  reasons: {
    timeout: "超时",
    scriptFailed: "脚本加载失败",
    http: "HTTP {detail}",
    network: "网络错误（{detail}）",
  },
} as const

const en: PageMessages<typeof zh> = {
  title: "DNS query (DoH, bypasses the local resolver, the hosts file and cache poisoning)",
  autoFallback: "Automatic fallback: {providers}",
  domainPlaceholder: "Enter a domain, e.g. example.com",
  domainLabel: "Domain",
  query: "Query",
  clear: "Clear",
  quick: "Quick:",
  recent: "Recent:",
  queryFailed: "Query failed",
  queryFailedDetail:
    "{error} (tried {count} resolvers in turn; if every one of them is unreachable, the network is usually blocking DoH ports or the proxy is not letting them through)",
  recordsTitle: "{count} {type} record(s) for {domain} ({elapsed}ms)",
  resolver: "Resolver: {provider}",
  colType: "Type",
  colName: "Name",
  colData: "Value",
  copyRecordTitle: "Copy record value",
  emptyHint: "Enter a domain to start; the quick tags query a type directly",
  needDomain: "Enter a domain first",
  statusCode: "DNS status {code}: {desc}",
  noRecords: "The domain exists but has no {type} records",
  queryFailedToast: "Query failed: {msg}",
  copied: "Copied",
  copyFailed: "Copy failed",
  allProvidersFailed: "All resolvers are unavailable ({details})",
  providers: {
    ali: "Ali DNS",
    dnspod: "DNSPod (Tencent)",
    cloudflare: "Cloudflare",
    google: "Google",
  },
  status: {
    noerror: "NOERROR (the query succeeded)",
    formerr: "FORMERR (the request was malformed)",
    servfail: "SERVFAIL (the resolver failed)",
    nxdomain: "NXDOMAIN (the domain does not exist)",
    notimp: "NOTIMP (the resolver does not support this query)",
    refused: "REFUSED (the resolver refused)",
  },
  reasons: {
    timeout: "Timed out",
    scriptFailed: "The script failed to load",
    http: "HTTP {detail}",
    network: "Network error ({detail})",
  },
}

export default { zh, en }
