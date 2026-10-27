/**
 * portScan 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  // ---- 扫描配置 ----
  configTitle: "扫描配置",
  portCount: "{count} 个端口",
  estimatedTime: "预估 ≤ {seconds} s",
  targetHost: "目标主机",
  hostPlaceholder: "IP 或域名，如 192.168.1.1 / example.com",
  portRange: "端口范围",
  timeout: "超时",
  concurrency: "并发",
  presets: "预设",
  readBanner: "读取服务 banner",

  // ---- 预设范围 ----
  presetCommon: "常用端口",
  presetCommonHint: "系统保留端口，1–1024",
  presetWeb: "Web 服务",
  presetWebHint: "含 80 / 443 / 3000 / 8080 / 8888 等",
  presetDatabase: "数据库",
  presetDatabaseHint: "跳过 3389 之前的空档，覆盖主流 DB",
  presetRemote: "远程管理",
  presetRemoteHint: "3306 MySQL → 3389 RDP",
  presetHigh: "高位端口",
  presetHighHint: "开发服务常用段",
  presetAll: "全端口",
  presetAllHint: "耗时较长，建议并发 512 + 超时 300ms",

  // ---- 操作 ----
  startScan: "开始扫描",
  scanning: "扫描中…",
  stop: "停止",
  clearResult: "清空结果",
  browserHint: "需要宿主支持（原生 socket），浏览器环境无法探测非 HTTP 端口",

  // ---- 进度 ----
  progressRunning: "正在扫描…",
  progressStopped: "已停止",
  progressDone: "扫描完成",
  /** 拆成前后两段，模板里把数字包在 <b> 里（绿色高亮） */
  progressCurrentPrefix: "· 当前 ",
  progressFoundPrefix: "· 已发现 ",
  progressFoundSuffix: " 个开放",
  progressElapsed: "· 耗时 {seconds}s",

  // ---- 结果 ----
  resultTitle: "扫描结果",
  openCount: "{count} 开放",
  closedCount: "{count} 关闭/超时",
  copyList: "复制列表",
  portListLabel: "端口列表",
  onlyKnown: "只看已知服务端口",
  scannedSummary: "共扫描 {count} 个端口（{start}–{end}）",
  emptyScanning: "还没有发现开放端口，继续扫描中…",
  emptyDone: "没有发现开放端口（目标可能全部被防火墙拦截）",
  colPort: "端口",
  colService: "服务",
  colElapsed: "耗时",
  colBanner: "Banner",
  unknownService: "未知服务",
  /** 常见端口服务名（宿主只回端口号，文案由前端渲染） */
  ports: {
    ftp: "FTP",
    ssh: "SSH",
    telnet: "Telnet",
    smtp: "SMTP",
    dns: "DNS",
    http: "HTTP",
    pop3: "POP3",
    rpc: "RPC",
    netbios: "NetBIOS",
    imap: "IMAP",
    https: "HTTPS",
    smb: "SMB",
    imaps: "IMAPS",
    pop3s: "POP3S",
    sqlServer: "SQL Server",
    oracle: "Oracle",
    mysql: "MySQL",
    rdp: "远程桌面",
    postgresql: "PostgreSQL",
    rabbitmq: "RabbitMQ",
    redis: "Redis",
    httpAlt: "HTTP 备用",
    httpsAlt: "HTTPS 备用",
    phpFpm: "PHP-FPM",
    elasticsearch: "Elasticsearch",
    memcached: "Memcached",
    mongodb: "MongoDB",
  },
  clickToCopy: "点击复制 {port}",
  portLabel: "端口 {port}",

  // ---- 说明 ----
  tipsTitle: "说明",
  tipTcpConnect:
    "采用 TCP Connect 探测：连得上即视为开放，无需管理员权限，也不会被误判为 SYN 扫描。",
  tipClosed:
    "「关闭/超时」包含被防火墙丢弃的端口 —— 超时和真正关闭在 TCP 层无法区分。",
  tipAuthorize:
    "扫描公网主机前请确认你有授权；对内网设备批量扫描注意不要触发安全设备告警。",
  tipFullScan: "全端口扫描（65535 个）建议并发 512、超时 300ms，约需 40 秒。",

  // ---- 提示消息 ----
  contentLabel: "内容",
  copied: "{label}已复制",
  copyFailed: "复制失败：{msg}",
  scanFailedDefault: "扫描失败",
  scanFailed: "扫描失败：{msg}",
  stoppedWithCount: "已停止，已发现 {count} 个开放端口",
  scanDoneNoOpen: "扫描完成，没有发现开放端口",
  scanDoneWithCount: "扫描完成，发现 {count} 个开放端口",
  readProgressFailed: "读取扫描进度失败：{msg}",
  needHost: "端口扫描需要宿主支持（原生 socket），当前不在宿主中",
  needTarget: "请输入目标主机",
  invalidRange: "端口范围必须在 1–65535 之间，且起始不大于结束",
  startFailed: "启动扫描失败：{msg}",
  scanStopped: "已停止扫描",
  errors: {
    hostRequired: "请输入目标主机",
    portInteger: "端口必须是整数",
    portRange: "端口范围必须在 1–65535 之间，且起始不大于结束",
    resolveFailed: "无法解析主机 {host}：{reason}",
    noAddress: "主机 {host} 没有可用地址",
  },
} as const;

