/**
 * 连接串解析页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 界面文案（表头 / 按钮 / 占位符 / 提示）在本文件；
 * - 连接串本身、解析出的参数值、数据库产品名（MySQL / Oracle …）是
 *   **被展示的数据**，不翻译、不入词条。
 *
 * 🔴 转义提醒：vue-i18n 的 message 编译器把 `@` 当成「链接消息」起始符，
 *    `user:pass@host` 里的 `@` 必须写成 `\@`，否则整条词条编译报错。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  inputHeader: "粘贴连接串（URL 式或 Server=...;Uid=... 键值式均可）",
  inputPlaceholder: "mysql://user:pass\\@host:3306/db 或 Server=...;Uid=...;Pwd=...;Database=...",
  resultTitle: "解析结果",
  colField: "字段",
  colValue: "值",
  hide: "隐藏",
  show: "显示",
  copy: "复制",
  warnPlaintext: "密码已解析出明文（默认打码），复制其它字段不会带出密码",
  emptyDesc: "无法识别的格式；支持 scheme://user:pass\\@host:port/db?params 与 Server=...;Uid=...;Pwd=... 两类",
  buildHeader: "反向拼装",
  phHost: "主机",
  phPort: "端口",
  phUser: "用户（可空）",
  phPwd: "密码（可空）",
  phDb: "数据库（可空）",
  copied: "已复制",
  copiedSecret: "已复制（密码字段请自行注意剪贴板安全）",
  copyFailed: "复制失败",
  field: {
    type: "类型",
    host: "主机",
    port: "端口",
    user: "用户",
    password: "密码",
    database: "数据库",
  },
  kind: {
    dameng: "达梦",
    unknown: "未知",
  },
} as const

const en: PageMessages<typeof zh> = {
  inputHeader: "Paste a connection string (URL style or Server=...;Uid=... key-value style)",
  inputPlaceholder: "mysql://user:pass\\@host:3306/db or Server=...;Uid=...;Pwd=...;Database=...",
  resultTitle: "Parse result",
  colField: "Field",
  colValue: "Value",
  hide: "Hide",
  show: "Show",
  copy: "Copy",
  warnPlaintext: "The password was parsed in clear text (masked by default); copying other fields never carries the password",
  emptyDesc: "Unrecognized format; supports scheme://user:pass\\@host:port/db?params and Server=...;Uid=...;Pwd=...",
  buildHeader: "Build in reverse",
  phHost: "Host",
  phPort: "Port",
  phUser: "User (optional)",
  phPwd: "Password (optional)",
  phDb: "Database (optional)",
  copied: "Copied",
  copiedSecret: "Copied (mind clipboard exposure when it comes to password fields)",
  copyFailed: "Copy failed",
  field: {
    type: "Type",
    host: "Host",
    port: "Port",
    user: "User",
    password: "Password",
    database: "Database",
  },
  kind: {
    dameng: "DM (Dameng)",
    unknown: "Unknown",
  },
}

export default { zh, en }
