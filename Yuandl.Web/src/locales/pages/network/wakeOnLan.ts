/**
 * wakeOnLan 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 🔴 转义提醒：字面花括号写成 `\\{` `\\}`（源码两个反斜杠），
 *    否则 vue-i18n 会当占位符解析并**静默吞掉**后半段。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {

  sendMagicPacket: '发送魔术包',
  wake: '唤醒',
  normalized: '规范化：',
  sentPackets: '已连发',
  toAddresses: '包到：',
  requirements: '目标机需满足：主板/网卡开启 Wake-on-LAN（BIOS 里常叫「网络唤醒 / PCI-E 唤醒」）、系统里网卡属性勾选「魔术封包唤醒」、关机后保持待机供电。 魔术包发出 ≠ 一定唤醒成功（UDP 广播不可靠，宿主已自动连发 3 包并向各网卡定向广播），以目标机是否开机为准； 跨网段需路由器支持定向广播转发。',
  frequentMachines: '常用机器（本地保存，最多 20 台）',
  saveCurrentMac: '保存当前 MAC',
  useIt: '填入',
  macPlaceholder: 'MAC 地址：AA-BB-CC-DD-EE-FF / AA:BB:.. / 无分隔均可',
  port: '端口',
  machineNamePlaceholder: '机器名（可空，默认 MAC）',
  colName: '机器名',
  saveMacHint: '输入 MAC 后点「保存当前 MAC」建立常用列表',
  invalidMac: 'MAC 地址不合法（需 12 位十六进制，支持 - / : / 无分隔）',
  needValidMac: '先输入合法 MAC 再保存',
  maxMachines: '最多保存 20 台',
  saved: '已保存',
  sendFailed: '发送失败：{p0}',
  crossSubnetNote: '准； 跨网段需路由器支持定向广播转发。',
  magicSent: '魔术包已发出：{p0} → {p1} 端口 {p2}，共 {p3} 包',
}

const en: PageMessages<typeof zh> = {

  sendMagicPacket: 'Send magic packet',
  wake: 'Wake',
  normalized: 'Normalized: ',
  sentPackets: 'Sent ',
  toAddresses: ' packets to: ',
  requirements: 'The target machine must meet: Wake-on-LAN enabled in the motherboard / NIC firmware (often called "Network Wake / PCI-E Wake" in the BIOS), "Wake on Magic Packet" ticked in the NIC properties, and standby power kept after shutdown.  A sent magic packet does not guarantee a successful wake (UDP broadcast is unreliable; the host already sends 3 packets and also broadcasts to each NIC directly) — the target machine actually powering on is what counts; crossing subnets requires a router that forwards directed broadcasts.',
  frequentMachines: 'Frequent machines (saved locally, up to 20)',
  saveCurrentMac: 'Save the current MAC',
  useIt: 'Use it',
  macPlaceholder: 'MAC address: AA-BB-CC-DD-EE-FF / AA:BB:.. / no separator',
  port: 'Port',
  machineNamePlaceholder: 'Machine name (optional, defaults to the MAC)',
  colName: 'Machine name',
  saveMacHint: 'Enter a MAC then click "Save the current MAC" to build the list',
  invalidMac: 'Invalid MAC address (12 hex digits required; - / : or no separator)',
  needValidMac: 'Enter a valid MAC before saving',
  maxMachines: 'At most 20 machines can be saved',
  saved: 'Saved',
  sendFailed: 'Send failed: {p0}',
  crossSubnetNote: 'ready; crossing subnets requires the router to support directed broadcast forwarding.',
  magicSent: 'Magic packet sent: {p0} → {p1} port {p2}, {p3} packets in total',
}

export default { zh, en }