const en: PageMessages<typeof zh> = {
  configTitle: "Scan configuration",
  portCount: "{count} ports",
  estimatedTime: "Estimated ≤ {seconds} s",
  targetHost: "Target host",
  hostPlaceholder: "IP or domain, e.g. 192.168.1.1 / example.com",
  portRange: "Port range",
  timeout: "Timeout",
  concurrency: "Concurrency",
  presets: "Presets",
  readBanner: "Read the service banner",

  presetCommon: "Common ports",
  presetCommonHint: "System reserved ports, 1–1024",
  presetWeb: "Web services",
  presetWebHint: "Includes 80 / 443 / 3000 / 8080 / 8888 and similar",
  presetDatabase: "Databases",
  presetDatabaseHint:
    "Skips the gap before 3389 and covers the mainstream databases",
  presetRemote: "Remote management",
  presetRemoteHint: "3306 MySQL → 3389 RDP",
  presetHigh: "High ports",
  presetHighHint: "The range commonly used by development servers",
  presetAll: "All ports",
  presetAllHint:
    "Takes a while — concurrency 512 and a 300ms timeout are recommended",

  startScan: "Start scan",
  scanning: "Scanning…",
  stop: "Stop",
  clearResult: "Clear results",
  browserHint:
    "Requires host support (native sockets) — a browser cannot probe non-HTTP ports",

  progressRunning: "Scanning…",
  progressStopped: "Stopped",
  progressDone: "Scan finished",
  progressCurrentPrefix: "· current ",
  progressFoundPrefix: "· ",
  progressFoundSuffix: " open found",
  progressElapsed: "· took {seconds}s",

  resultTitle: "Scan results",
  openCount: "{count} open",
  closedCount: "{count} closed/timed out",
  copyList: "Copy list",
  portListLabel: "Port list",
  onlyKnown: "Only known service ports",
  scannedSummary: "Scanned {count} ports ({start}–{end})",
  emptyScanning: "No open ports found yet — still scanning…",
  emptyDone:
    "No open ports found (the target may be fully blocked by a firewall)",
  colPort: "Port",
  colService: "Service",
  colElapsed: "Elapsed",
  colBanner: "Banner",
  unknownService: "Unknown service",
  ports: {
    ftp: "FTP",
    ssh: "SSH",
    telnet: "Telnet",
    smtp: "SMTP",
    dns: "DNS",
    http: "HTTP",
    pop3: "POP3",
    rpc: "RPC",
    netbios: "NetBIOS",
    imap: "IMAP",
    https: "HTTPS",
    smb: "SMB",
    imaps: "IMAPS",
    pop3s: "POP3S",
    sqlServer: "SQL Server",
    oracle: "Oracle",
    mysql: "MySQL",
    rdp: "Remote Desktop",
    postgresql: "PostgreSQL",
    rabbitmq: "RabbitMQ",
    redis: "Redis",
    httpAlt: "HTTP (alternate)",
    httpsAlt: "HTTPS (alternate)",
    phpFpm: "PHP-FPM",
    elasticsearch: "Elasticsearch",
    memcached: "Memcached",
    mongodb: "MongoDB",
  },
  clickToCopy: "Click to copy {port}",
  portLabel: "Port {port}",

  tipsTitle: "Notes",
  tipTcpConnect:
    "Uses TCP Connect probing: a successful connection means the port is open. It needs no administrator rights and is never mistaken for a SYN scan.",
  tipClosed:
    "「Closed/timed out」also covers ports dropped by a firewall — a timeout and a real close cannot be told apart at the TCP layer.",
  tipAuthorize:
    "Make sure you are authorized before scanning public hosts; bulk scans of internal devices may trigger security alerts.",
  tipFullScan:
    "A full-port scan (65535 ports) is best run with concurrency 512 and a 300ms timeout, which takes about 40 seconds.",

  contentLabel: "Content",
  copied: "{label} copied",
  copyFailed: "Copy failed: {msg}",
  scanFailedDefault: "The scan failed",
  scanFailed: "The scan failed: {msg}",
  stoppedWithCount: "Stopped, {count} open ports found",
  scanDoneNoOpen: "Scan finished, no open ports found",
  scanDoneWithCount: "Scan finished, {count} open ports found",
  readProgressFailed: "Failed to read the scan progress: {msg}",
  needHost:
    "Port scanning requires host support (native sockets) — you are not running inside the host",
  needTarget: "Enter a target host",
  invalidRange:
    "The port range must be between 1 and 65535, and the start must not exceed the end",
  startFailed: "Failed to start the scan: {msg}",
  scanStopped: "The scan was stopped",
  errors: {
    hostRequired: "Enter a target host",
    portInteger: "The port must be an integer",
    portRange:
      "The port range must be between 1 and 65535, and the start must not exceed the end",
    resolveFailed: "Failed to resolve the host {host}: {reason}",
    noAddress: "The host {host} has no usable address",
  },
};

export default { zh, en };

