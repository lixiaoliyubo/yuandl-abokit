/**
 * sshConfig 页的词条（中文 / English 成对）。
 * 🔴 指令名（HostName / ProxyJump / LocalForward…）与路径是技术标识，不翻译；
 *    只有界面标签、校验提示与生成文件里的注释需要翻译。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  hostsTitle: "主机条目",
  add: "新增",
  untitled: "未命名",
  detailTitle: "条目详情",
  copyConnect: "复制 ssh 命令",
  alias: "Host 别名",
  aliasPlaceholder: "ssh 命令里用的名字",
  hostName: "HostName",
  user: "User",
  port: "Port",
  identityFile: "IdentityFile",
  proxyJump: "ProxyJump",
  proxyJumpPlaceholder: "跳板机别名或 user\\@host",
  localForward: "LocalForward",
  globalTitle: "全局默认（Host *）",
  issueTitle: "需要修正",
  issueAliasEmpty: "有条目的 Host 别名为空，该段配置不会生效。",
  issueAliasInvalid: "别名 {alias} 含非法字符：只允许字母、数字与 . _ - *",
  issueAliasDup: "别名 {alias} 重复，ssh 只会用第一次出现的配置。",
  issueHostName: "别名 {alias} 没有填 HostName，连接时会当作域名直接解析。",
  issueHostNameSpace: "别名 {alias} 的 HostName 含空格，请检查是否粘错了内容。",
  issuePort: "别名 {alias} 的端口超出 1 到 65535 的范围。",
  issueProxyJump: "别名 {alias} 的 ProxyJump 含非法字符，建议填跳板机的别名。",
  issueForward: "别名 {alias} 的 LocalForward 应写成 本地端口:目标地址:目标端口 三部分。",
  fileHeader: "# ~/.ssh/config",
  copy: "复制配置",
  copied: "已复制",
  tip: "粘贴到 ~/.ssh/config 后记得收紧权限（Windows 上检查文件属主，Linux 与 macOS 用 chmod 600），权限过宽 ssh 会直接拒绝使用该私钥。Host * 段必须放在文件最后：ssh 对每个参数取第一个匹配到的值，写在前面会盖掉上面的具体配置。跳板机要先在文件里定义成独立条目，再被 ProxyJump 引用。",
}

const en: PageMessages<typeof zh> = {
  hostsTitle: "Host entries",
  add: "Add",
  untitled: "Untitled",
  detailTitle: "Entry details",
  copyConnect: "Copy ssh command",
  alias: "Host alias",
  aliasPlaceholder: "Name used in the ssh command",
  hostName: "HostName",
  user: "User",
  port: "Port",
  identityFile: "IdentityFile",
  proxyJump: "ProxyJump",
  proxyJumpPlaceholder: "Bastion alias or user\\@host",
  localForward: "LocalForward",
  globalTitle: "Global defaults (Host *)",
  issueTitle: "Needs fixing",
  issueAliasEmpty: "An entry has an empty Host alias — that block will not take effect.",
  issueAliasInvalid: "Alias {alias} contains invalid characters: only letters, digits and . _ - * are allowed",
  issueAliasDup: "Alias {alias} is duplicated — ssh only uses the first matching block.",
  issueHostName: "Alias {alias} has no HostName, so the alias itself will be resolved as a hostname.",
  issueHostNameSpace: "HostName of alias {alias} contains spaces — check for a paste mistake.",
  issuePort: "Port of alias {alias} is outside the 1–65535 range.",
  issueProxyJump: "ProxyJump of alias {alias} contains invalid characters; use the bastion alias instead.",
  issueForward: "LocalForward of alias {alias} must read localPort:targetHost:targetPort.",
  fileHeader: "# ~/.ssh/config",
  copy: "Copy config",
  copied: "Copied",
  tip: "After pasting into ~/.ssh/config, tighten the permissions (check the owner on Windows; use chmod 600 on Linux and macOS) — ssh refuses a key file that is too permissive. The Host * block must stay last: ssh takes the first value it matches for each directive, so putting it first overrides everything above. Define the bastion as its own entry before referencing it from ProxyJump.",
}

export default { zh, en }
