/**
 * ping 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
      singleTab: "单次 Ping",
      monitorTab: "持续监控",
      speedTab: "网速测试",
      hostLabel: "主机地址：",
      timeoutLabel: "超时(ms)：",
      packetSizeLabel: "包大小：",
      timesLabel: "次数：",
      start: "开始 Ping",
      outputPlaceholder: "Ping 结果将实时显示在这里",
      bridgeUnavailable: "宿主桥接不可用",
      needHost: "请输入主机地址",
      pingFailed: "Ping 失败：{msg}",
      /** 任务注册名：关闭标签页前的确认框里展示 */
      taskRunning: "Ping 进行中",
    } as const

const en: PageMessages<typeof zh> = {
      singleTab: "Single ping",
      monitorTab: "Continuous monitor",
      speedTab: "Speed test",
      hostLabel: "Host:",
      timeoutLabel: "Timeout (ms):",
      packetSizeLabel: "Packet size:",
      timesLabel: "Count:",
      start: "Start ping",
      outputPlaceholder: "Ping results appear here in real time",
      bridgeUnavailable: "The host bridge is unavailable",
      needHost: "Please enter a host address",
      pingFailed: "Ping failed: {msg}",
      /** Task label shown in the close-confirmation dialog */
      taskRunning: "Ping in progress",
    }

export default { zh, en }
